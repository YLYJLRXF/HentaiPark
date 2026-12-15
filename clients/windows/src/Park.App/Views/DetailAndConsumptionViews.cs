using System.Text.Json.Nodes;
using Park.Engine.Network;
using Park.Engine.Runtime;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Park.App.Controls;
using Park.App.Interop;
using Park.App.Services;
using Park.App.Shell;
using Park.App.Theme;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Library;
using Windows.Media.Core;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;
using Windows.System;

namespace Park.App.Views;

public sealed class DetailPosition
{
    public double Vertical { get; set; }
    public double Horizontal { get; set; }
}

public static class WorkDetailAndReadersViews
{
    private static StackPanel CreateTagSection(WorkDetail detail, WorkNavigationCallbacks callbacks, Func<string, string> translate, List<string> selected)
    {
        var panel = new StackPanel { Spacing = 8 };
        var tags = detail.TagGroups.SelectMany(group => group.Tags).ToList();
        var available = tags.Where(tag => !string.IsNullOrEmpty(tag.SearchTerm)).Select(tag => tag.SearchTerm).Distinct().Count();
        selected.RemoveAll(term => !tags.Any(tag => tag.SearchTerm == term));
        var selecting = available >= 2 && selected.Count > 0;
        var maxTerms = detail.Item.RawJson["tagSearchMaxTerms"]?.GetValue<int>();
        var maxLength = detail.Item.RawJson["tagSearchMaxLength"]?.GetValue<int>();
        void Render()
        {
            panel.Children.Clear();
            var toggles = new List<(Microsoft.UI.Xaml.Controls.Primitives.ToggleButton Button, string Term)>();
            var submit = new Button { Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            void UpdateSelection()
            {
                submit.Content = L.Tr("搜索（{count}）", new Dictionary<string, object?> { ["count"] = selected.Count });
                submit.IsEnabled = selected.Count >= 2;
                foreach (var (button, term) in toggles)
                {
                    button.IsEnabled = selected.Contains(term) ||
                        ((!maxTerms.HasValue || selected.Count < maxTerms) &&
                         (!maxLength.HasValue || string.Join(" ", selected.Append(term)).Length <= maxLength));
                }
            }

            if (available >= 2)
            {
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (selecting)
                {
                    submit.Click += (_, _) => {
                        var first = tags.First(tag => tag.SearchTerm == selected[0]);
                        callbacks.SearchTagInSource?.Invoke(detail.Item.Source, string.Join(" ", selected), first.Filters ?? new System.Text.Json.Nodes.JsonObject());
                    };
                    actions.Children.Add(submit);
                }
                actions.Children.Add(ParkKit.TonalButton(L.Tr(selecting ? "取消" : "多选标签"), onClick: () => {
                    selecting = !selecting;
                    selected.Clear();
                    Render();
                }));
                panel.Children.Add(actions);
            }

            foreach (var group in detail.TagGroups)
            {
                var entries = (selecting
                    ? group.Tags.Where(tag => !string.IsNullOrEmpty(tag.SearchTerm))
                    : group.Tags.Take(24)).ToList();
                if (entries.Count == 0) continue;
                panel.Children.Add(new TextBlock { Text = translate(group.Label), FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold, Foreground = ParkTheme.Brush(ParkTheme.Current.OnSurfaceVariant) });
                var wrap = new GridView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = false };
                foreach (var tag in entries)
                {
                    if (selecting && tag.SearchTerm is string term)
                    {
                        var toggle = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton {
                            Content = tag.Name, IsChecked = selected.Contains(term), MinHeight = 28, Padding = new Thickness(10, 3, 10, 3),
                        };
                        toggle.Click += (_, _) => {
                            if (toggle.IsChecked == true && !selected.Contains(term)) selected.Add(term);
                            else selected.Remove(term);
                            foreach (var (peer, value) in toggles)
                                if (value == term) peer.IsChecked = selected.Contains(term);
                            UpdateSelection();
                        };
                        toggles.Add((toggle, term));
                        wrap.Items.Add(toggle);
                    }
                    else
                    {
                        var chip = ParkKit.TonalButton(tag.Name, onClick: () =>
                            callbacks.SearchTagInSource?.Invoke(detail.Item.Source, tag.Keyword, tag.Filters));
                        chip.MinHeight = 28;
                        chip.Padding = new Thickness(10, 3, 10, 3);
                        wrap.Items.Add(chip);
                    }
                }
                panel.Children.Add(wrap);
            }
            if (selecting) UpdateSelection();
        }
        Render();
        return panel;
    }

    public static FrameworkElement CreateWorkDetailView(
        WorkItem initialWork,
        MainWindow hostWindow,
        WorkNavigationCallbacks callbacks,
        List<string>? selectedTags = null, DetailPosition? position = null)
    {
        selectedTags ??= [];
        var c = ParkTheme.Current;
        var stageHost = new Grid { Padding = new Thickness(24, 18, 24, 32) };
        stageHost.Children.Add(new ProgressRing { IsActive = true, Width = 38, Height = 38 });

        var revealBlockedTemporarily = false;

        async Task LoadDetailAsync()
        {
            try
            {
                var srcRec = AppHost.Instance.Sources.GetSource(initialWork.Source);
                var savedCard = initialWork.MediaKind == "tavern" ? (await AppHost.Instance.Backups.CardForAsync(initialWork.Uid)).FirstOrDefault() : null;
                var detail = savedCard != null
                    ? new WorkDetail(initialWork,"","",[],null,"_",[],[],[],[])
                    : await AppHost.Instance.Sources.FetchDetailAsync(initialWork.Source, initialWork.Id, initialWork);
                var isFav = await AppHost.Instance.Library.IsFavoriteAsync(detail.Item.Source, detail.Item.Id);
                var chProgress = await AppHost.Instance.Library.GetChapterProgressAsync(detail.Item.Source, detail.Item.Id);
                var notes = await AppHost.Instance.Backups.NotesForAsync(detail.Item.Uid);
                var recentHist = (await AppHost.Instance.Library.GetHistoryAsync(1,
                    source: detail.Item.Source, workId: detail.Item.Id)).FirstOrDefault();

                stageHost.DispatcherQueue.TryEnqueue(() =>
                {
                    stageHost.Children.Clear();
                    if (!revealBlockedTemporarily && AppHost.Instance.CurrentBlockEngine.IsBlocked(detail))
                    {
                        var revealBtn = ParkKit.TonalButton(L.Tr("临时显示本页已屏蔽内容"), "\uE7B3", onClick: () =>
                        {
                            revealBlockedTemporarily = true;
                            _ = LoadDetailAsync();
                        });
                        stageHost.Children.Add(ParkKit.EmptyState("\uE7BA", L.Tr("已隐藏屏蔽内容"), detail.Item.Source, revealBtn));
                        return;
                    }

                    var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    var outer = new StackPanel { Spacing = 24, MaxWidth = 1220 };

                    // Wide-screen dual-column gallery header (cover left, title + actions + metadata right)
                    var heroGrid = new Grid { ColumnSpacing = 28, RowSpacing = 18 };
                    heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
                    heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var coverBox = new Grid
                    {
                        Width = 260,
                        MinHeight = 340,
                        MaxHeight = 420,
                        CornerRadius = new CornerRadius(12),
                        Background = ParkTheme.Brush(c.Card),
                        BorderBrush = ParkTheme.Brush(c.OutlineVariant),
                        BorderThickness = new Thickness(1),
                    };
                    var phIcon = new FontIcon
                    {
                        Glyph = ParkKit.MediaSemanticGlyph(detail.Item.MediaKind),
                        FontSize = 40,
                        Foreground = ParkTheme.Brush(c.OnSurfaceVariant),
                    };
                    var coverImg = new Image { Stretch = Stretch.Uniform };
                    coverBox.Children.Add(phIcon);
                    coverBox.Children.Add(coverImg);
                    if (!string.IsNullOrEmpty(detail.Item.Cover))
                        _ = WorkCardBuilder.LoadCoverIntoImageAsync(srcRec?.Manifest, detail.Item.Cover, coverImg, phIcon, copyable: true);
                    heroGrid.Children.Add(coverBox);

                    var rightCol = new StackPanel { Spacing = 14 };
                    // Full natural-wrapping serif title per DESIGN.md
                    rightCol.Children.Add(ParkKit.SerifHeader(detail.Item.Title, 26));

                    if (!string.IsNullOrEmpty(detail.Item.Subtitle))
                    {
                        rightCol.Children.Add(new TextBlock
                        {
                            Text = detail.Item.Subtitle,
                            FontFamily = ParkTheme.SansFont,
                            FontSize = 14,
                            Foreground = ParkTheme.Brush(c.OnSurfaceVariant),
                            TextWrapping = TextWrapping.Wrap,
                        });
                    }

                    // Primary + Secondary Action Bar
                    var continueTarget = PlaybackResolver.Resolve(detail, recentHist, chProgress);
                    var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

                    var primaryLabel = detail.Item.MediaKind switch
                    {
                        "video" or "voice" => L.Tr("播放"),
                        "novel" => L.Tr("阅读"),
                        "game" => srcRec?.Manifest.Capabilities.OnlineGame == true ? L.Tr("开始游戏") : L.Tr("游戏资源"),
                        "tavern" => L.Tr("酒馆"),
                        _ => L.Tr("阅读"),
                    };

                    actionRow.Children.Add(ParkKit.PrimaryButton(primaryLabel, "\uE768", () =>
                    {
                        OpenConsumptionView(detail, continueTarget.ChapterId, continueTarget.ChapterTitle, continueTarget.Page, continueTarget.PositionSeconds, hostWindow);
                    }));

                    if (detail.Item.MediaKind == "game" && srcRec?.Manifest.Capabilities is { OnlineGame: true, GameResources: true })
                        actionRow.Children.Add(ParkKit.TonalButton(L.Tr("游戏资源"), onClick: () =>
                            hostWindow.NavigatePrimary(() => SpecialContent(detail, "gameResources"))));

                    var favBtn = ParkKit.TonalButton(L.Tr("收藏"), isFav ? "\uE735" : "\uE734", selected: isFav);
                    favBtn.Click += async (_, _) =>
                    {
                        isFav = !isFav;
                        await AppHost.Instance.Library.SetFavoriteAsync(detail.Item, isFav);
                        _ = LoadDetailAsync();
                    };
                    actionRow.Children.Add(favBtn);

                    if (srcRec?.Manifest.Capabilities.Chapter == true)
                    {
                        actionRow.Children.Add(ParkKit.TonalButton(L.Tr("下载"), "\uE896", onClick: async () =>
                        {
                            foreach (var ch in detail.EffectiveChapters)
                                await AppHost.Instance.Downloads.EnqueueAsync(detail.Item, ch.Id, ch.Title);
                        }));
                    }

                    if (!string.IsNullOrEmpty(detail.Url) && Uri.TryCreate(detail.Url, UriKind.Absolute, out var origUri))
                    {
                        actionRow.Children.Add(ParkKit.TonalButton("URL", "\uE8A7", onClick: () => _ = Launcher.LaunchUriAsync(origUri)));
                    }

                    rightCol.Children.Add(actionRow);

                    // Description
                    if (!string.IsNullOrWhiteSpace(detail.Description))
                    {
                        rightCol.Children.Add(new TextBlock
                        {
                            Text = detail.Description,
                            FontFamily = ParkTheme.SansFont,
                            FontSize = 13.5,
                            Foreground = ParkTheme.Brush(c.OnSurface),
                            TextWrapping = TextWrapping.Wrap,
                            IsTextSelectionEnabled = true,
                        });
                    }

                    if (detail.TagGroups.Count > 0)
                        rightCol.Children.Add(CreateTagSection(detail, callbacks, label => L.TranslatePlugin(srcRec?.Manifest.I18n, label), selectedTags));

                    Grid.SetColumn(rightCol, 1);
                    heroGrid.Children.Add(rightCol);
                    outer.Children.Add(heroGrid);

                    foreach (var note in notes.OfType<JsonObject>())
                    {
                        var label = note["note"]?.ToString();
                        if (string.IsNullOrEmpty(label)) label = note["quote"]?.ToString();
                        var chapter = note["chapterId"]!.GetValue<string>();
                        outer.Children.Add(ParkKit.TonalButton(label is {Length: >0} ? label : L.Tr("标注"), onClick: () =>
                            hostWindow.NavigatePrimary(() => CreateNovelReaderView(detail,chapter,chapter,hostWindow,note["offset"]!.GetValue<int>()))));
                    }

                    // Chapters / Episodes List
                    if (detail.EffectiveChapters.Count > 0 && detail.Item.MediaKind is ("novel" or "comic" or "voice" or "video"))
                    {
                        var chRows = detail.EffectiveChapters.Select(ch =>
                        {
                            chProgress.TryGetValue(ch.Id, out var snap);
                            var rowGrid = new Grid();
                            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                            var titleLbl = new TextBlock
                            {
                                Text = snap?.Read == true ? $"✓ {ch.Title}" : ch.Title,
                                FontFamily = ParkTheme.SansFont,
                                Foreground = ParkTheme.Brush(snap?.Read == true ? c.OnSurfaceVariant : c.OnSurface),
                                VerticalAlignment = VerticalAlignment.Center,
                            };
                            rowGrid.Children.Add(titleLbl);

                            var capturedCh = ch;
                            var openChBtn = ParkKit.TonalButton(primaryLabel, "\uE768", onClick: () =>
                            {
                                OpenConsumptionView(detail, capturedCh.Id, capturedCh.Title, snap?.LastPage ?? 0, snap?.Position ?? 0, hostWindow);
                            });
                            Grid.SetColumn(openChBtn, 1);
                            rowGrid.Children.Add(openChBtn);
                            return (UIElement)rowGrid;
                        });
                        outer.Children.Add(ParkKit.RowGroupCard($"{detail.EffectiveChapters.Count}", chRows));
                    }

                    // Related Works Shelf
                    if (detail.Related.Count > 0)
                    {
                        var relScroll = new ScrollViewer
                        {
                            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        };
                        var relRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                        foreach (var r in detail.Related.Where(w => !AppHost.Instance.CurrentBlockEngine.IsBlocked(w)))
                            relRow.Children.Add(WorkCardBuilder.CreateCard(r, callbacks, width: 162));
                        relScroll.Content = relRow;
                        if (position != null)
                        {
                            relScroll.Loaded += (_, _) => relScroll.ChangeView(position.Horizontal, null, null, true);
                            relScroll.ViewChanged += (_, _) => { if (relScroll.IsLoaded) position.Horizontal = relScroll.HorizontalOffset; };
                        }
                        outer.Children.Add(relScroll);
                    }

                    scroll.Content = outer;
                    if (position != null)
                    {
                        scroll.Loaded += (_, _) => scroll.ChangeView(null, position.Vertical, null, true);
                        scroll.ViewChanged += (_, _) => { if (scroll.IsLoaded) position.Vertical = scroll.VerticalOffset; };
                    }
                    stageHost.Children.Add(scroll);
                });
            }
            catch (Exception ex)
            {
                stageHost.DispatcherQueue.TryEnqueue(() =>
                {
                    stageHost.Children.Clear();
                    var retry = ParkKit.PrimaryButton(L.Tr("重试"), "\uE72C", () => _ = LoadDetailAsync());
                    var source = AppHost.Instance.Sources.GetSource(initialWork.Source);
                    if (ex is SourceError { Code: "LOGIN_REQUIRED" } && source != null && SiteAccountDialog.Supported(source))
                        retry = SiteAccountDialog.Entry(stageHost, source, LoadDetailAsync, true);
                    var state = ParkKit.EmptyState("\uE783", ex.Message, initialWork.Source, retry);
                    if (ex is SourceError { Code: "LOGIN_REQUIRED" } && source != null &&
                        (SiteAccountDialog.Website(source, initialWork.RawJson["url"]?.ToString()) ??
                         SiteAccountDialog.Website(source)) is { } external)
                    {
                        external.HorizontalAlignment = HorizontalAlignment.Center;
                        ((StackPanel)state.Child).Children.Add(external);
                    }
                    stageHost.Children.Add(state);
                });
            }
        }

        _ = LoadDetailAsync();
        return stageHost;
    }

    private static void OpenConsumptionView(
        WorkDetail detail,
        string chapterId,
        string chapterTitle,
        int startPage,
        int startPositionSec,
        MainWindow hostWindow)
    {
        var caps = AppHost.Instance.Sources.GetSource(detail.Item.Source)?.Manifest.Capabilities;
        hostWindow.NavigatePrimary(() => detail.Item.MediaKind switch
        {
            "novel" when caps?.TextChapter == true => CreateNovelReaderView(detail, chapterId, chapterTitle, hostWindow, startPage),
            "video" or "voice" when caps?.Videos == true => CreateMediaPlayerView(detail, chapterId, chapterTitle, startPositionSec, hostWindow),
            "comic" when caps?.Chapter == true => CreateComicReaderView(detail, chapterId, chapterTitle, startPage, hostWindow),
            "article" when detail.Blocks.Count > 0 => ArticleBody(detail),
            "tavern" => SpecialContent(detail, "tavernAsset"),
            "game" when caps?.OnlineGame == true => SpecialContent(detail, "onlineGame"),
            "game" when caps?.GameResources == true => SpecialContent(detail, "gameResources"),
            _ => ParkKit.EmptyState("\uE783", L.Tr("站点不支持此操作"), detail.Item.Title)
        });
    }

    private static FrameworkElement ArticleBody(WorkDetail detail)
    {
        var c = ParkTheme.Current;
        var articleStack = new StackPanel { Spacing = 14, MaxWidth = 820 };
        foreach (var blk in detail.Blocks)
        {
            if (blk.Type == "text" && !string.IsNullOrWhiteSpace(blk.Text))
            {
                articleStack.Children.Add(new TextBlock
                {
                    Text = blk.Text,
                    FontFamily = ParkTheme.SansFont,
                    FontSize = 15,
                    LineHeight = 26,
                    Foreground = ParkTheme.Brush(c.OnSurface),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                });
            }
            else if (blk.Type == "image" && !string.IsNullOrEmpty(blk.Url))
            {
                var blkImg = new Image { MaxHeight = 680, Stretch = Stretch.Uniform };
                _ = WorkCardBuilder.LoadCoverIntoImageAsync(AppHost.Instance.Sources.GetSource(detail.Item.Source)?.Manifest, blk.Url, blkImg, copyable: true);
                articleStack.Children.Add(blkImg);
            }
        }
        return new ScrollViewer { Content = articleStack };
    }

    private static Button GameChannelButton(WorkItem item, JsonObject resource, JsonObject channel)
    {
        var label = string.Join(" · ", new[] { resource["title"], channel["label"], channel["size"] }.Where(n => n != null));
        var expired = resource["status"]?.ToString() == "expired" || channel["status"]?.ToString() == "expired";
        var button = ParkKit.TonalButton(expired ? $"{label} · {L.Tr("已失效")}" : label);
        button.IsEnabled = !expired;
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            var dialog = new ContentDialog { XamlRoot = button.XamlRoot, Title = label, CloseButtonText = L.Tr("关闭") };
            try
            {
                if (AppHost.Instance.Sources.GetSource(item.Source)?.Manifest.Capabilities.ResolveGameResource != true)
                    throw new SourceError("UNSUPPORTED", "站点不支持此操作");
                if (channel["requiresReply"]?.GetValue<bool>() == true)
                {
                    var reply = channel["replyText"]?.ToString();
                    if (string.IsNullOrWhiteSpace(reply)) throw new InvalidOperationException();
                    var confirm = new ContentDialog { XamlRoot = button.XamlRoot, Title = L.Tr("以你的账号发帖？"),
                        Content = $"{item.Title}\n\n{L.Tr("回复内容")}\n{reply}", PrimaryButtonText = L.Tr("回复并获取链接"), CloseButtonText = L.Tr("取消") };
                    if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
                }
                var result = await AppHost.Instance.Sources.ResolveGameChannelAsync(item,
                    resource["id"]!.ToString(), channel["id"]!.ToString());
                var urls = result?["urls"] is JsonArray list ? list.Select(n => n?.ToString()).ToList() : [];
                if (urls.Count == 0) urls.Add(result?["url"]?.ToString());
                var fields = new List<string>();
                for (var i = 0; i < urls.Count; i++)
                {
                    if (!Uri.TryCreate(urls[i], UriKind.Absolute, out var uri) ||
                        uri.Scheme is not ("https" or "http" or "ftp" or "ftps" or "magnet" or "ed2k" or "thunder"))
                        throw new FormatException();
                    fields.Add(urls[i]!);
                    var code = result?["extractionCodes"] is JsonArray codes && i < codes.Count ? codes[i]?.ToString() : null;
                    if (string.IsNullOrEmpty(code)) code = result?["extractionCode"]?.ToString();
                    if (!string.IsNullOrEmpty(code)) fields.Add($"{L.Tr("提取码")} · {code}");
                }
                if (result?["archivePassword"]?.ToString() is { Length: > 0 } password)
                    fields.Add($"{L.Tr("解压密码")} · {password}");
                dialog.Content = new TextBlock { Text = string.Join("\n", fields), IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
            }
            catch (SourceError error) { dialog.Content = L.TranslatePlugin(AppHost.Instance.Sources.GetSource(item.Source)?.Manifest.I18n, error.RawMessage, error.Params); }
            catch { dialog.Content = L.Tr("无法打开链接"); }
            finally { button.IsEnabled = true; }
            await dialog.ShowAsync();
        };
        return button;
    }

    private static FrameworkElement SpecialContent(WorkDetail detail, string method)
    {
        var body = new StackPanel { Spacing = 12 };
        var scroll = new ScrollViewer { Content = body };
        void Text(string value) => body.Children.Add(new TextBlock { Text=value, TextWrapping=TextWrapping.Wrap, IsTextSelectionEnabled=true });
        void ShowSession(JsonNode session)
        {
            body.Children.Clear();
            Text(session["title"]!.ToString());
            foreach (var message in session["messages"]!.AsArray())
                Text(message!["content"]!.ToString());
            Text(L.Tr("Windows 可查看角色资源和会话，生成回复需使用其他客户端。"));
        }
        async Task Load()
        {
            try
            {
                if (method == "tavernAsset")
                {
                    var sessions = await AppHost.Instance.Backups.SessionsForAsync(detail.Item.Uid);
                    foreach (var session in sessions.OfType<JsonObject>())
                        body.Children.Add(ParkKit.TonalButton(session["title"]!.ToString(), onClick: () => ShowSession(session)));

                }
                var saved = method == "tavernAsset" ? (await AppHost.Instance.Backups.CardForAsync(detail.Item.Uid)).FirstOrDefault() : null;
                var value = saved ?? await AppHost.Instance.Sources.OpenSpecialContentAsync(detail.Item,method);
                if (method == "gameResources")
                {
                    foreach (var resource in value!.AsArray().OfType<JsonObject>())
                        foreach (var channel in resource["channels"]!.AsArray().OfType<JsonObject>())
                            body.Children.Add(GameChannelButton(detail.Item, resource, channel));
                    if (body.Children.Count == 0) Text(L.Tr("暂无内容"));
                }
                else if (method == "onlineGame")
                {
                    var manifest = AppHost.Instance.Sources.GetSource(detail.Item.Source)!.Manifest;
                    bool Allowed(Uri uri) => uri.Scheme == "https" && uri.Port == 443 && uri.UserInfo.Length == 0 &&
                        PublicAddressValidator.HostInDomains(uri.IdnHost,manifest.Domains);
                    if (value?["kind"]?.ToString() != "html" || !Uri.TryCreate(value["url"]?.ToString(),UriKind.Absolute,out var url) || !Allowed(url))
                    { Text(L.Tr("该游戏暂不支持，请在原站打开")); return; }
                    var game = new Window { Title = detail.Item.Title };
                    var surface = new Grid();
                    game.Content = surface;
                    var env = await AppHost.Instance.JsEngine.EnsureEnvironmentAsync();
                    var options = env.CreateCoreWebView2ControllerOptions();
                    options.ProfileName = WebViewJsEngine.BuildGameProfileName(detail.Item.Source,value["storageId"]?.ToString() ?? detail.Item.Id);
                    var controller = await env.CreateCoreWebView2ControllerAsync(WinRT.Interop.WindowNative.GetWindowHandle(game), options);
                    var core = controller.CoreWebView2;
                    var closed = false;
                    game.Closed += (_,_) => { closed = true; controller.Close(); };
                    if (core.Profile.ProfileName != options.ProfileName) { game.Close(); throw new InvalidOperationException(L.Tr("该游戏暂不支持，请在原站打开")); }
                    core.NavigationStarting += (_, e) => e.Cancel = !Uri.TryCreate(e.Uri,UriKind.Absolute,out var next) || !Allowed(next) || next.Host != url.Host;
                    core.Settings.IsWebMessageEnabled = false;
                    core.Settings.AreHostObjectsAllowed = false;
                    core.AddWebResourceRequestedFilter("*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += (_, e) => {
                        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var requested) || !Allowed(requested))
                            e.Response = env.CreateWebResourceResponse(Stream.Null,403,"Blocked","");
                    };
                    core.NewWindowRequested += (_,e) => e.Handled = true;
                    core.PermissionRequested += (_,e) => e.State = Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Deny;
                    core.DownloadStarting += (_,e) => e.Cancel = true;
                    void Resize()
                    {
                        var size = game.AppWindow.ClientSize;
                        controller.Bounds = new System.Drawing.Rectangle(0,0,size.Width,size.Height);
                    }
                    surface.SizeChanged += (_,_) => Resize();
                    game.Activate();
                    Resize();
                    controller.IsVisible = true;
                    scroll.Unloaded += (_,_) => { if (!closed) game.Close(); };
                    core.Navigate(url.AbsoluteUri);
                    Text(detail.Item.Title);
                }
                else
                {
                    var card = value?["data"];
                    var format = value?["format"]?.ToString() ?? "json";
                    byte[]? original = null;
                    if (value?["format"]?.ToString() == "png")
                    {
                        var uri = new Uri(value["url"]!.GetValue<string>());
                        var domains = AppHost.Instance.Sources.GetSource(detail.Item.Source)!.Manifest.Domains;
                        var bytes = await AppHost.Instance.Http.DownloadBytesValidatedAsync(uri,null,12 * 1024 * 1024,CancellationToken.None,domains);
                        card = ReadingAndTavernBackup.DecodeCard("png",bytes);
                        original = bytes;
                    }
                    var fields = card?["data"] ?? card;
                    if (saved == null && card != null) original ??= System.Text.Encoding.UTF8.GetBytes(card.ToJsonString());
                    Text(fields?["name"]?.ToString() ?? detail.Item.Title);
                    if (fields?["entries"] is JsonNode entries) Text(entries.ToJsonString());
                    else Text(fields?["description"]?.ToString() ?? fields?["first_mes"]?.ToString() ?? L.Tr("暂无内容"));
                    if (value?["kind"]?.ToString() == "character" && card is JsonObject character)
                    {
                        var start = ParkKit.TonalButton(L.Tr("开始对话"));
                        start.Click += async (_,_) => {
                            start.IsEnabled = false;
                            try { ShowSession(await AppHost.Instance.Backups.StartConversationAsync(detail.Item,character,format,original)); }
                            catch (Exception ex) { Text(ex.Message); start.IsEnabled = true; }
                        };
                        body.Children.Add(start);
                    }
                    Text(L.Tr("Windows 可查看角色资源和会话，生成回复需使用其他客户端。"));
                }
            }
            catch (SourceError error)
            {
                scroll.Content = body;
                Text(L.TranslatePlugin(AppHost.Instance.Sources.GetSource(detail.Item.Source)?.Manifest.I18n, error.RawMessage, error.Params));
            }
            catch (Exception ex) { scroll.Content = body; Text(ex.Message); }
        }
        scroll.Loaded += async (_,_) => await Load();
        return scroll;
    }

    public static FrameworkElement CreateComicReaderView(
        WorkDetail detail,
        string chapterId,
        string chapterTitle,
        int initialPage,
        MainWindow hostWindow, DownloadTaskItem? offline = null)
    {
        var c = ParkTheme.Current;
        var srcManifest = AppHost.Instance.Sources.GetSource(detail.Item.Source)?.Manifest;
        var root = new Grid
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 11, 10, 9)),
            IsTabStop = true,
        };

        var canvasHost = new Grid();
        root.Children.Add(canvasHost);

        // Eye-care warm / dim filter overlay (hit-test invisible)
        var filterOverlay = new Border
        {
            IsHitTestVisible = false,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(
                (byte)Math.Round(AppSettings.Instance.ReaderWarm * 90), 255, 190, 110)),
        };
        root.Children.Add(filterOverlay);

        // Floating Acrylic ReaderChrome (never reflows underlying comic image!)
        var pageBadge = new TextBlock
        {
            Text = "…",
            FontFamily = ParkTheme.MonoFont,
            FontSize = 13,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 236, 233, 227)),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var dualMode = AppSettings.Instance.ReaderDual;
        var verticalMode = AppSettings.Instance.ReaderMode == ReaderPageMode.Vertical;
        var pages = new List<ChapterPage>();
        var currentIndex = Math.Max(0, initialPage);

        var local = new SortedDictionary<int, string>();
        var visible = new List<(Image Image, ChapterPage Page)>();
        ChapterPage? selected = null;
        Task<byte[]> Read(ChapterPage page) => offline != null
            ? File.ReadAllBytesAsync(local[page.Index])
            : AppHost.Instance.Images.FetchImageBytesAsync(srcManifest, page.Url!, page.Headers);

        void Bind(Image image, ChapterPage page)
        {
            visible.Add((image, page));
            image.PointerPressed += (_, _) => selected = page;
            WorkCardBuilder.EnableImageCopy(image, () => Read(page));
            _ = WorkCardBuilder.LoadImageAsync(image, () => Read(page));
        }

        void CopyCurrent()
        {
            if (visible.Count == 0) return;
            var page = selected ?? pages[currentIndex];
            if (verticalMode)
            {
                var middle = canvasHost.ActualHeight / 2;
                page = visible.MinBy(v => Math.Abs(v.Image.TransformToVisual(canvasHost)
                    .TransformPoint(new Windows.Foundation.Point(0, v.Image.ActualHeight / 2)).Y - middle)).Page;
            }
            _ = WorkCardBuilder.CopyImageAsync(root, () => Read(page));
        }

        var chromeBar = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(24, 0, 24, 22),
            Padding = new Thickness(18, 10, 18, 10),
            CornerRadius = new CornerRadius(18),
            Background = ParkTheme.Brush(c.ContainerHigh),
            BorderBrush = ParkTheme.Brush(c.OutlineVariant),
            BorderThickness = new Thickness(1),
        };

        var chromeStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var prevBtn = ParkKit.TonalButton("←");
        var nextBtn = ParkKit.TonalButton("→");
        var dualBtn = ParkKit.TonalButton(L.Tr("双页并排"), selected: dualMode);
        var fullBtn = ParkKit.TonalButton("F11", "\uE740", onClick: () => NativeWindowHelper.ToggleFullScreen(hostWindow));

        chromeStack.Children.Add(prevBtn);
        chromeStack.Children.Add(pageBadge);
        chromeStack.Children.Add(nextBtn);
        chromeStack.Children.Add(dualBtn);
        chromeStack.Children.Add(ParkKit.TonalButton(L.Tr("复制图片"), "\uE8C8", onClick: CopyCurrent));
        var batch = ParkKit.TonalButton(L.Tr("批量复制"), "\uE8C8");
        batch.Visibility = Visibility.Collapsed;
        batch.Click += async (_, _) =>
        {
            var choices = pages.Select((page, index) => new ImageBatchDialog.Choice(
                L.Tr("第 {value0} 页", new Dictionary<string, object?> { ["value0"] = index + 1 }),
                () => Read(page))).ToList();
            await ImageBatchDialog.ShowAsync(root, choices, selected == null ? currentIndex : pages.IndexOf(selected));
        };
        chromeStack.Children.Add(batch);
        chromeStack.Children.Add(fullBtn);
        chromeBar.Child = chromeStack;
        root.Children.Add(chromeBar);

        void RenderCurrentSpread()
        {
            if (pages.Count == 0) return;
            currentIndex = Math.Clamp(currentIndex, 0, pages.Count - 1);
            pageBadge.Text = $"{currentIndex + 1} / {pages.Count}";

            _ = AppHost.Instance.Library.RecordReadingProgressAsync(
                detail.Item, chapterId, chapterTitle, currentIndex, pages.Count, currentIndex >= pages.Count - 1);

            visible.Clear();
            selected = null;
            canvasHost.Children.Clear();
            if (verticalMode)
            {
                var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, ZoomMode = ZoomMode.Enabled };
                var sp = new StackPanel { Spacing = 4, MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Center };
                foreach (var p in pages)
                {
                    var img = new Image { Stretch = Stretch.Uniform, MinHeight = 320 };
                    Bind(img, p);
                    sp.Children.Add(img);
                }
                sv.Content = sp;
                canvasHost.Children.Add(sv);
                return;
            }

            var showSingleCover = dualMode && AppSettings.Instance.ReaderCoverSingle && currentIndex == 0;
            if (!dualMode || showSingleCover || currentIndex + 1 >= pages.Count)
            {
                var sv = new ScrollViewer { ZoomMode = ZoomMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                var img = new Image { Stretch = Stretch.Uniform };
                Bind(img, pages[currentIndex]);
                sv.Content = img;
                canvasHost.Children.Add(sv);
            }
            else
            {
                var spreadGrid = new Grid { ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
                spreadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                spreadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var rtl = AppSettings.Instance.ReaderMode == ReaderPageMode.RightToLeft;
                var leftPage = rtl ? pages[currentIndex + 1] : pages[currentIndex];
                var rightPage = rtl ? pages[currentIndex] : pages[currentIndex + 1];

                var leftImg = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Right };
                var rightImg = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
                Bind(leftImg, leftPage);
                Bind(rightImg, rightPage);

                Grid.SetColumn(leftImg, 0);
                Grid.SetColumn(rightImg, 1);
                spreadGrid.Children.Add(leftImg);
                spreadGrid.Children.Add(rightImg);
                canvasHost.Children.Add(spreadGrid);
            }
        }

        void StepPages(int delta)
        {
            if (pages.Count == 0 || verticalMode) return;
            var stride = dualMode && !(AppSettings.Instance.ReaderCoverSingle && currentIndex == 0 && delta > 0) ? 2 : 1;
            currentIndex = Math.Clamp(currentIndex + delta * stride, 0, pages.Count - 1);
            RenderCurrentSpread();
        }

        prevBtn.Click += (_, _) => StepPages(-1);
        nextBtn.Click += (_, _) => StepPages(1);
        dualBtn.Click += (_, _) =>
        {
            dualMode = !dualMode;
            AppSettings.Instance.ReaderDual = dualMode;
            verticalMode = false;
            RenderCurrentSpread();
        };

        root.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.C && Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
                VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                e.Handled = true;
                CopyCurrent();
            }
            else if (e.Key is VirtualKey.Right or VirtualKey.D or VirtualKey.Space) { e.Handled = true; StepPages(1); }
            else if (e.Key is VirtualKey.Left or VirtualKey.A) { e.Handled = true; StepPages(-1); }
            else if (e.Key == VirtualKey.F11) { e.Handled = true; NativeWindowHelper.ToggleFullScreen(hostWindow); }
        };

        canvasHost.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(canvasHost).Properties.IsLeftButtonPressed)
                chromeBar.Visibility = chromeBar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        };

        async Task LoadContentAsync()
        {
            try
            {
                IReadOnlyList<ChapterPage> loaded;
                if (offline is null)
                    loaded = await AppHost.Instance.Sources.FetchChapterPagesAsync(detail.Item.Source, detail.Item.Id, chapterId);
                else
                {
                    local = await Task.Run(() => Park.Engine.Images.DownloadImage.Pages(offline.DirectoryPath));
                    loaded = local.Keys.Select(i => new ChapterPage(i, null, null, null, [], null, null, null)).ToList();
                    if (loaded.Count == 0) throw new InvalidDataException(L.Tr("没有结果"));
                }
                root.DispatcherQueue.TryEnqueue(() =>
                {
                    pages.AddRange(loaded);
                    batch.Visibility = pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                    RenderCurrentSpread();
                    root.Focus(FocusState.Programmatic);
                });
            }
            catch (Exception ex)
            {
                root.DispatcherQueue.TryEnqueue(() =>
                {
                    canvasHost.Children.Add(ParkKit.EmptyState("\uE783", ex.Message, detail.Item.Title));
                });
            }
        }
        _ = LoadContentAsync();

        return root;
    }

    public static FrameworkElement CreateNovelReaderView(
        WorkDetail detail,
        string chapterId,
        string chapterTitle,
        MainWindow hostWindow, int offset = 0)
    {
        var c = ParkTheme.Current;
        var twoCol = AppSettings.Instance.NovelTwoColumn;
        SpeechSynthesizer? synth = null;
        MediaPlayerElement? ttsAudioHost = new() { Width = 0, Height = 0, AutoPlay = true };

        var outer = new Grid { Padding = new Thickness(28, 16, 28, 20), RowSpacing = 14 };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var colToggle = ParkKit.TonalButton(twoCol ? L.Tr("双栏书页") : L.Tr("单栏限宽"), "\uE8FD");
        var ttsBtn = ParkKit.TonalButton(L.Tr("朗读本章"), "\uE767");
        toolbar.Children.Add(ParkKit.SerifHeader(chapterTitle, 20));
        toolbar.Children.Add(colToggle);
        toolbar.Children.Add(ttsBtn);
        toolbar.Children.Add(ttsAudioHost);
        outer.Children.Add(toolbar);

        var bodyHost = new Border
        {
            Background = ParkTheme.Brush(c.Card),
            BorderBrush = ParkTheme.Brush(c.OutlineVariant),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(32, 26, 32, 26),
        };
        Grid.SetRow(bodyHost, 1);
        outer.Children.Add(bodyHost);

        TextChapterData? loadedText = null;

        void RenderNovel()
        {
            if (loadedText is null) return;
            var fontSize = AppSettings.Instance.NovelFontSize;
            var font = AppSettings.Instance.NovelFont == "serif" ? ParkTheme.SerifFont : ParkTheme.SansFont;

            if (offset > 0 || !twoCol || loadedText.Paragraphs.Count < 4)
            {
                var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                var sp = new StackPanel { Spacing = 14, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Center };
                var position = 0;
                foreach (var para in loadedText.Paragraphs)
                {
                    var paragraph = new TextBlock
                    {
                        Text = "　　" + para,
                        FontFamily = font,
                        FontSize = fontSize,
                        LineHeight = fontSize * 1.75,
                        Foreground = ParkTheme.Brush(c.OnSurface),
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                    };
                    sp.Children.Add(paragraph);
                    if (offset > 0 && offset >= position && offset < position + para.Length + 2)
                    {
                        var at = Math.Min(para.Length, offset-position)+2;
                        paragraph.Loaded += (_,_) => {
                            var pointer = paragraph.Inlines[0].ContentStart.GetPositionAtOffset(at, Microsoft.UI.Xaml.Documents.LogicalDirection.Forward);
                            var rect = pointer.GetCharacterRect(Microsoft.UI.Xaml.Documents.LogicalDirection.Forward);
                            paragraph.StartBringIntoView(new BringIntoViewOptions { TargetRect = rect });
                        };
                    }
                    position += para.Length + 2;
                }
                sv.Content = sp;
                bodyHost.Child = sv;
            }
            else
            {
                var half = (loadedText.Paragraphs.Count + 1) / 2;
                var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                var twoGrid = new Grid { ColumnSpacing = 40 };
                twoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                twoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                StackPanel MakeCol(IEnumerable<string> items)
                {
                    var col = new StackPanel { Spacing = 14 };
                    foreach (var p in items)
                    {
                        col.Children.Add(new TextBlock
                        {
                            Text = "　　" + p,
                            FontFamily = font,
                            FontSize = fontSize,
                            LineHeight = fontSize * 1.75,
                            Foreground = ParkTheme.Brush(c.OnSurface),
                            TextWrapping = TextWrapping.Wrap,
                            IsTextSelectionEnabled = true,
                        });
                    }
                    return col;
                }

                var left = MakeCol(loadedText.Paragraphs.Take(half));
                var right = MakeCol(loadedText.Paragraphs.Skip(half));
                Grid.SetColumn(left, 0);
                Grid.SetColumn(right, 1);
                twoGrid.Children.Add(left);
                twoGrid.Children.Add(right);
                sv.Content = twoGrid;
                bodyHost.Child = sv;
            }
        }

        colToggle.Click += (_, _) =>
        {
            twoCol = !twoCol;
            AppSettings.Instance.NovelTwoColumn = twoCol;
            RenderNovel();
        };

        ttsBtn.Click += async (_, _) =>
        {
            if (loadedText is null) return;
            if (synth is not null)
            {
                ttsAudioHost.MediaPlayer?.Pause();
                synth.Dispose();
                synth = null;
                return;
            }
            try
            {
                synth = new SpeechSynthesizer();
                var textSample = loadedText.FullText.Length > 4000 ? loadedText.FullText[..4000] : loadedText.FullText;
                var speechStream = await synth.SynthesizeTextToStreamAsync(textSample);
                ttsAudioHost.Source = MediaSource.CreateFromStream(speechStream, speechStream.ContentType);
            }
            catch { /* TTS voice unavailable on stripped OS */ }
        };

        outer.Unloaded += (_, _) => synth?.Dispose();

        async Task LoadContentAsync()
        {
            try
            {
                var data = await AppHost.Instance.Sources.FetchNovelChapterAsync(detail.Item.Source, detail.Item.Id, chapterId);
                await AppHost.Instance.Library.RecordReadingProgressAsync(detail.Item, chapterId, chapterTitle, offset, data.FullText.Length, false);
                outer.DispatcherQueue.TryEnqueue(() =>
                {
                    loadedText = data;
                    RenderNovel();
                });
            }
            catch (Exception ex)
            {
                outer.DispatcherQueue.TryEnqueue(() =>
                {
                    bodyHost.Child = ParkKit.EmptyState("\uE783", ex.Message, chapterTitle);
                });
            }
        }
        _ = LoadContentAsync();

        return outer;
    }

    public static FrameworkElement CreateMediaPlayerView(
        WorkDetail detail,
        string episodeId,
        string episodeTitle,
        int startPositionSec,
        MainWindow hostWindow)
    {
        var c = ParkTheme.Current;
        var rootGrid = new Grid { ColumnSpacing = 18, Padding = new Thickness(20, 14, 20, 20), IsTabStop = true };
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });

        var stageCol = new Grid { RowSpacing = 12 };
        stageCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        stageCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var playerElement = new MediaPlayerElement
        {
            AreTransportControlsEnabled = true,
            AutoPlay = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        var videoFrame = new Border
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0)),
            CornerRadius = new CornerRadius(12),
            Child = playerElement,
        };
        stageCol.Children.Add(videoFrame);

        var controlsBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        controlsBar.Children.Add(ParkKit.SerifHeader($"{detail.Item.Title} · {episodeTitle}", 18));

        var pipBtn = ParkKit.TonalButton(L.Tr("置顶画中画"), "\uE8A7", onClick: () => NativeWindowHelper.ToggleCompactOverlay(hostWindow));
        var theaterBtn = ParkKit.TonalButton(L.Tr("剧场宽屏"), "\uE740", onClick: () =>
        {
            rootGrid.ColumnDefinitions[1].Width = rootGrid.ColumnDefinitions[1].Width.Value > 0
                ? new GridLength(0)
                : new GridLength(280);
        });
        controlsBar.Children.Add(pipBtn);
        controlsBar.Children.Add(theaterBtn);
        Grid.SetRow(controlsBar, 1);
        stageCol.Children.Add(controlsBar);
        rootGrid.Children.Add(stageCol);

        // Right Episode Sidebar
        var epRows = detail.EffectiveChapters.Select(ep =>
        {
            var captured = ep;
            return (UIElement)ParkKit.TonalButton(
                ep.Title,
                selected: ep.Id == episodeId,
                onClick: () => hostWindow.NavigatePrimary(() => CreateMediaPlayerView(detail, captured.Id, captured.Title, 0, hostWindow), recordHistory: false));
        });
        var epSidebar = new ScrollViewer { Content = ParkKit.RowGroupCard(L.Tr("播放"), epRows) };
        Grid.SetColumn(epSidebar, 1);
        rootGrid.Children.Add(epSidebar);

        string? activeMediaToken = null;
        double savedPlaybackRate = 1.0;

        // Desktop video shortcuts: Space/K play/pause, Left/Right 10s seek, Up/Down 5% volume, M mute, F fullscreen, Hold Right/Pointer 2x speed
        rootGrid.KeyDown += (_, e) =>
        {
            var mp = playerElement.MediaPlayer;
            if (mp is null) return;
            switch (e.Key)
            {
                case VirtualKey.Space or VirtualKey.K:
                    e.Handled = true;
                    if (mp.PlaybackSession.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing) mp.Pause();
                    else mp.Play();
                    break;
                case VirtualKey.Right:
                    e.Handled = true;
                    mp.PlaybackSession.Position += TimeSpan.FromSeconds(10);
                    break;
                case VirtualKey.Left:
                    e.Handled = true;
                    var nextPos = mp.PlaybackSession.Position - TimeSpan.FromSeconds(10);
                    mp.PlaybackSession.Position = nextPos < TimeSpan.Zero ? TimeSpan.Zero : nextPos;
                    break;
                case VirtualKey.Up:
                    e.Handled = true;
                    mp.Volume = Math.Clamp(mp.Volume + 0.05, 0.0, 1.0);
                    break;
                case VirtualKey.Down:
                    e.Handled = true;
                    mp.Volume = Math.Clamp(mp.Volume - 0.05, 0.0, 1.0);
                    break;
                case VirtualKey.M:
                    e.Handled = true;
                    mp.IsMuted = !mp.IsMuted;
                    break;
                case VirtualKey.F:
                    e.Handled = true;
                    NativeWindowHelper.ToggleFullScreen(hostWindow);
                    break;
            }
        };

        videoFrame.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(videoFrame).Properties.IsRightButtonPressed && playerElement.MediaPlayer is { } mp)
            {
                savedPlaybackRate = mp.PlaybackSession.PlaybackRate;
                mp.PlaybackSession.PlaybackRate = 2.0;
            }
        };
        videoFrame.PointerReleased += (_, _) =>
        {
            if (playerElement.MediaPlayer is { } mp && Math.Abs(mp.PlaybackSession.PlaybackRate - 2.0) < 0.01)
                mp.PlaybackSession.PlaybackRate = savedPlaybackRate;
        };

        rootGrid.Unloaded += (_, _) =>
        {
            if (playerElement.MediaPlayer is { } mp)
            {
                var posSec = (int)mp.PlaybackSession.Position.TotalSeconds;
                var durSec = (int)mp.PlaybackSession.NaturalDuration.TotalSeconds;
                _ = AppHost.Instance.Library.RecordPlaybackPositionAsync(detail.Item, episodeId, episodeTitle, posSec, durSec, false);
                mp.Pause();
            }
            playerElement.Source = null;
            if (activeMediaToken is not null)
                AppHost.Instance.MediaProxy.RevokeSession(activeMediaToken);
        };

        async Task LoadContentAsync()
        {
            try
            {
                var streams = await AppHost.Instance.Sources.FetchVideosAsync(detail.Item.Source, detail.Item.Id, episodeId);
                var chosen = streams.FirstOrDefault(s => s.Preferred) ?? streams.OrderByDescending(s => s.Quality).FirstOrDefault();
                if (chosen is null || !Uri.TryCreate(chosen.Url, UriKind.Absolute, out var upUri)) throw new InvalidOperationException(L.Tr("播放器地址暂不可用"));

                var reg = AppHost.Instance.MediaProxy.RegisterSession(upUri, chosen.Headers, chosen.Format);
                activeMediaToken = reg.SessionId;

                rootGrid.DispatcherQueue.TryEnqueue(() =>
                {
                    playerElement.Source = MediaSource.CreateFromUri(reg.LocalPlaybackUri);
                    if (startPositionSec > 0 && playerElement.MediaPlayer is { } mp)
                        mp.PlaybackSession.Position = TimeSpan.FromSeconds(startPositionSec);
                    rootGrid.Focus(FocusState.Programmatic);
                });
            }
            catch (Exception ex)
            {
                stageCol.Children.Add(ParkKit.EmptyState("\uE783",ex.Message,episodeTitle));
            }
        }
        _ = LoadContentAsync();

        return rootGrid;
    }
}
