using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Park.App.Theme;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Engine.Network;

namespace Park.App.Views;

internal static class ConnectionPanel
{
    private enum Route { System, Manual, Direct }

    // Edits remain local until the user chooses Save. A connection test never
    // changes routing for other tabs, profiles or in-flight downloads.
    internal static StackPanel Create(Action? onComplete = null, bool setup = false)
    {
        var settings = AppSettings.Instance;
        var panel = new StackPanel { Spacing = 12 };
        var mode = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch,
            Header = L.Tr("连接方式"), ItemsSource = new[] { L.Tr("跟随系统（推荐）"), L.Tr("手动设置 HTTP 代理"), L.Tr("直接连接") },
            SelectedIndex = (int)(settings.UseSystemProxy ? Route.System : settings.Proxy.Length == 0 ? Route.Direct : Route.Manual) };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = ParkTheme.Brush(ParkTheme.Current.OnSurfaceVariant) };
        var address = new TextBox { Header = L.Tr("HTTP 代理"), PlaceholderText = "127.0.0.1:7890",
            Text = settings.Proxy, MaxLength = 300, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var test = ParkKit.TonalButton(L.Tr("测试连接"), "\uE774");
        var save = ParkKit.PrimaryButton(setup ? L.Tr("开始使用") : L.Tr("保存"), "\uE73E");
        var actions = new Grid { ColumnSpacing = 10 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.Children.Add(test);
        Grid.SetColumn(save, 1);
        save.HorizontalAlignment = HorizontalAlignment.Stretch;
        actions.Children.Add(save);
        panel.Children.Add(mode);
        panel.Children.Add(hint);
        panel.Children.Add(address);
        panel.Children.Add(actions);
        panel.Children.Add(status);
        var version = 0;
        CancellationTokenSource? active = null;
        Route Selected() => (Route)mode.SelectedIndex;
        void Invalidate()
        {
            version++;
            active?.Cancel();
            test.IsEnabled = true;
            status.Text = "";
            status.Visibility = Visibility.Collapsed;
        }
        void Message(string value)
        {
            status.Text = value;
            status.Visibility = Visibility.Visible;
        }
        void UpdateMode()
        {
            Invalidate();
            address.Visibility = Selected() == Route.Manual ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = Selected() switch
            {
                Route.System => L.Tr("沿用 Windows 的代理设置。没有系统代理时直接连接。"),
                Route.Manual => L.Tr("打开代理软件，填写 HTTP 或混合端口。本机只需填端口号，也可填写主机和端口。"),
                _ => L.Tr("不使用应用代理。适用于能直接访问站点或使用全局 VPN 的网络。")
            };
        }
        bool TryRead(out string target)
        {
            target = "";
            try
            {
                target = Selected() switch
                {
                    Route.System => "system",
                    Route.Direct => "",
                    Route.Manual => ParkHttpService.ProxyAddress(address.Text),
                    _ => throw new SourceError("CONFIG", "代理地址格式无效，请填写主机:端口")
                };
                return true;
            }
            catch (SourceError e)
            {
                Message(L.Tr(e.RawMessage));
                address.Focus(FocusState.Programmatic);
                return false;
            }
        }
        mode.SelectionChanged += (_, _) => UpdateMode();
        address.TextChanged += (_, _) => Invalidate();
        panel.Unloaded += (_, _) => Invalidate();
        UpdateMode();
        ToolTipService.SetToolTip(test, "https://www.microsoft.com/");
        test.Click += async (_, _) =>
        {
            Invalidate();
            if (!TryRead(out var target)) return;
            var id = version;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            active = timeout;
            test.IsEnabled = false;
            Message(L.Tr("正在测速…") + "  www.microsoft.com");
            try
            {
                var http = await ParkHttpService.TestProxyAsync(target, timeout.Token);
                if (id != version) return;
                var message = http is >= 200 and < 400 ? L.Tr("连接正常。各站点的访问权限可能不同。")
                    : L.Tr("测试未通过，请检查代理软件、端口或网络。");
                Message($"www.microsoft.com · HTTP {http}\n{message}");
            }
            catch (Exception e)
            {
                if (id == version)
                    Message((e is OperationCanceledException ? L.Tr("请求超时") : L.Tr("网络连接失败")) +
                        "\n" + L.Tr("测试未通过，请检查代理软件、端口或网络。"));
            }
            finally
            {
                if (active == timeout) active = null;
                if (id == version) test.IsEnabled = true;
            }
        };
        save.Click += async (_, _) =>
        {
            Invalidate();
            if (!TryRead(out var target)) return;
            mode.IsEnabled = address.IsEnabled = save.IsEnabled = test.IsEnabled = false;
            try
            {
                await settings.SaveConnectionAsync(Selected() == Route.System, target, setup);
                Message(L.Tr("已保存"));
                onComplete?.Invoke();
            }
            catch { Message(L.Tr("保存失败，请检查文件夹写入权限。")); }
            finally { mode.IsEnabled = address.IsEnabled = save.IsEnabled = test.IsEnabled = true; }
        };
        return panel;
    }

    internal static async Task<bool> EditAsync(XamlRoot root)
    {
        var dialog = new ContentDialog { Title = L.Tr("网络设置"), CloseButtonText = L.Tr("取消"), XamlRoot = root };
        bool saved = false;
        dialog.Content = new ScrollViewer { Content = Create(() => { saved = true; dialog.Hide(); }) };
        await dialog.ShowAsync();
        return saved;
    }
}
