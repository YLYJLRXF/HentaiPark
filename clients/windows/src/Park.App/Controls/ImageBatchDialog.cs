using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Park.App.Services;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Windows.ApplicationModel.DataTransfer;

namespace Park.App.Controls;

internal static class ImageBatchDialog
{
    internal sealed record Choice(string Label, Func<Task<byte[]>> Read, Func<Task<byte[]>>? Original = null,
        string? Cover = null, bool Blurred = false);

    internal static async Task CoversAsync(FrameworkElement anchor, IReadOnlyList<WorkItem> items)
    {
        var choices = items.Where(item => !string.IsNullOrEmpty(item.Cover)).Select(item =>
        {
            var source = AppHost.Instance.Sources.GetSource(item.Source)?.Manifest;
            async Task<byte[]> Original()
            {
                var pages = await AppHost.Instance.Sources.FetchChapterPagesAsync(item.Source, item.Id, "_");
                if (pages.Count != 1 || string.IsNullOrEmpty(pages[0].Url)) throw new InvalidDataException();
                return await AppHost.Instance.Images.FetchImageBytesAsync(source, pages[0].Url!, pages[0].Headers);
            }
            return new Choice(item.Title, () => AppHost.Instance.Images.FetchImageBytesAsync(source, item.Cover),
                item.Pages == 1 && source?.Category == "illustration" ? Original : null,
                item.Cover, item.CoverBlurred || AppSettings.Instance.BlurCovers);
        }).ToList();
        await ShowAsync(anchor, choices, -1);
    }

    internal static async Task ShowAsync(FrameworkElement anchor, IReadOnlyList<Choice> choices, int initial)
    {
        if (anchor.XamlRoot is not { } root || choices.Count == 0) return;
        bool covers = choices[0].Cover != null;
        var grid = new GridView
        {
            SelectionMode = ListViewSelectionMode.Multiple, IsMultiSelectCheckBoxEnabled = true,
            Height = Math.Clamp(root.Size.Height - 330, 100, 420), Width = Math.Clamp(root.Size.Width - 120, 170, 452),
        };
        var dialog = new ContentDialog { XamlRoot = root, Title = L.Tr("批量复制"),
            PrimaryButtonText = L.Tr(covers ? "复制封面" : "复制图片"), CloseButtonText = L.Tr("取消") };
        var original = new CheckBox { Content = L.Tr("复制原图"), IsChecked = true };
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var select = new Button { Content = L.Tr("全选") };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        bar.Children.Add(select);
        bar.Children.Add(count);
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(bar);
        panel.Children.Add(grid);
        panel.Children.Add(original);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(status);
        dialog.Content = panel;
        foreach (var choice in choices)
        {
            var stack = new StackPanel { Width = 132, Spacing = 4, Padding = new Thickness(4) };
            if (covers)
            {
                var image = new Image { Height = 118, Stretch = Stretch.Uniform, Opacity = choice.Blurred ? 0.18 : 1 };
                stack.Children.Add(image);
                image.Loaded += async (_, _) =>
                {
                    if (image.Source == null) await WorkCardBuilder.LoadImageAsync(image, choice.Read);
                };
            }
            stack.Children.Add(new TextBlock { Text = choice.Label, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = covers ? new Thickness(0) : new Thickness(26, 8, 0, 8) });
            ToolTipService.SetToolTip(stack, choice.Label);
            grid.Items.Add(stack);
        }

        void Update()
        {
            int n = grid.SelectedItems.Count;
            count.Text = L.Tr("已选择 {value0} 项", new Dictionary<string, object?> { ["value0"] = n });
            select.Content = L.Tr(n == choices.Count ? "取消全选" : "全选");
            dialog.IsPrimaryButtonEnabled = n > 0;
            bool canUseOriginal = covers && choices.All(x => x.Original != null);
            original.Visibility = canUseOriginal ? Visibility.Visible : Visibility.Collapsed;
            dialog.PrimaryButtonText = L.Tr(!covers ? "复制图片" :
                canUseOriginal && original.IsChecked == true ? "复制原图" : "复制封面");
        }
        grid.SelectionChanged += (_, _) => Update();
        original.Click += (_, _) => Update();
        select.Click += (_, _) =>
        {
            if (grid.SelectedItems.Count == choices.Count) grid.SelectedItems.Clear();
            else grid.SelectAll();
        };
        if (initial >= 0 && initial < choices.Count)
        {
            grid.SelectedIndex = initial;
            grid.Loaded += (_, _) => grid.ScrollIntoView(grid.Items[initial]);
        }
        Update();
        using var cancel = new CancellationTokenSource();
        var token = cancel.Token;
        var busy = false;
        void CancelOnLeave(object sender, RoutedEventArgs args) => cancel.Cancel();
        anchor.Unloaded += CancelOnLeave;
        dialog.Closing += (_, _) => cancel.Cancel();
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            e.Cancel = true;
            if (busy) return;
            busy = true;
            grid.IsEnabled = select.IsEnabled = original.IsEnabled = dialog.IsPrimaryButtonEnabled = false;
            try
            {
                bool originals = original.Visibility == Visibility.Visible && original.IsChecked == true;
                var reads = grid.SelectedItems.Select(x => grid.Items.IndexOf(x)).Order()
                    .Select(i => originals ? choices[i].Original! : choices[i].Read).ToList();
                var (package, copied) = await ImageBatchFiles.PrepareAsync(reads,
                    n => status.Text = $"{L.Tr("加载中…")} {n} / {reads.Count}", token);
                if (token.IsCancellationRequested || !anchor.IsLoaded) return;
                if (!Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false }))
                    throw new IOException();
                Clipboard.Flush();
                status.Text = L.Tr("已复制 {count} 张图片", new Dictionary<string, object?> { ["count"] = copied });
                if (copied != reads.Count)
                    status.Text += " · " + L.Tr("{count} 张失败", new Dictionary<string, object?> { ["count"] = reads.Count - copied });
                dialog.CloseButtonText = L.Tr("关闭");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch { status.Text = L.Tr("复制失败，请重试"); }
            finally
            {
                busy = false;
                if (!token.IsCancellationRequested)
                {
                    grid.IsEnabled = select.IsEnabled = original.IsEnabled = true;
                    Update();
                }
            }
        };
        try { await dialog.ShowAsync(); }
        finally { anchor.Unloaded -= CancelOnLeave; }
    }
}
