using System.Text.Json.Nodes;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Park.App.Controls;
using Park.App.Services;
using Park.App.Theme;
using Park.Core;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Engine.Sources;

namespace Park.App.Views;

internal sealed class BrowseMemory
{
    private readonly List<ScrollViewer> _viewers = [];
    private (double X, double Y)[]? _offsets;
    public BrowseMemory(FrameworkElement root, params ScrollViewer[] viewers)
    {
        _viewers.AddRange(viewers);
        root.Tag = this;
        root.Loaded += (_, _) =>
        {
            if (_offsets is not { } offsets) return;
            _offsets = null;
            root.DispatcherQueue.TryEnqueue(() =>
            {
                if (!root.IsLoaded) return;
                for (int i = 0; i < offsets.Length; i++)
                    _viewers[i].ChangeView(offsets[i].X, offsets[i].Y, null, true);
            });
        };
    }
    public void Track(ScrollViewer viewer) => _viewers.Add(viewer);
    public void Capture() => _offsets = _viewers.Select(s => (s.HorizontalOffset, s.VerticalOffset)).ToArray();
}

public static class DiscoverAndSearchViews
{
    public static FrameworkElement CreateDiscoverView(
        string? activeDomain,
        WorkNavigationCallbacks callbacks,
        Action<string?> onSelectDomain,
        Action<InstalledSourceRecord> onOpenSource,
        Action onOpenRankings,
        Action onOpenReverseSearch)
    {
        var c = ParkTheme.Current;
        var rootScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var contentStack = new StackPanel { Spacing = 20, Padding = new Thickness(24, 18, 24, 36) };

        // 1. Page Header + Quick Tools (Rankings & Reverse Image Search)
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = activeDomain is null ? L.Tr("发现") : L.DomainDisplayName(activeDomain);
        headerGrid.Children.Add(ParkKit.SerifHeader(titleText, 28));

        var toolsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        toolsRow.Children.Add(ParkKit.TonalButton(L.Tr("排行榜"), "\uE8CB", onClick: onOpenRankings));
        toolsRow.Children.Add(ParkKit.TonalButton(L.Tr("图片反搜"), "\uE722", onClick: onOpenReverseSearch));
        Grid.SetColumn(toolsRow, 1);
        headerGrid.Children.Add(toolsRow);
        contentStack.Children.Add(headerGrid);

        // 2. Dual Dimension & Media Filters (aligned with ANDROID.md: 内容范围 + 媒体类型)
        var filterBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };

        var dimCombo = new ComboBox { Header = L.Tr("内容范围"), MinWidth = 160 };
        var dimItems = new (string Key, string Label)[]
        {
            ("all", L.Tr("全部")),
            ("twoD", L.Tr("二次元")),
            ("threeD", L.Tr("三次元")),
        };
        foreach (var d in dimItems) dimCombo.Items.Add(new ComboBoxItem { Content = d.Label, Tag = d.Key });
        dimCombo.SelectedIndex = Math.Max(0, Array.FindIndex(dimItems, x => x.Key == AppSettings.Instance.HomeDimension));

        var mediaCombo = new ComboBox { Header = L.Tr("媒体类型"), MinWidth = 160 };
        var mediaItems = new (string Key, string Label)[]
        {
            ("all", L.Tr("全部")),
            ("image", L.Tr("图片")),
            ("video", L.Tr("视频")),
            ("other", L.Tr("其他")),
        };
        foreach (var m in mediaItems) mediaCombo.Items.Add(new ComboBoxItem { Content = m.Label, Tag = m.Key });
        mediaCombo.SelectedIndex = Math.Max(0, Array.FindIndex(mediaItems, x => x.Key == AppSettings.Instance.HomeMedia));

        filterBar.Children.Add(dimCombo);
        filterBar.Children.Add(mediaCombo);
        contentStack.Children.Add(filterBar);

        // 3. Horizontal Domain Capsule Strip
        var domainStripScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
        };
        var domainRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(0, 2, 0, 6) };
        domainRow.Children.Add(ParkKit.TonalButton(L.Tr("全部"), selected: activeDomain is null, onClick: () => onSelectDomain(null)));

        var visibleDomains = FilterDomains(AppSettings.Instance.DomainOrder, AppSettings.Instance.HomeDimension, AppSettings.Instance.HomeMedia);
        foreach (var dom in visibleDomains)
        {
            var captured = dom;
            domainRow.Children.Add(ParkKit.TonalButton(
                L.DomainDisplayName(captured),
                selected: activeDomain == captured,
                onClick: () => onSelectDomain(captured)));
        }
        domainStripScroll.Content = domainRow;
        contentStack.Children.Add(domainStripScroll);

        dimCombo.SelectionChanged += (_, _) =>
        {
            if (dimCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string k && k != AppSettings.Instance.HomeDimension)
            {
                AppSettings.Instance.HomeDimension = k;
                onSelectDomain(null);
            }
        };
        mediaCombo.SelectionChanged += (_, _) =>
        {
            if (mediaCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string k && k != AppSettings.Instance.HomeMedia)
            {
                AppSettings.Instance.HomeMedia = k;
                onSelectDomain(null);
            }
        };

        // 4. Continue Reading / Watching Shelf (from real SQLite History)
        var continueHost = new StackPanel { Spacing = 10 };
        contentStack.Children.Add(continueHost);
        _ = PopulateContinueShelfAsync(continueHost, callbacks);

        // 5. Domain-Grouped Source Shelves
        var targetDomains = activeDomain is not null ? [activeDomain] : visibleDomains;
        var allSources = AppHost.Instance.Sources.AllSources
            .Where(s => s.Enabled && !s.Manifest.Capabilities.MetadataOnly && !s.Manifest.Capabilities.RankingOnly && !s.Manifest.Capabilities.ReverseSearch)
            .ToList();

        var anyRendered = false;
        foreach (var dom in targetDomains)
        {
            var domSources = allSources.Where(s => s.Manifest.Category == dom).ToList();
            if (domSources.Count == 0) continue;
            anyRendered = true;

            var sectionBox = new StackPanel { Spacing = 12 };
            var secHeader = new Grid();
            secHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            secHeader.Children.Add(new TextBlock
            {
                Text = L.DomainDisplayName(dom),
                FontFamily = ParkTheme.SerifFont,
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                Foreground = ParkTheme.Brush(c.OnSurface),
            });

            if (activeDomain is null)
            {
                var capturedDom = dom;
                var enterBtn = ParkKit.TonalButton($"{L.DomainDisplayName(dom)} ({domSources.Count})", "\uE76C", onClick: () => onSelectDomain(capturedDom));
                Grid.SetColumn(enterBtn, 1);
                secHeader.Children.Add(enterBtn);
            }
            sectionBox.Children.Add(secHeader);

            var sitesWrap = new GridView
            {
                SelectionMode = ListViewSelectionMode.None,
                IsItemClickEnabled = false,
            };

            var displaySources = activeDomain is null ? domSources.Take(4) : domSources;
            foreach (var src in displaySources)
            {
                var capturedSrc = src;
                sitesWrap.Items.Add(BuildSourceEntryTile(capturedSrc, () => onOpenSource(capturedSrc)));
            }

            sectionBox.Children.Add(sitesWrap);
            contentStack.Children.Add(sectionBox);
        }

        if (!anyRendered)
        {
            contentStack.Children.Add(ParkKit.EmptyState(
                "\uE721",
                L.Tr("没有结果"),
                L.Tr("可切换分类，或通过站点入口浏览和搜索")));
        }

        rootScroll.Content = contentStack;
        _ = new BrowseMemory(rootScroll, rootScroll, domainStripScroll);
        return rootScroll;
    }

    public static FrameworkElement CreateSourceBrowseView(
        string sourceKey,
        string? initialKeyword,
        WorkNavigationCallbacks callbacks,
        JsonObject? initialFilters = null)
    {
        var c = ParkTheme.Current;
        var rec = AppHost.Instance.Sources.GetSource(sourceKey);
        if (rec is null)
            return ParkKit.EmptyState("\uE783", L.Tr("内容不存在"), sourceKey);

        if (!rec.Manifest.Capabilities.Feed && rec.Manifest.Capabilities.Subscription)
            return SubscriptionDirectory(rec, initialKeyword);
        if (!rec.Manifest.Capabilities.Feed && rec.Manifest.Capabilities.ReverseSearch)
            return CreateReverseSearchView(callbacks, sourceKey);

        var pageGrid = new Grid { Padding = new Thickness(24, 18, 24, 18), RowSpacing = 14 };
        pageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pageGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Top source header + in-source search + layout toggle
        var topGrid = new Grid { ColumnSpacing = 12 };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var brandStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        var avatarColor = ParkTheme.ParseHexColor(rec.Manifest.Color, c.Primary);
        brandStack.Children.Add(new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            Background = ParkTheme.Brush(avatarColor),
            Child = new TextBlock
            {
                Text = rec.Manifest.Name[..1].ToUpperInvariant(),
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var nameCol = new StackPanel();
        nameCol.Children.Add(ParkKit.SerifHeader(rec.Manifest.Name, 22));
        if (!string.IsNullOrEmpty(rec.Manifest.Description))
        {
            nameCol.Children.Add(new TextBlock
            {
                Text = L.TranslatePlugin(rec.Manifest.I18n, rec.Manifest.Description),
                FontSize = 12,
                Foreground = ParkTheme.Brush(c.OnSurfaceVariant),
            });
        }
        brandStack.Children.Add(nameCol);
        topGrid.Children.Add(brandStack);

        var isListLayout = rec.Manifest.BrowseLayout == "list" || rec.Manifest.Type is "novel" or "article";
        var currentKeyword = initialKeyword ?? string.Empty;
        var currentFeed = rec.Manifest.DefaultFeed ?? rec.Manifest.Feeds.FirstOrDefault()?.Key;
        var currentPage = 1;
        string? currentCursor = null;

        string FilterScope() => new JsonArray(sourceKey, string.IsNullOrEmpty(currentKeyword) ? currentFeed : null).ToJsonString();
        var settings = AppSettings.Instance;
        var preset = initialFilters is null ? settings.RememberedFilters(FilterScope()) ?? new JsonObject()
            : new JsonObject { ["filters"] = initialFilters.DeepClone() };
        int requestGeneration = 0;
        bool pageLoading = false;

        var searchBox = new AutoSuggestBox
        {
            Text = currentKeyword,
            PlaceholderText = L.Tr("搜索"),
            QueryIcon = new SymbolIcon(Symbol.Find),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = rec.Manifest.Capabilities.Search ? Visibility.Visible : Visibility.Collapsed,
        };
        Grid.SetColumn(searchBox, 1);
        topGrid.Children.Add(searchBox);

        var layoutToggleBtn = ParkKit.TonalButton(
            isListLayout ? L.Tr("切换为卡片") : L.Tr("切换为单行列表"),
            isListLayout ? "\uF0E2" : "\uE8FD");
        Grid.SetColumn(layoutToggleBtn, 2);
        topGrid.Children.Add(layoutToggleBtn);
        pageGrid.Children.Add(topGrid);

        // Feed tabs strip
        var feedStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var tabScroll = new ScrollViewer { Content = feedStrip, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var queryTools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var queryScroll = new ScrollViewer { Content = queryTools, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var strips = new StackPanel { Spacing = 8 };
        strips.Children.Add(queryScroll);
        strips.Children.Add(tabScroll);
        Grid.SetRow(strips, 1);
        pageGrid.Children.Add(strips);

        // Content stage
        var resultsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(resultsScroll, 2);
        pageGrid.Children.Add(resultsScroll);
        _ = new BrowseMemory(pageGrid, resultsScroll, tabScroll);

        var cachedItems = new List<WorkItem>();
        var copyTargets = new List<WorkItem>();
        var batchButton = ParkKit.TonalButton(L.Tr("批量复制"), "\uE8C8");
        batchButton.IsEnabled = false;
        batchButton.Click += async (_, _) => await ImageBatchDialog.CoversAsync(pageGrid, copyTargets);
        var sizeButton = ParkKit.TonalButton(L.Tr("缩略图大小") + " ▾", "\uE8FD");
        sizeButton.IsEnabled = !isListLayout;
        var hasNextPage = false;
        var sessions = new BrowseSessions<WorkItem>();
        bool loaded = false;
        void RestoreOffset(double offset)
        {
            var generation = requestGeneration;
            resultsScroll.DispatcherQueue.TryEnqueue(() =>
            {
                if (generation != requestGeneration || !resultsScroll.IsLoaded) return;
                resultsScroll.UpdateLayout();
                resultsScroll.ChangeView(null, offset, null, true);
            });
        }

        void SaveList()
        {
            sessions.Store(currentFeed, new(currentKeyword, (JsonObject)preset.DeepClone(),
                cachedItems.ToArray(), loaded ? currentPage : 0, currentCursor, hasNextPage, resultsScroll.VerticalOffset));
        }

        void SwitchList(string? feed, string keyword, JsonObject? edited = null)
        {
            var same = keyword == currentKeyword && currentFeed == feed;
            if (same && (edited == null || BrowseSessions<WorkItem>.Same(preset, edited))) return;
            if (!same) SaveList();
            ++requestGeneration;
            pageLoading = false;
            var previous = sessions.Find(feed, keyword);
            currentFeed = feed;
            currentKeyword = keyword;
            if (keyword.Length > 0 && !same) searchBox.Text = keyword;
            preset = edited ?? previous?.Preset ?? settings.RememberedFilters(FilterScope()) ?? new JsonObject();
            RebuildFeedTabs();
            if (previous is { Page: > 0 } && BrowseSessions<WorkItem>.Same(previous.Preset, preset))
            {
                cachedItems.Clear();
                cachedItems.AddRange(previous.Items);
                currentPage = previous.Page;
                currentCursor = previous.Cursor;
                hasNextPage = previous.HasNext;
                loaded = true;
                RenderItems();
                RestoreOffset(previous.Offset);
                return;
            }
            _ = LoadPageAsync(false);
        }

        void RenderItems(UIElement? failure = null)
        {
            var from = preset["start"]?.ToString();
            var to = preset["end"]?.ToString();
            bool MatchesDate(WorkItem work)
            {
                if (from is null && to is null) return true;
                if (!DateTimeOffset.TryParse(work.Uploaded, out var date)) return false;
                var day = date.LocalDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                return (from is null || string.CompareOrdinal(day, from) >= 0) &&
                       (to is null || string.CompareOrdinal(day, to) <= 0);
            }
            var visible = cachedItems.Where(w => MatchesDate(w) && !AppHost.Instance.CurrentBlockEngine.IsBlocked(w)).ToList();
            copyTargets = visible.Where(w => !string.IsNullOrEmpty(w.Cover)).ToList();
            batchButton.IsEnabled = copyTargets.Count != 0;
            if (visible.Count == 0 && !hasNextPage && failure == null)
            {
                resultsScroll.Content = ParkKit.EmptyState("\uE721", L.Tr("没有结果"), rec.Manifest.Name,
                    ParkKit.TonalButton(L.Tr("重试"), onClick: () => _ = LoadPageAsync(false)));
                return;
            }

            var container = new StackPanel { Spacing = 14, Padding = new Thickness(0, 4, 0, 28) };
            if (isListLayout)
            {
                foreach (var w in visible)
                    container.Children.Add(WorkCardBuilder.CreateListRow(w, callbacks));
            }
            else
            {
                var gv = new GridView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = false };
                foreach (var w in visible)
                    gv.Items.Add(WorkCardBuilder.CreateCard(w, callbacks));
                container.Children.Add(gv);
            }

            if (failure != null) container.Children.Add(failure);
            else if (hasNextPage)
            {
                if (visible.Count == 0)
                    container.Children.Add(new TextBlock { Text = L.Tr("本页没有匹配的内容，可继续加载"),
                        HorizontalAlignment = HorizontalAlignment.Center, Foreground = ParkTheme.Brush(c.OnSurfaceVariant) });
                var moreBtn = ParkKit.TonalButton(L.Tr("加载更多"), "\uE74B");
                moreBtn.Click += (_, _) =>
                {
                    if (pageLoading) return;
                    moreBtn.IsEnabled = false;
                    moreBtn.Content = L.Tr("加载中…");
                    _ = LoadPageAsync(append: true);
                };
                moreBtn.HorizontalAlignment = HorizontalAlignment.Center;
                container.Children.Add(moreBtn);
            }
            else
            {
                var hidden = cachedItems.Count - visible.Count;
                var suffix = hidden == 0 ? "" : L.Tr("（已隐藏 {value0} 部）",
                    new Dictionary<string, object?> { ["value0"] = hidden });
                container.Children.Add(new TextBlock
                {
                    Text = L.Tr("· 已经到底了 · 共 {value0} 部{value1} ·",
                        new Dictionary<string, object?> { ["value0"] = visible.Count, ["value1"] = suffix }),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = ParkTheme.Brush(c.OnSurfaceVariant),
                });
                // Fixed showcases may have sibling feeds with real pagination.
                // Switch explicitly instead of appending a different ranking.
                if (currentKeyword.Length == 0 && currentPage == 1)
                {
                    var other = new[] { "latest", "rank", "ranking" }
                        .Select(key => rec.Manifest.Feeds.FirstOrDefault(f => f.Key == key && f.Key != currentFeed))
                        .FirstOrDefault(f => f != null);
                    if (other != null)
                    {
                        var label = L.TranslatePlugin(rec.Manifest.I18n, other.Label);
                        var jump = ParkKit.TonalButton(L.Tr("切换到 {feed}", new Dictionary<string, object?> { ["feed"] = label }),
                            "\uE72A", onClick: () => SwitchList(other.Key, ""));
                        jump.HorizontalAlignment = HorizontalAlignment.Center;
                        container.Children.Add(jump);
                    }
                }
            }

            resultsScroll.Content = container;
        }

        async Task LoadPageAsync(bool append)
        {
            if (append && pageLoading) return;
            pageLoading = true;
            var generation = ++requestGeneration;
            if (!append)
            {
                loaded = false;
                hasNextPage = false;
                currentPage = 1;
                currentCursor = null;
                cachedItems.Clear();
                copyTargets.Clear();
                batchButton.IsEnabled = false;
                resultsScroll.Content = new ProgressRing { IsActive = true, Width = 36, Height = 36, Margin = new Thickness(0, 48, 0, 0) };
            }
            var requestedPage = append ? currentPage + 1 : 1;
            void ShowFailure(UIElement failure)
            {
                if (append && cachedItems.Count > 0)
                {
                    var offset = resultsScroll.VerticalOffset;
                    RenderItems(failure);
                    RestoreOffset(offset);
                }
                else resultsScroll.Content = failure;
            }

            try
            {
                var page = !string.IsNullOrWhiteSpace(currentKeyword)
                    ? await AppHost.Instance.Sources.SearchSourceAsync(sourceKey, currentKeyword, requestedPage, currentCursor, preset["filters"] as JsonObject, common: preset["common"] as JsonObject)
                    : await AppHost.Instance.Sources.FetchFeedAsync(sourceKey, currentFeed, requestedPage, currentCursor, preset["filters"] as JsonObject, common: preset["common"] as JsonObject);
                if (generation != requestGeneration) return;

                currentPage = requestedPage;
                currentCursor = page.Cursor;
                hasNextPage = page.HasNext;
                var offset = append ? resultsScroll.VerticalOffset : 0;
                loaded = true;
                var seen = cachedItems.Select(w => w.Uid).ToHashSet();
                foreach (var work in page.Items.Concat(page.Sections.SelectMany(sec => sec.Items)))
                    if (seen.Add(work.Uid)) cachedItems.Add(work);
                RenderItems();
                RestoreOffset(offset);
            }
            catch (SourceError se)
            {
                var translated = L.TranslatePlugin(rec.Manifest.I18n, se.RawMessage, se.Params);
                if (generation != requestGeneration) return;
                var retryBtn = ParkKit.PrimaryButton(L.Tr("重试"), "\uE72C", () => _ = LoadPageAsync(append));
                var browser = AppHost.Instance.Browser;
                var reason = se.Status is int status ? (se.Code == "HTTP" ? $"HTTP {status}" : $"{se.Code} · HTTP {status}") : se.Code;
                var confirmation = ConfirmationTarget(rec, se);
                if (se.Code == "LOGIN_REQUIRED" && SiteAccountDialog.Supported(rec))
                {
                    var signIn = SiteAccountDialog.Entry(pageGrid, rec, () => LoadPageAsync(append), true);
                    var state = ParkKit.EmptyState("\uE77B", translated, reason, signIn);
                    retryBtn.HorizontalAlignment = HorizontalAlignment.Center;
                    ((StackPanel)state.Child).Children.Add(retryBtn);
                    ShowFailure(state);
                }
                else if (se.Status == 429)
                {
                    ShowFailure(ParkKit.EmptyState("\uE823", L.Tr("请求过于频繁，请稍后重试"), "HTTP 429", retryBtn));
                    if (se.Params.TryGetValue("retryAt", out var value) && long.TryParse(value, out var epoch) &&
                        epoch > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && epoch <= 253402300799)
                    {
                        retryBtn.IsEnabled = false;
                        var until = DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime();
                        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                        void Tick()
                        {
                            var left = (long)Math.Ceiling((until - DateTimeOffset.Now).TotalSeconds);
                            if (left <= 0 || generation != requestGeneration)
                            {
                                timer.Stop();
                                retryBtn.IsEnabled = true;
                                retryBtn.Content = L.Tr("重试");
                            }
                            else retryBtn.Content = $"{L.Tr("重试")} ({left}s)";
                        }
                        timer.Tick += (_, _) => Tick();
                        retryBtn.Unloaded += (_, _) => timer.Stop();
                        retryBtn.Loaded += (_, _) => { timer.Start(); Tick(); };
                        Tick();
                    }
                }
                else if (confirmation != null || (browser.HasChallenge(sourceKey) && (se.Code is "CONFIRM_REQUIRED" or "CLOUDFLARE" || se.Status == 403)))
                {
                    var verify = ParkKit.PrimaryButton(L.Tr("去验证"), "\uE774", async () =>
                    {
                        try
                        {
                            if (await browser.VerifyAsync(sourceKey, confirmation) && generation == requestGeneration && resultsScroll.IsLoaded)
                                await LoadPageAsync(append);
                        }
                        catch
                        {
                            if (generation == requestGeneration)
                                ShowFailure(ParkKit.EmptyState("\uE783", L.Tr("浏览器请求失败"), reason, retryBtn));
                        }
                    });
                    var state = ParkKit.EmptyState("\uE783", confirmation == null ? L.Tr("需要通过人机验证") : translated,
                        (confirmation == null ? L.Tr("站点开启了人机验证，需要在内置浏览器中通过一次") : L.Tr("完成确认后关闭窗口重试")) + "\n" + reason, verify);
                    retryBtn.HorizontalAlignment = HorizontalAlignment.Center;
                    ((StackPanel)state.Child).Children.Add(retryBtn);
                    ShowFailure(state);
                }
                else if (se.Code is "NETWORK" or "TIMEOUT" || se.Status == 407)
                {
                    var state = ParkKit.EmptyState("\uE783", translated, reason, retryBtn);
                    var network = ParkKit.TonalButton(L.Tr("网络设置"), "\uE774");
                    network.HorizontalAlignment = HorizontalAlignment.Center;
                    network.Click += async (_, _) =>
                    {
                        if (pageGrid.XamlRoot is not { } root) return;
                        network.IsEnabled = false;
                        try
                        {
                            if (await ConnectionPanel.EditAsync(root) && generation == requestGeneration && pageGrid.IsLoaded)
                                await LoadPageAsync(append);
                        }
                        finally { network.IsEnabled = true; }
                    };
                    ((StackPanel)state.Child).Children.Add(network);
                    ShowFailure(state);
                }
                else ShowFailure(ParkKit.EmptyState("\uE783", translated, reason, retryBtn));
            }
            catch (Exception ex)
            {
                if (generation != requestGeneration) return;
                var retryBtn = ParkKit.PrimaryButton(L.Tr("重试"), "\uE72C", () => _ = LoadPageAsync(append));
                ShowFailure(ParkKit.EmptyState("\uE783", ex.Message, rec.Manifest.Name, retryBtn));
            }
            finally
            {
                if (generation == requestGeneration) pageLoading = false;
            }
        }

        async Task EditFiltersAsync(string? target = null)
        {
            if (pageGrid.XamlRoot is not { } root) return;
            var original = FilterScope();
            var scope = target == null ? original : new JsonArray(sourceKey, target).ToJsonString();
            var state = scope == original ? preset : sessions.Find(target, "")?.Preset
                ?? settings.RememberedFilters(scope) ?? new JsonObject();
            var editor = new SourceFilterDialog(rec, target ?? currentFeed, target == null ? currentKeyword : "", state);
            var edited = await editor.ShowAsync(root, scope);
            if (edited == null || original != FilterScope() || !pageGrid.IsLoaded) return;
            SwitchList(target ?? currentFeed, target == null ? currentKeyword : "", edited);
        }

        void RebuildFeedTabs()
        {
            feedStrip.Children.Clear();
            queryTools.Children.Clear();
            queryScroll.Visibility = currentKeyword.Length > 0 || sessions.Search != null
                ? Visibility.Visible : Visibility.Collapsed;
            int count = (preset["filters"] as JsonObject)?.Count ?? 0;
            count += (preset["common"] as JsonObject)?.Count ?? 0;
            if (preset["start"] != null || preset["end"] != null) count++;
            var caption = L.Tr("筛选") + (count == 0 ? "" : $" ({count})");
            feedStrip.Children.Add(ParkKit.TonalButton(caption, "\uE71C", selected: count > 0, onClick: () => _ = EditFiltersAsync()));
            if (currentKeyword.Length > 0)
            {
                if (currentFeed != null)
                    queryTools.Children.Add(ParkKit.TonalButton(L.Tr("返回"), "\uE72B", onClick: () => SwitchList(currentFeed, "")));
                var query = currentKeyword;
                var label = query.Length > 20 ? query[..20] + "…" : query;
                queryTools.Children.Add(ParkKit.TonalButton(L.Tr("搜索") + " · " + label, selected: true,
                    onClick: () => searchBox.Focus(FocusState.Programmatic)));
                var sort = rec.Manifest.SearchFilters.FirstOrDefault(o => o.Key == "sort" &&
                    o.Type == "select" && !o.Dynamic && o.Values.Count > 1 && !(o.DependsOn?.Count > 0));
                if (sort != null)
                {
                    var value = preset["filters"]?["sort"]?.ToString() ?? sort.DefaultValue;
                    var selected = sort.Values.FirstOrDefault(v => v.Value == value);
                    var button = ParkKit.TonalButton(L.Tr("排序") + " · " +
                        L.TranslatePlugin(rec.Manifest.I18n, selected?.Label ?? "默认") + " ▾");
                    var menu = new MenuFlyout();
                    foreach (var choice in sort.Values)
                    {
                        var item = new MenuFlyoutItem { Text = L.TranslatePlugin(rec.Manifest.I18n, choice.Label) };
                        if (choice.Value == value) item.Icon = new FontIcon { Glyph = "\uE73E" };
                        item.Click += (_, _) =>
                        {
                            if (choice.Value == value || query != currentKeyword) return;
                            var next = (JsonObject)preset.DeepClone();
                            if (next["filters"] is not JsonObject) next["filters"] = new JsonObject();
                            var filters = next["filters"]!.AsObject();
                            if (choice.Value == sort.DefaultValue) filters.Remove("sort");
                            else filters["sort"] = choice.Value;
                            SwitchList(currentFeed, query, next);
                        };
                        menu.Items.Add(item);
                    }
                    button.Flyout = menu;
                    queryTools.Children.Add(button);
                }
            }
            else if (sessions.Search is { } search)
            {
                var label = search.Keyword.Length > 20 ? search.Keyword[..20] + "…" : search.Keyword;
                queryTools.Children.Add(ParkKit.TonalButton(L.Tr("返回搜索") + " · " + label, "\uE72B",
                    onClick: () => SwitchList(currentFeed, search.Keyword)));
            }
            feedStrip.Children.Add(ParkKit.TonalButton(L.Tr("刷新"), "\uE72C", onClick: () =>
            {
                if (!pageLoading) _ = LoadPageAsync(false);
            }));
            feedStrip.Children.Add(sizeButton);
            feedStrip.Children.Add(batchButton);
            if (SiteAccountDialog.Supported(rec))
                feedStrip.Children.Add(SiteAccountDialog.Entry(pageGrid, rec, () => LoadPageAsync(false)));
            if (rec.Manifest.RawManifest["account"] is JsonObject && SiteAccountDialog.Website(rec) is { } open)
                feedStrip.Children.Add(open);
            foreach (var f in rec.Manifest.Feeds)
            {
                var fKey = f.Key;
                var picker = f.Options.Count > 0 && (f.Label == "分类" ||
                    fKey is "category" or "categories" or "tags" or "playlists" ||
                    f.Options[0].Key == "period" || fKey == "ranking");
                var active = string.IsNullOrEmpty(currentKeyword) && currentFeed == fKey;
                var label = L.TranslatePlugin(rec.Manifest.I18n, f.Label);
                if (picker || (active && f.Options.Count > 0)) label += " ▾";
                feedStrip.Children.Add(ParkKit.TonalButton(
                    label,
                    selected: string.IsNullOrEmpty(currentKeyword) && currentFeed == fKey,
                    onClick: () =>
                    {
                        if (picker || (active && f.Options.Count > 0))
                        {
                            _ = EditFiltersAsync(fKey);
                            return;
                        }
                        SwitchList(fKey, "");
                    }));
            }
        }

        var sizes = new MenuFlyout();
        foreach (var width in new[] { 140, 186, 260, 340 })
        {
            var item = new MenuFlyoutItem { Text = $"{width} px" };
            void MarkSelected() => item.Icon = settings.ThumbnailWidth == width ? new FontIcon { Glyph = "\uE73E" } : null;
            sizes.Opening += (_, _) => MarkSelected();
            item.Click += (_, _) =>
            {
                if (width == settings.ThumbnailWidth) return;
                var fraction = resultsScroll.VerticalOffset / Math.Max(1, resultsScroll.ScrollableHeight);
                settings.ThumbnailWidth = width;
                if (cachedItems.Count == 0) return;
                RenderItems();
                resultsScroll.UpdateLayout();
                RestoreOffset(fraction * resultsScroll.ScrollableHeight);
            };
            sizes.Items.Add(item);
        }
        sizeButton.Flyout = sizes;
        layoutToggleBtn.Click += (_, _) =>
        {
            var fraction = resultsScroll.VerticalOffset / Math.Max(1, resultsScroll.ScrollableHeight);
            isListLayout = !isListLayout;
            sizeButton.IsEnabled = !isListLayout;
            if (layoutToggleBtn.Content is StackPanel panel)
            {
                if (panel.Children[0] is FontIcon icon) icon.Glyph = isListLayout ? "\uF0E2" : "\uE8FD";
                if (panel.Children[1] is TextBlock text) text.Text = isListLayout ? L.Tr("切换为卡片") : L.Tr("切换为单行列表");
            }
            if (cachedItems.Count > 0)
            {
                RenderItems();
                resultsScroll.UpdateLayout();
                RestoreOffset(fraction * resultsScroll.ScrollableHeight);
            }
        };

        searchBox.QuerySubmitted += (sender, e) =>
        {
            var next = e.QueryText?.Trim() ?? "";
            if (next == currentKeyword) return;
            JsonObject? nextPreset = null;
            if (next.Length > 0 && (currentKeyword.Length > 0 || sessions.Search != null))
            {
                nextPreset = (JsonObject)(currentKeyword.Length > 0 ? preset : sessions.Search!.Preset).DeepClone();
                if (next != sessions.Search?.Keyword || currentKeyword.Length > 0)
                    SourceFilterDialog.ClearKeywordOptions(rec, nextPreset);
            }
            SwitchList(currentFeed, next, nextPreset);
        };

        RebuildFeedTabs();
        _ = LoadPageAsync(append: false);
        return pageGrid;
    }

    private static FrameworkElement SubscriptionDirectory(InstalledSourceRecord rec, string? initial)
    {
        var panel = new StackPanel { Spacing = 14, Padding = new Thickness(24), MaxWidth = 920 };
        panel.Children.Add(ParkKit.SerifHeader(rec.Manifest.Name, 22));
        if (SiteAccountDialog.Supported(rec))
            panel.Children.Add(SiteAccountDialog.Entry(panel, rec));
        if (SiteAccountDialog.Website(rec) is { } open) panel.Children.Add(open);
        var hint = rec.Manifest.RawManifest["subscription"]?["hint"]?.ToString() ?? rec.Manifest.Description;
        panel.Children.Add(new TextBlock { Text = L.TranslatePlugin(rec.Manifest.I18n, hint), TextWrapping = TextWrapping.Wrap });
        var box = new AutoSuggestBox { Text = initial ?? "", PlaceholderText = L.Tr("用户名、频道名或主页链接"),
            QueryIcon = new SymbolIcon(Symbol.Find) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var posts = new StackPanel { Spacing = 12 };
        var more = ParkKit.TonalButton(L.Tr("加载更多"));
        more.Visibility = Visibility.Collapsed;
        var submit = ParkKit.PrimaryButton(L.Tr("搜索"), "\uE721");
        foreach (UIElement element in new UIElement[] { box, submit, status, posts, more }) panel.Children.Add(element);
        string? cursor = null;
        string target = "";
        async Task Load(bool next)
        {
            if (!submit.IsEnabled) return;
            if (!next)
            {
                target = box.Text.Trim();
                cursor = null;
                posts.Children.Clear();
                more.Visibility = Visibility.Collapsed;
            }
            if (target.Length == 0) { status.Text = L.Tr("订阅目标无效"); return; }
            status.Text = "…";
            box.IsEnabled = submit.IsEnabled = more.IsEnabled = false;
            try
            {
                var page = await AppHost.Instance.Sources.SubscriptionPostsAsync(rec.Key, target, cursor);
                if (page["items"] is not JsonArray items) throw new SourceError("PARSE","详情数据无效");
                foreach (var item in items.OfType<JsonObject>())
                {
                    var title = item["title"]?.ToString() ?? "";
                    var body = item["text"]?.ToString() ?? "";
                    if (!Uri.TryCreate(item["url"]?.ToString(), UriKind.Absolute, out var url) ||
                        url.Scheme != "https" || url.Port != 443 || url.UserInfo.Length != 0 ||
                        !Park.Engine.Network.PublicAddressValidator.HostInDomains(url.IdnHost, rec.Manifest.Domains)) continue;
                    if (AppHost.Instance.CurrentBlockEngine.IsBlocked(WorkItem.FromJson(rec.Key, item, rec.Manifest.Type))) continue;
                    var row = new StackPanel { Spacing = 4 };
                    row.Children.Add(new TextBlock { Text = title + " · " + item["date"]?.ToString(), TextWrapping = TextWrapping.Wrap });
                    if (body.Length > 0) row.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, MaxLines = 3 });
                    row.Children.Add(ParkKit.TonalButton(L.Tr("打开原站"), onClick: async () =>
                    {
                        try { if (!await Windows.System.Launcher.LaunchUriAsync(url)) status.Text = L.Tr("无法打开原站，请稍后重试"); }
                        catch { status.Text = L.Tr("无法打开原站，请稍后重试"); }
                    }));
                    posts.Children.Add(row);
                }
                status.Text = posts.Children.Count == 0 ? L.Tr("没有结果") : "";
                var after = page["cursor"]?.ToString();
                more.Visibility = page["hasNext"]?.GetValue<bool>() == true && !string.IsNullOrEmpty(after) &&
                    after != cursor ? Visibility.Visible : Visibility.Collapsed;
                cursor = after;
            }
            catch (SourceError ex) { status.Text = L.TranslatePlugin(rec.Manifest.I18n, ex.RawMessage, ex.Params); }
            catch { status.Text = L.Tr("网络连接失败"); }
            finally { box.IsEnabled = submit.IsEnabled = more.IsEnabled = true; }
        }
        box.QuerySubmitted += (_, _) => _ = Load(false);
        submit.Click += (_, _) => _ = Load(false);
        more.Click += (_, _) => _ = Load(true);
        return new ScrollViewer { Content = panel };
    }

    private static Uri? ConfirmationTarget(InstalledSourceRecord rec, SourceError se) =>
        se.Code == "CONFIRM_REQUIRED" && Uri.TryCreate(se.Url, UriKind.Absolute, out var target) &&
        target.Scheme == "https" && target.Port == 443 && target.UserInfo.Length == 0 &&
        Park.Engine.Network.PublicAddressValidator.HostInDomains(target.IdnHost, rec.Manifest.Domains)
            ? target : null;

    public static FrameworkElement CreateAggregateSearchView(string initialKeyword, WorkNavigationCallbacks callbacks)
    {
        var c = ParkTheme.Current;
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stack = new StackPanel { Spacing = 18, Padding = new Thickness(24, 18, 24, 36) };

        stack.Children.Add(ParkKit.SerifHeader($"{L.Tr("搜索")} · {initialKeyword}", 24));

        var resultsHost = new StackPanel { Spacing = 20 };
        stack.Children.Add(resultsHost);
        scroll.Content = stack;

        var memory = new BrowseMemory(scroll, scroll);
        // Exclude metadataOnly and rankingOnly plugins from normal aggregate search per DEVELOPMENT.md
        var searchable = AppHost.Instance.Sources.AllSources
            .Where(s => s.Enabled && s.Manifest.Capabilities.Search && !s.Manifest.Capabilities.MetadataOnly && !s.Manifest.Capabilities.RankingOnly)
            .ToList();

        // WebView2 requires UI-thread initialization. Start only the requested batch.
        var slots = new SemaphoreSlim(3);
        var next = 0;
        var more = ParkKit.TonalButton(L.Tr("加载更多"), "\uE74B");
        stack.Children.Add(more);
        more.Click += (_, _) => AddBatch();
        AddBatch();
        void AddBatch()
        {
            var end = Math.Min(searchable.Count, next + 8);
            while (next < end) AddGroup(searchable[next++]);
            more.Visibility = next < searchable.Count ? Visibility.Visible : Visibility.Collapsed;
        }

        void AddGroup(InstalledSourceRecord captured)
        {
            var groupBox = new StackPanel { Spacing = 8 };
            var statusTitle = new TextBlock
            {
                Text = $"{captured.Manifest.Name} · …",
                FontFamily = ParkTheme.SansFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = ParkTheme.Brush(c.OnSurface),
            };
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            heading.Children.Add(statusTitle);
            statusTitle.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(ParkKit.TonalButton(L.Tr("查看全部"), onClick: () =>
                callbacks.SearchTagInSource?.Invoke(captured.Key, initialKeyword)));
            groupBox.Children.Add(heading);
            var rowScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            groupBox.Children.Add(rowScroll);
            memory.Track(rowScroll);
            bool busy = false;
            async Task SearchOneAsync()
            {
                if (!groupBox.IsLoaded || busy) return;
                busy = true;
                rowScroll.Content = null;
                statusTitle.Text = $"{captured.Manifest.Name} · …";
                await slots.WaitAsync();
                try
                {
                    if (!groupBox.IsLoaded) return;
                    var page = await AppHost.Instance.Sources.SearchSourceAsync(captured.Key, initialKeyword, 1);
                    if (!groupBox.IsLoaded) return;
                    var visible = page.Items.Concat(page.Sections.SelectMany(section => section.Items))
                        .DistinctBy(work => work.Id)
                        .Where(work => !AppHost.Instance.CurrentBlockEngine.IsBlocked(work)).Take(12).ToList();
                    statusTitle.Text = $"{captured.Manifest.Name} ({visible.Count})";
                    statusTitle.Foreground = ParkTheme.Brush(c.OnSurface);
                    var hRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                    foreach (var item in visible)
                        hRow.Children.Add(WorkCardBuilder.CreateCard(item, callbacks, width: 156));
                    rowScroll.Content = hRow;
                }
                catch (Exception ex)
                {
                    if (!groupBox.IsLoaded) return;
                    var message = ex is SourceError error
                        ? L.TranslatePlugin(captured.Manifest.I18n, error.RawMessage, error.Params)
                        : L.Tr("加载失败");
                    statusTitle.Text = $"{captured.Manifest.Name} · {message}";
                    statusTitle.Foreground = ParkTheme.Brush(c.OnSurfaceVariant);
                    var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    if (ex is SourceError se)
                    {
                        var browser = AppHost.Instance.Browser;
                        var target = ConfirmationTarget(captured, se);
                        if (se.Code == "LOGIN_REQUIRED" && SiteAccountDialog.Supported(captured))
                            actions.Children.Add(SiteAccountDialog.Entry(groupBox, captured, SearchOneAsync, true));
                        else if (target != null || (browser.HasChallenge(captured.Key) &&
                            (se.Code is "CONFIRM_REQUIRED" or "CLOUDFLARE" || se.Status == 403)))
                            AddAction(L.Tr("去验证"), () => browser.VerifyAsync(captured.Key, target));
                        else if (se.Code is "NETWORK" or "TIMEOUT" || se.Status == 407)
                            AddAction(L.Tr("网络设置"), () => ConnectionPanel.EditAsync(groupBox.XamlRoot));
                    }
                    AddAction(L.Tr("重试"), () => Task.FromResult(true));
                    rowScroll.Content = actions;

                    void AddAction(string label, Func<Task<bool>> run)
                    {
                        var button = ParkKit.TonalButton(label);
                        actions.Children.Add(button);
                        if (ex is SourceError { Status: 429 } limited &&
                            limited.Params.TryGetValue("retryAt", out var raw) && long.TryParse(raw, out var until))
                        {
                            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                            void Tick()
                            {
                                var left = until - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                                button.IsEnabled = left <= 0;
                                button.Content = left > 0 ? $"{label} ({left}s)" : label;
                                if (left <= 0) timer.Stop();
                            }
                            timer.Tick += (_, _) => Tick();
                            button.Loaded += (_, _) => { timer.Start(); Tick(); };
                            button.Unloaded += (_, _) => timer.Stop();
                        }
                        button.Click += async (_, _) =>
                        {
                            if (!groupBox.IsLoaded || !ReferenceEquals(rowScroll.Content, actions)) return;
                            button.IsEnabled = false;
                            try
                            {
                                if (await run() && ReferenceEquals(rowScroll.Content, actions))
                                    await SearchOneAsync();
                            }
                            catch
                            {
                                if (ReferenceEquals(rowScroll.Content, actions))
                                    statusTitle.Text = $"{captured.Manifest.Name} · {L.Tr("浏览器请求失败")}";
                            }
                            finally { button.IsEnabled = true; }
                        };
                    }
                }
                finally
                {
                    busy = false;
                    slots.Release();
                }
            }
            // Restore unfinished rows when returning from a site. Completed rows
            // keep their original cards, so tab changes do not repeat searches.
            groupBox.Loaded += (_, _) =>
            {
                if (rowScroll.Content == null) _ = SearchOneAsync();
            };
            resultsHost.Children.Add(groupBox);
        }

        return scroll;
    }

    public static FrameworkElement CreateReverseSearchView(WorkNavigationCallbacks callbacks, string? sourceKey = null)
    {
        var stack = new StackPanel { Spacing = 16, Padding = new Thickness(24, 18, 24, 36) };
        stack.Children.Add(ParkKit.SerifHeader(L.Tr("图片反搜"), 26));
        stack.Children.Add(new TextBlock
        {
            Text = L.Tr("在原站选择图片进行反搜。应用不会自动上传图片。"),
            TextWrapping = TextWrapping.Wrap,
        });
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(status);
        foreach (var rec in AppHost.Instance.Sources.AllSources.Where(s =>
            s.Enabled && s.Manifest.Capabilities.ReverseSearch && (sourceKey == null || s.Key == sourceKey)))
        {
            if (!Uri.TryCreate(rec.Manifest.Homepage, UriKind.Absolute, out var url) ||
                url.Scheme != "https" || url.Port != 443 || url.UserInfo.Length != 0 ||
                !Park.Engine.Network.PublicAddressValidator.HostInDomains(url.IdnHost, rec.Manifest.Domains))
                continue;
            var link = ParkKit.TonalButton($"{rec.Manifest.Name} · {url.IdnHost} ↗", onClick: async () =>
            {
                try { status.Text = await Windows.System.Launcher.LaunchUriAsync(url) ? "" : L.Tr("无法打开原站，请稍后重试"); }
                catch { status.Text = L.Tr("无法打开原站，请稍后重试"); }
            });
            link.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(link);
        }
        if (stack.Children.Count == 3) status.Text = L.Tr("没有结果");
        return new ScrollViewer { Content = stack };
    }

    public static FrameworkElement CreateRankingsView(WorkNavigationCallbacks callbacks)
    {
        var stack = new StackPanel { Spacing = 16, Padding = new Thickness(24, 18, 24, 36) };
        stack.Children.Add(ParkKit.SerifHeader(L.Tr("排行榜"), 26));

        var rankingSources = AppHost.Instance.Sources.AllSources
            .Where(s => s.Enabled && s.Manifest.Capabilities.Rankings)
            .ToList();

        if (rankingSources.Count == 0)
        {
            stack.Children.Add(ParkKit.EmptyState("\uE8CB", L.Tr("排行榜"), L.Tr("没有结果")));
            return new ScrollViewer { Content = stack };
        }

        var rows = rankingSources.Select(s =>
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock
            {
                Text = $"{s.Manifest.Name} · {L.DomainDisplayName(s.Manifest.Category)}",
                VerticalAlignment = VerticalAlignment.Center,
            });
            var openBtn = ParkKit.TonalButton(L.Tr("详情"), onClick: () => callbacks.SearchTagInSource?.Invoke(s.Key, string.Empty));
            Grid.SetColumn(openBtn, 1);
            g.Children.Add(openBtn);
            return (UIElement)g;
        });

        stack.Children.Add(ParkKit.RowGroupCard(L.Tr("排行榜"), rows));
        var viewer = new ScrollViewer { Content = stack };
        _ = new BrowseMemory(viewer, viewer);
        return viewer;
    }

    private static Border BuildSourceEntryTile(InstalledSourceRecord src, Action onClick)
    {
        var c = ParkTheme.Current;
        var brand = ParkTheme.ParseHexColor(src.Manifest.Color, c.Primary);

        var row = new Grid { Width = 256, ColumnSpacing = 12, Padding = new Thickness(12, 10, 12, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = ParkTheme.Brush(brand),
            Child = new TextBlock
            {
                Text = src.Manifest.Name[..1].ToUpperInvariant(),
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        info.Children.Add(new TextBlock
        {
            Text = src.Manifest.Name,
            FontFamily = ParkTheme.SansFont,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = ParkTheme.Brush(c.OnSurface),
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var sub = src.LastLatencyMs is { } ms and < 9000 ? $"{ms} ms · v{src.Manifest.Version}" : $"v{src.Manifest.Version}";
        info.Children.Add(new TextBlock
        {
            Text = sub,
            FontFamily = ParkTheme.MonoFont,
            FontSize = 11,
            Foreground = ParkTheme.Brush(c.OnSurfaceVariant),
        });
        Grid.SetColumn(info, 1);
        row.Children.Add(info);

        var arrow = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 12,
            Foreground = ParkTheme.Brush(c.OnSurfaceVariant),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(arrow, 2);
        row.Children.Add(arrow);

        var tile = new Border
        {
            Background = ParkTheme.Brush(c.Card),
            BorderBrush = ParkTheme.Brush(c.OutlineVariant),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Child = row,
        };
        tile.PointerEntered += (_, _) => tile.Background = ParkTheme.Brush(c.ContainerHigh);
        tile.PointerExited += (_, _) => tile.Background = ParkTheme.Brush(c.Card);
        tile.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed)
                onClick();
        };
        return tile;
    }

    private static async Task PopulateContinueShelfAsync(StackPanel host, WorkNavigationCallbacks callbacks)
    {
        var history = await AppHost.Instance.Library.GetHistoryAsync(limit: 12);
        if (history.Count == 0) return;

        host.DispatcherQueue.TryEnqueue(() =>
        {
            host.Children.Clear();
            host.Children.Add(new TextBlock
            {
                Text = L.Tr("历史"),
                FontFamily = ParkTheme.SerifFont,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                Foreground = ParkTheme.Brush(ParkTheme.Current.OnSurface),
            });

            var hScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            foreach (var h in history)
                row.Children.Add(WorkCardBuilder.CreateCard(h.Item, callbacks, width: 152));
            hScroll.Content = row;
            host.Children.Add(hScroll);
        });
    }

    private static List<string> FilterDomains(IReadOnlyList<string> domains, string dimension, string media)
    {
        return domains.Where(d =>
        {
            var dimOk = dimension switch
            {
                "twoD" => PublicContract.TwoDDomains.Contains(d) || d is "onlineGame" or "other",
                "threeD" => PublicContract.ThreeDDomains.Contains(d) || d is "onlineGame" or "other",
                _ => true,
            };
            if (!dimOk) return false;

            return media switch
            {
                "image" => PublicContract.ImageMediaDomains.Contains(d),
                "video" => PublicContract.VideoMediaDomains.Contains(d),
                "other" => !PublicContract.ImageMediaDomains.Contains(d) && !PublicContract.VideoMediaDomains.Contains(d),
                _ => true,
            };
        }).ToList();
    }
}
