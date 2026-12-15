using Microsoft.UI.Dispatching;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.Web.WebView2.Core;
using Park.App.Interop;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Engine.Network;
using Park.Engine.Runtime;
using System.Security.Cryptography;
using System.Text;

namespace Park.App.Services;

// Separate from the untrusted plugin sandbox. No script injection or cookie export.
public sealed class SiteBrowser
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly Dictionary<string, Task<CoreWebView2Environment>> _environments = new();
    private readonly Dictionary<string, Uri> _pending = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly SemaphoreSlim _slots = new(4);
    private AppWindow? _verification;

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..40];

    public bool HasChallenge(string key) => _pending.ContainsKey(key);

    public void Stop()
    {
        _shutdown.Cancel();
        _verification?.Destroy();
        _pending.Clear();
    }

    public Task<ParkHttpResponse> ReadAsync(string key, Uri url, int timeout, CancellationToken token, bool json = false)
    {
        var result = new TaskCompletionSource<ParkHttpResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryEnqueue(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _shutdown.Token);
            linked.CancelAfter(timeout);
            try
            {
                await _slots.WaitAsync(linked.Token);
                try { result.TrySetResult(await ReadOnUiAsync(key, url, linked.Token, json)); }
                finally { _slots.Release(); }
            }
            catch (OperationCanceledException) { result.TrySetException(new SourceError("TIMEOUT", "请求超时")); }
            catch (SourceError ex) { result.TrySetException(ex); }
            catch { result.TrySetException(new SourceError("NETWORK", "浏览器请求失败")); }
        })) result.TrySetException(new SourceError("CANCELLED", "应用正在关闭"));
        return result.Task;
    }

    private async Task<(CoreWebView2Environment Env, CoreWebView2ControllerOptions Options)> ProfileAsync(
        string key, Uri url, CancellationToken ct, bool clearOnly = false)
    {
        var proxy = AppSettings.Instance.ActiveProxy;
        if (!clearOnly) await PublicAddressValidator.ResolveValidatedAddressesAsync(url.IdnHost, true, ct);
        if (!_environments.TryGetValue(proxy, out var pending) || pending.IsFaulted)
        {
            var args = new CoreWebView2EnvironmentOptions
            {
                AreBrowserExtensionsEnabled = false,
                AdditionalBrowserArguments = WebViewJsEngine.BrowserArguments(proxy),
            };
            pending = CoreWebView2Environment.CreateAsync(null,
                Path.Combine(AppPaths.WebViewProfilesDir, "site-" + Hash(proxy)), args);
            _environments[proxy] = pending;
        }
        var env = await pending.WaitAsync(ct);
        var options = env.CreateCoreWebView2ControllerOptions();
        options.ProfileName = "site_" + Hash(key);
        options.IsInPrivateModeEnabled = AppSettings.Instance.Incognito;
        return (env, options);
    }

    private static void Configure(CoreWebView2 core, CoreWebView2Environment env,
        CoreWebView2ControllerOptions options, string key, Uri url, bool account)
    {
        if (core.Profile.ProfileName != options.ProfileName) throw new SourceError("BLOCKED", "访问受限");
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        var domains = account ? AppHost.Instance.Sources.GetSource(key)?.Manifest.Domains : null;
        bool Allowed(string value, bool subresource) =>
            Uri.TryCreate(value, UriKind.Absolute, out var target) && target.Scheme == "https" &&
            target.Port == 443 && target.UserInfo.Length == 0 &&
            (target.IdnHost == url.IdnHost || (subresource && target.IdnHost == "challenges.cloudflare.com") ||
             (domains != null && (PublicAddressValidator.HostInDomains(target.IdnHost, domains) ||
                (subresource && PublicAddressValidator.HostInDomains(target.IdnHost,
                    ["pximg.net", "gstatic.com", "www.google.com", "www.recaptcha.net", "recaptcha.google.com"])))));
        core.NavigationStarting += (_, e) => e.Cancel = !Allowed(e.Uri, false);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (!Allowed(e.Request.Uri, true))
                e.Response = env.CreateWebResourceResponse(Stream.Null, 403, "Blocked", "");
        };
    }

    private async Task<CoreWebView2Controller> CreateAsync(string key, Uri url, nint hwnd, CancellationToken ct, bool clearOnly = false, bool account = false)
    {
        var (env, options) = await ProfileAsync(key, url, ct, clearOnly);
        var creation = env.CreateCoreWebView2ControllerAsync(hwnd, options);
        CoreWebView2Controller controller;
        try { controller = await creation.WaitAsync(ct); }
        catch (OperationCanceledException)
        {
            // WebView2 cannot cancel creation. Release a late controller on its UI thread.
            _ = CloseLateAsync(creation);
            throw;
        }
        try
        {
            ct.ThrowIfCancellationRequested();
            controller.IsVisible = false;
            var core = controller.CoreWebView2;
            Configure(core, env, options, key, url, account);
            return controller;
        }
        catch { controller.Close(); throw; }
    }

    private static async Task CloseLateAsync(Task<CoreWebView2Controller> creation)
    {
        try { (await creation).Close(); } catch { /* Owner window already closed. */ }
    }

    private async Task<ParkHttpResponse> ReadOnUiAsync(string key, Uri url, CancellationToken ct, bool json)
    {
        var controller = await CreateAsync(key, url, AppHost.Instance.Sources.HostWindowHandle, ct);
        try
        {
            var web = controller.CoreWebView2;
            var completion = new TaskCompletionSource<ParkHttpResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            var current = url;
            int redirects = 0;
            bool received = false;
            web.NavigationStarting += (_, e) =>
            {
                if (e.Cancel || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var next) ||
                    next.IdnHost != url.IdnHost || next.Scheme != "https" || next.Port != 443 ||
                    (next != url && (!e.IsRedirected || ++redirects > 5)))
                {
                    e.Cancel = true;
                    completion.TrySetException(new SourceError("BLOCKED", "访问受限"));
                    return;
                }
                current = next;
            };
            web.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && !received && e.HttpStatusCode == 0)
                    completion.TrySetException(new SourceError("NETWORK", "浏览器请求失败"));
            };
            web.WebResourceResponseReceived += async (_, e) =>
            {
                try
                {
                    if (received || ct.IsCancellationRequested || e.Request.Method != "GET" ||
                        !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var target) || target != current) return;
                    var response = e.Response;
                    var status = response.StatusCode;
                    if (status is 301 or 302 or 303 or 307 or 308) return;
                    received = true;
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in response.Headers)
                        if (!pair.Key.Equals("set-cookie", StringComparison.OrdinalIgnoreCase))
                            headers[pair.Key.ToLowerInvariant()] = pair.Value;
                    if (status is 403 or 503 && headers.TryGetValue("cf-mitigated", out var kind) &&
                        kind.Equals("challenge", StringComparison.OrdinalIgnoreCase))
                    {
                        _pending[key] = url;
                        completion.TrySetException(new SourceError("CONFIRM_REQUIRED", "需要通过人机验证", status: status));
                        return;
                    }
                    using var stream = await response.GetContentAsync();
                    using var buffer = new MemoryStream();
                    var chunk = new byte[32768];
                    if (stream != null)
                    {
                        int n;
                        while ((n = await stream.ReadAsync(chunk, ct)) > 0)
                        {
                            if (buffer.Length + n > 24 * 1024 * 1024)
                                throw new SourceError("NETWORK", "响应过大");
                            buffer.Write(chunk, 0, n);
                        }
                    }
                    ct.ThrowIfCancellationRequested();
                    if (status is >= 200 and < 300 && _pending.GetValueOrDefault(key) == url) _pending.Remove(key);
                    completion.TrySetResult(new ParkHttpResponse(status, headers,
                        Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length), target.AbsoluteUri));
                }
                catch (Exception ex) { completion.TrySetException(ex); }
            };
            if (json)
            {
                web.WebResourceRequested += (_, e) =>
                {
                    if (e.ResourceContext == CoreWebView2WebResourceContext.Document &&
                        Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var requestUri) && requestUri == url)
                        e.Request.Headers.SetHeader("Accept", "application/json");
                };
            }
            web.Navigate(url.AbsoluteUri);
            return await completion.Task.WaitAsync(ct);
        }
        finally { controller.Close(); }
    }

    public async Task ClearProfileAsync(string key, Uri url)
    {
        if (_verification != null) throw new InvalidOperationException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var controller = await CreateAsync(key, url, AppHost.Instance.Sources.HostWindowHandle, timeout.Token, clearOnly: true);
        try { await controller.CoreWebView2.Profile.ClearBrowsingDataAsync(); }
        finally { controller.Close(); }
    }

    // A person operates this window. A successful navigation only triggers a fresh app read.
    public async Task<bool> VerifyAsync(string key, Uri? confirmation = null, bool account = false,
        Func<Task<bool>>? verifySession = null)
    {
        if (_verification != null) { _verification.Show(); return false; }
        var url = confirmation ?? _pending.GetValueOrDefault(key);
        var source = AppHost.Instance.Sources.GetSource(key);
        if (url == null || source == null || url.Scheme != "https" || url.Port != 443 ||
            url.UserInfo.Length != 0 || !PublicAddressValidator.HostInDomains(url.IdnHost, source.Manifest.Domains))
            return false;
        // Give the WebView controller the client area of a dedicated native window.
        // Neither a XAML input island nor a STATIC sits between Windows and Chromium.
        var window = AppWindow.Create();
        _verification = window;
        var form = source.Manifest.RawManifest["account"];
        var hint = account && form?["browserHint"]?.ToString() is { Length: > 0 } label ? L.Tr(label) : "";
        var caption = account ? source.Manifest.Name + " · " + L.Tr("网页登录") : confirmation == null ? L.Tr("去验证") : L.Tr("完成确认后关闭窗口重试");
        Uri.TryCreate(form?["cookieUrl"]?.ToString(), UriKind.Absolute, out var returnSite);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        bool closed = false;
        CoreWebView2Controller? controller = null;
        window.Destroying += (_, _) =>
        {
            closed = true;
            opening.Cancel();
            done.TrySetResult(confirmation != null && !_shutdown.IsCancellationRequested);
        };
        try
        {
            var hwnd = Win32Interop.GetWindowFromWindowId(window.Id);
            if (!NativeWindowHelper.ProtectBrowserWindow(hwnd, AppSettings.Instance.SecureScreen || AppSettings.Instance.AppLock))
                throw new SourceError("BLOCKED", "访问受限");
            var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
            var width = Math.Min(980, area.Width);
            var height = Math.Min(account ? 960 : 720, area.Height);
            window.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - width) / 2,
                area.Y + (area.Height - height) / 2, width, height));
            var banner = hint.Length > 0 ? NativeWindowHelper.CreateBanner(hwnd, hint) : 0;
            window.Title = caption + " · " + url.IdnHost;
            opening.CancelAfter(TimeSpan.FromSeconds(25));
            controller = await CreateAsync(key, url, hwnd, opening.Token, account: account);
            if (closed) return false;
            var web = controller.CoreWebView2;
            void Layout()
            {
                if (closed) return;
                var size = window.ClientSize;
                if (size.Width <= 0 || size.Height <= 0) return;
                var top = NativeWindowHelper.LayoutBanner(banner, size.Width);
                controller.Bounds = new System.Drawing.Rectangle(0, top, size.Width, Math.Max(1, size.Height - top));
            }
            window.Changed += (_, e) =>
            {
                if (closed) return;
                if (e.DidSizeChange) Layout();
                if (e.DidPositionChange) controller.NotifyParentWindowPositionChanged();
            };
            web.SourceChanged += (_, _) =>
            {
                if (!closed && Uri.TryCreate(web.Source, UriKind.Absolute, out var page) && page.Scheme == "https")
                    window.Title = caption + " · " + page.IdnHost;
            };
            if (account)
            {
                // Do not leave the site's spinner running after a denied sign-in
                // popup/redirect. Never open third-party OAuth inside this profile.
                void Blocked()
                {
                    if (!closed) done.TrySetException(new SourceError("EXTERNAL_LOGIN", "请使用站点自身的登录方式"));
                }
                web.NewWindowRequested += (_, e) =>
                {
                    if (e.IsUserInitiated) Blocked();
                };
                web.NavigationStarting += (_, e) =>
                {
                    if (e.Cancel) Blocked();
                };
            }
            bool checking = false;
            web.NavigationCompleted += async (_, e) =>
            {
                if (closed || done.Task.IsCompleted) return;
                if (!e.IsSuccess || e.HttpStatusCode is < 200 or >= 300 ||
                    !Uri.TryCreate(web.Source, UriKind.Absolute, out var actual))
                {
                    if (account && !e.IsSuccess && e.HttpStatusCode == 0 &&
                        e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        done.TrySetException(new SourceError("NETWORK", "浏览器请求失败"));
                    return;
                }
                if (confirmation == null && actual.IdnHost == url.IdnHost) done.TrySetResult(true);
                if (!account || checking || verifySession == null || returnSite == null ||
                    actual.Scheme != "https" || actual.IdnHost != returnSite.IdnHost || actual.Port != 443) return;
                checking = true;
                if (banner != 0) NativeWindowHelper.SetBanner(banner, L.Tr("正在核验登录状态…"));
                try
                {
                    // Let WebView2 return to its message loop before starting another navigation.
                    await Task.Yield();
                    if (!closed && await verifySession()) done.TrySetResult(true);
                }
                catch { /* Keep the page open and let the user complete verification. */ }
                finally
                {
                    checking = false;
                    if (!closed && !done.Task.IsCompleted && banner != 0)
                        NativeWindowHelper.SetBanner(banner, L.Tr("登录完成后关闭窗口"));
                }
            };
            window.Show();
            Layout();
            controller.IsVisible = true;
            controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            web.Navigate(url.AbsoluteUri);
            return await done.Task;
        }
        catch (OperationCanceledException) when (closed || _shutdown.IsCancellationRequested) { return false; }
        finally
        {
            _verification = null;
            controller?.Close();
            if (!closed) window.Destroy();
        }
    }
}
