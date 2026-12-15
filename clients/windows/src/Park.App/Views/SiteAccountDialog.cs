using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Park.App.Theme;
using Park.App.Services;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Engine.Network;
using Park.Engine.Sources;

namespace Park.App.Views;

internal static class SiteAccountDialog
{
    // Open the site's own page in the user's browser. Do not exchange or export
    // session data. Detail links must stay within the source's declared hosts.
    internal static Button? Website(InstalledSourceRecord site, string? link = null)
    {
        if (!site.IsBuiltIn || !Uri.TryCreate(link ?? site.Manifest.Homepage, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.Port != 443 || uri.UserInfo.Length != 0 ||
            uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback ||
            !PublicAddressValidator.HostInDomains(uri.IdnHost, site.Manifest.Domains)) return null;
        var open = ParkKit.TonalButton(L.Tr("用默认浏览器打开"), "\uE8A7");
        var outsideOnly = site.Manifest.RawManifest["account"] is JsonObject && !Supported(site);
        ToolTipService.SetToolTip(open, uri.IdnHost + " · " + (outsideOnly
            ? L.Tr("仅支持原站登录，客户端无法同步。") : L.Tr("在浏览器中使用已有登录，应用内登录状态不变。")));
        open.Click += async (_, _) =>
        {
            open.IsEnabled = false;
            try
            {
                if (!await Windows.System.Launcher.LaunchUriAsync(uri)) open.Content = L.Tr("无法打开原站，请稍后重试");
            }
            catch { open.Content = L.Tr("无法打开原站，请稍后重试"); }
            finally { open.IsEnabled = true; }
        };
        return open;
    }

    internal static bool Supported(InstalledSourceRecord site) =>
        SourceManager.HasAccount(site) && (SourceManager.UsesProfileStatus(site) || site.Manifest.RawManifest["account"]?["fields"] is JsonArray { Count: > 0 }
            || site.Manifest.RawManifest["capabilities"]?["browserLogin"]?.GetValue<bool>() == true);

    internal static Button Entry(FrameworkElement anchor, InstalledSourceRecord site, Func<Task>? refresh = null,
        bool login = false)
    {
        var button = ParkKit.TonalButton(L.Tr(login ? "登录" : "站点账号"));
        button.Click += async (_, _) =>
        {
            if (!site.Enabled || anchor.XamlRoot is not { } root) return;
            button.IsEnabled = false;
            try
            {
                if (await ShowAsync(root, site) && anchor.IsLoaded && refresh != null) await refresh();
            }
            catch { button.Content = L.Tr("重试"); }
            finally { button.IsEnabled = site.Enabled; }
        };
        return button;
    }

    private static async Task<bool> ShowAsync(XamlRoot root, InstalledSourceRecord site)
    {
        var raw = site.Manifest.RawManifest;
        var form = raw["account"]!.AsObject();
        var browser = SourceManager.UsesProfileStatus(site) || raw["capabilities"]?["browserLogin"]?.GetValue<bool>() == true;
        var hintKey = form["browserHint"]?.ToString();
        var loginHint = string.IsNullOrEmpty(hintKey) ? L.Tr("请在内置窗口使用站点账号登录，完成后关闭窗口。") : L.Tr(hintKey);
        if (!Uri.TryCreate(form["loginUrl"]?.ToString(), UriKind.Absolute, out var url) ||
            url.Scheme != "https" || url.Port != 443 || url.UserInfo.Length != 0 ||
            !PublicAddressValidator.HostInDomains(url.IdnHost, site.Manifest.Domains))
            url = null;
        if (browser && url is null) return false;

        var app = AppHost.Instance;
        var stack = new StackPanel { Spacing = 12, MinWidth = 288 };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var fields = new StackPanel { Spacing = 10 };
        var actions = new StackPanel { Spacing = 8 };
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = site.Manifest.Name + " · " + L.Tr("站点账号"),
            CloseButtonText = L.Tr("关闭"), Content = new ScrollViewer { Content = stack },
        };
        if (Website(site) is { } open)
        {
            stack.Children.Add(open);
            stack.Children.Add(new TextBlock { Text = L.Tr("在浏览器中使用已有登录，应用内登录状态不变。"),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 340 });
        }
        stack.Children.Add(message);
        stack.Children.Add(fields);
        stack.Children.Add(actions);
        var inputs = new Dictionary<string, Func<string>>();
        var secrets = new List<PasswordBox>();
        bool busy = false, changed = false, closed = false;
        void ClearSecrets()
        {
            foreach (var password in secrets) password.Password = "";
        }
        dialog.Closed += (_, _) => { closed = true; ClearSecrets(); };
        dialog.Closing += (_, args) => { if (busy) args.Cancel = true; };
        void AddAction(string label, string action)
        {
            var button = ParkKit.TonalButton(L.Tr(label));
            button.Click += async (_, _) => await RunAsync(action);
            actions.Children.Add(button);
        }
        void Render(bool loggedIn, bool configured)
        {
            ClearSecrets();
            fields.Children.Clear();
            actions.Children.Clear();
            inputs.Clear();
            secrets.Clear();
            message.Text = L.Tr(loggedIn ? "已登录" : configured ? "登录已失效" : "未登录");
            if (!loggedIn && browser)
            {
                fields.Children.Add(new TextBlock { Text = loginHint, MaxWidth = 348,
                    TextWrapping = TextWrapping.Wrap });
                AddAction("网页登录", "browserLogin");
            }
            else if (!loggedIn)
            {
                if (form["hint"]?.ToString() is { Length: > 0 } hint)
                    fields.Children.Add(new TextBlock { Text = L.TranslatePlugin(site.Manifest.I18n, hint),
                        TextWrapping = TextWrapping.Wrap });
                foreach (var field in form["fields"]!.AsArray().OfType<JsonObject>())
                {
                    var key = field["key"]!.ToString();
                    var label = L.TranslatePlugin(site.Manifest.I18n, field["label"]?.ToString() ?? key);
                    if (field["optional"]?.GetValue<bool>() != true) label += " *";
                    if (form["type"]?.ToString() != "password" || field["secret"]?.GetValue<bool>() == true)
                    {
                        var password = new PasswordBox { Header = label, PasswordRevealMode = PasswordRevealMode.Hidden, MaxLength = 32768 };
                        secrets.Add(password);
                        fields.Children.Add(password);
                        inputs[key] = () => password.Password;
                    }
                    else
                    {
                        var text = new TextBox { Header = label, MaxLength = 512, IsSpellCheckEnabled = false };
                        fields.Children.Add(text);
                        inputs[key] = () => text.Text.Trim();
                    }
                }
                AddAction("登录", "login");
            }
            if (loggedIn || configured) AddAction("退出登录", "logout");
            AddAction("刷新状态", browser && !loggedIn ? "checkBrowser" : "status");
        }

        async Task RunAsync(string action)
        {
            if (busy || closed) return;
            busy = true;
            stack.IsHitTestVisible = false;
            message.Text = "…";
            JsonObject? values = null;
            try
            {
                if (action != "status" && AppSettings.Instance.Incognito)
                {
                    message.Text = L.Tr("请退出无痕模式后登录");
                    return;
                }
                Task<JsonObject>? verification = null;
                async Task<JsonObject> VerifyAfterRedirect()
                {
                    try { return await app.Sources.AccountAsync(site, "browserLogin"); }
                    catch (SourceError ex) when (ex.Code == "LOGIN_REQUIRED" && ex.Status != 429)
                    {
                        // Only repeat the read-only session check, never a sign-in submission.
                        await Task.Delay(2200);
                        return await app.Sources.AccountAsync(site, "browserLogin");
                    }
                }
                async Task<bool> VerifySession()
                {
                    // Closing a single-page login can race an earlier signed-out check.
                    // Only reuse a completed positive result, never a stale failure.
                    var check = await app.Sources.AccountAsync(site, "browserLogin");
                    if (check["loggedIn"]?.GetValue<bool>() != true) return false;
                    verification = Task.FromResult(check);
                    return true;
                }
                if (action == "browserLogin")
                {
                    message.Text = url!.IdnHost;
                    if (!await app.Browser.VerifyAsync(site.Key, url, account: true, verifySession: VerifySession))
                    {
                        message.Text = L.Tr("未确认登录状态");
                        return;
                    }
                }
                if (action == "logout" && browser) await app.Browser.ClearProfileAsync(site.Key, url!);
                if (action == "login")
                {
                    values = new JsonObject();
                    foreach (var (key, read) in inputs) values[key] = read();
                }
                // Revalidate an existing session inside the app's own site profile.
                if (action == "checkBrowser") action = "browserLogin";
                message.Text = L.Tr("正在核验登录状态…");
                var result = action == "browserLogin"
                    ? await (verification ?? VerifyAfterRedirect())
                    : await app.Sources.AccountAsync(site, action, values);
                var active = result["loggedIn"]!.GetValue<bool>();
                changed |= action != "status";
                Render(active, result["configured"]?.GetValue<bool>() == true);
                if (action == "logout") message.Text = L.Tr("已退出登录");
                if (active && action == "browserLogin")
                {
                    busy = false;
                    dialog.Hide();
                }
            }
            catch (Exception ex)
            {
                if (action == "status" || browser && action == "browserLogin")
                {
                    Render(false, action == "status" && !browser);
                    if (ex is SourceError { Code: "NOT_FOUND" } or SourceError { Status: 404 })
                    {
                        fields.Children.Clear();
                        actions.Children.Clear();
                        AddAction("刷新状态", "status");
                        message.Text = L.Tr("站点账号接口不可用");
                        return;
                    }
                    if (app.Browser.HasChallenge(site.Key))
                    {
                        var check = ParkKit.TonalButton(L.Tr("去验证"));
                        check.Click += async (_, _) =>
                        {
                            try { if (await app.Browser.VerifyAsync(site.Key)) await RunAsync("status"); }
                            catch { message.Text = L.Tr("网络连接失败"); }
                        };
                        actions.Children.Insert(0, check);
                    }
                }
                message.Text = ex switch
                {
                    SourceError { RawMessage: "请填写必填项" } => L.Tr("请填写必填项"),
                    SourceError { Code: "EXTERNAL_LOGIN" } => L.Tr("请使用站点自身的登录方式"),
                    SourceError { Status: 429 } => L.Tr("请求过于频繁，请稍后重试"),
                    SourceError { Status: int http } => $"HTTP {http}",
                    SourceError { Code: "LOGIN_REQUIRED" } => L.Tr("未登录"),
                    SourceError { Code: "PARSE" } => L.Tr("未确认登录状态") + " · PARSE",
                    SourceError { Code: "TIMEOUT" or "NETWORK" } => L.Tr("网络连接失败"),
                    _ => L.Tr("未确认登录状态"),
                };
                if (action == "login") ClearSecrets();
                if (action == "login" && ex is not SourceError { Code: "CONFIG" } && actions.Children.Count == 2)
                    AddAction("退出登录", "logout");
            }
            finally
            {
                values?.Clear();
                stack.IsHitTestVisible = true;
                busy = false;
            }
        }
        dialog.Opened += async (_, _) => await RunAsync("status");
        await dialog.ShowAsync();
        return changed;
    }
}
