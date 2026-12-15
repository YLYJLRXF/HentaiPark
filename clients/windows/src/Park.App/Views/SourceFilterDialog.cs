using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Park.App.Services;
using Park.App.Theme;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Engine.Sources;

namespace Park.App.Views;

internal sealed class SourceFilterDialog
{
    private readonly InstalledSourceRecord _source;
    private readonly string? _feed;
    private readonly string _keyword;
    private readonly JsonObject _preset;
    private readonly Dictionary<string, JsonObject> _defs;
    private readonly Dictionary<string, Border> _slots = new();
    private readonly Dictionary<string, int> _versions = new();
    private readonly HashSet<string> _ready = new();
    private readonly Dictionary<string, (NumberBox Low, NumberBox High)> _ranges = new();
    private readonly JsonObject _filters;
    private readonly JsonObject? _common;
    private readonly StackPanel _panel = new() { Spacing = 12, MinWidth = 306 };
    private bool _closed;

    private static IEnumerable<string> Parents(JsonObject def) =>
        (def["dependsOn"] as JsonArray ?? []).OfType<JsonValue>().Select(n => n.ToString());

    private static HashSet<string> Descendants(Dictionary<string, JsonObject> defs, IEnumerable<string> roots)
    {
        var affected = roots.ToHashSet();
        var queue = new Queue<string>(affected);
        while (queue.TryDequeue(out var parent))
            foreach (var (key, def) in defs)
                if (Parents(def).Contains(parent) && affected.Add(key)) queue.Enqueue(key);
        return affected;
    }

    private static Dictionary<string, JsonObject> Options(JsonNode? options) =>
        (options as JsonArray ?? []).OfType<JsonObject>().Where(d => d["key"] != null)
            .ToDictionary(d => d["key"]!.ToString());

    // Never persist selections tied to one search term under the shared search scope.
    internal static void ClearKeywordOptions(InstalledSourceRecord source, JsonObject preset)
    {
        if (preset["filters"] is not JsonObject filters) return;
        var defs = Options(source.Manifest.RawManifest["searchFilters"]);
        foreach (var key in Descendants(defs, defs.Where(p => p.Value["keywordDependent"]?.GetValue<bool>() == true).Select(p => p.Key)))
            filters.Remove(key);
    }

    internal SourceFilterDialog(InstalledSourceRecord source, string? feed, string keyword, JsonObject preset)
    {
        _source = source;
        _feed = feed;
        _keyword = keyword;
        _preset = preset;
        var manifest = source.Manifest.RawManifest;
        var tab = (manifest["feeds"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(t => t["key"]?.ToString() == feed);
        _defs = Options(keyword.Length > 0 ? manifest["searchFilters"] : tab?["options"]);
        _common = (keyword.Length > 0 ? manifest["searchCommonFilters"] : tab?["commonFilters"]) as JsonObject;
        _filters = preset["filters"]?.DeepClone() as JsonObject ?? new();
        foreach (var key in _filters.Select(p => p.Key).Except(_defs.Keys).ToArray()) _filters.Remove(key);
    }

    private string Translate(string label) => L.TranslatePlugin(_source.Manifest.I18n, label);
    private JsonNode? Value(string key) => _filters[key] ?? _defs[key]["default"];

    private void Set(string key, JsonNode? value)
    {
        if (_closed || JsonNode.DeepEquals(Value(key), value)) return;
        if (value == null || JsonNode.DeepEquals(_defs[key]["default"], value)) _filters.Remove(key);
        else _filters[key] = value.DeepClone();
        var affected = Descendants(_defs, [key]);
        affected.Remove(key);
        foreach (var child in affected) _filters.Remove(child);
        Reload(affected);
    }

    // A saved default is not evidence that a remote parent is still available.
    // Invalidate the whole branch before starting even a synchronous cache hit.
    private void Reload(IEnumerable<string> keys)
    {
        var pending = keys.ToHashSet();
        foreach (var key in pending)
        {
            _versions[key] = _versions.GetValueOrDefault(key) + 1;
            _ready.Remove(key);
            _slots[key].Child = null;
        }
        foreach (var key in pending.Where(k => !Parents(_defs[k]).Any(parent => pending.Contains(parent) && IsRemote(parent))))
            _ = LoadAsync(key);
    }

    private bool IsRemote(string key) => _defs[key]["dynamic"]?.GetValue<bool>() == true;

    private void Ready(string key)
    {
        _ready.Add(key);
        foreach (var (child, def) in _defs)
            if (Parents(def).Contains(key) && Parents(def).Where(IsRemote).All(_ready.Contains) && !_ready.Contains(child))
                _ = LoadAsync(child);
    }

    private async Task LoadAsync(string key)
    {
        var slot = _slots[key];
        var def = _defs[key];
        var version = _versions[key] = _versions.GetValueOrDefault(key) + 1;
        bool Current() => !_closed && _versions[key] == version;
        var label = Translate(def["label"]?.ToString() ?? key);
        var type = def["type"]?.ToString() ?? "select";
        var remote = def["dynamic"]?.GetValue<bool>() == true;
        try
        {
            if (type == "switch")
            {
                var toggle = new CheckBox { Content = label, IsChecked = Value(key)?.GetValue<bool>() == true };
                toggle.Click += (_, _) => Set(key, toggle.IsChecked == true);
                slot.Child = toggle;
                return;
            }
            if (type == "text")
            {
                var text = new TextBox { Header = label, Text = Value(key)?.ToString() ?? "" };
                text.TextChanged += (_, _) => Set(key, text.Text);
                slot.Child = text;
                return;
            }
            if (type == "number")
            {
                var step = def["step"]?.GetValue<double>() ?? 1;
                var number = new NumberBox { Header = label, Minimum = def["min"]?.GetValue<double>() ?? 0,
                    Maximum = def["max"]?.GetValue<double>() ?? double.MaxValue, SmallChange = step,
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
                if (double.TryParse(Value(key)?.ToString(), CultureInfo.InvariantCulture, out var initial)) number.Value = initial;
                number.ValueChanged += (_, args) => Set(key, double.IsFinite(args.NewValue)
                    ? JsonValue.Create(step >= 1 ? Math.Truncate(args.NewValue) : Math.Round(args.NewValue / step) * step) : null);
                slot.Child = number;
                return;
            }
            var choices = def["values"] as JsonArray ?? [];
            if (remote)
            {
                var parents = new JsonObject();
                foreach (var parent in Parents(def))
                {
                    if (Value(parent) is not JsonValue v || v.ToString().Length == 0)
                    {
                        slot.Child = new TextBlock { Text = label + " · " + L.Tr("请先选择上级选项"), Opacity = .72 };
                        return;
                    }
                    parents[parent] = v.DeepClone();
                }
                slot.Child = new ProgressBar { IsIndeterminate = true, Margin = new Thickness(0, 12, 0, 12) };
                choices = await AppHost.Instance.Sources.FilterOptionsAsync(_source.Key, _feed, _keyword, key, parents);
                if (!Current()) return;
            }
            if (choices.Count == 0) throw new SourceError("PARSE", "未找到分类");
            if (remote && type != "multi" && _filters[key] is JsonValue saved &&
                !choices.Any(row => row?["value"]?.ToString() == saved.ToString()))
                foreach (var stale in Descendants(_defs, [key])) _filters.Remove(stale);
            slot.Child = Choices(key, label, choices, type == "multi", remote, Current);
            if (remote) Ready(key);
        }
        catch (Exception e)
        {
            if (!Current()) return;
            var error = e as SourceError;
            var reason = error?.Status is int http ? $"HTTP {http}" : error?.Code switch
            {
                "PARSE" when error.RawMessage == "分类列表解析失败" => L.Tr("分类列表解析失败"),
                "PARSE" or null => L.Tr("加载失败"),
                _ => error.Code
            };
            var row = new StackPanel { Spacing = 6 };
            row.Children.Add(new TextBlock { Text = $"{label} · {reason}", TextWrapping = TextWrapping.Wrap });
            var browser = AppHost.Instance.Browser;
            bool verify = error?.Code is "CONFIRM_REQUIRED" or "CLOUDFLARE" || (error?.Status == 403 && browser.HasChallenge(_source.Key));
            var retry = ParkKit.TonalButton(verify ? L.Tr("去验证") : L.Tr("重试"));
            retry.Click += async (_, _) =>
            {
                retry.IsEnabled = false;
                try
                {
                    Uri.TryCreate(error?.Url, UriKind.Absolute, out var url);
                    if (verify && !await browser.VerifyAsync(_source.Key, url)) return;
                    if (Current()) await LoadAsync(key);
                }
                catch { retry.Content = L.Tr("重试"); }
                finally { retry.IsEnabled = true; }
            };
            row.Children.Add(retry);
            slot.Child = row;
        }
    }

    private FrameworkElement Choices(string key, string label, JsonArray choices, bool multiple, bool remote, Func<bool> current)
    {
        var options = choices.OfType<JsonObject>().Where(x => x["value"] != null).Select(x =>
        {
            var text = x["label"]?.ToString() ?? x["value"]!.ToString();
            return (Name: remote ? text : Translate(text), Value: x["value"]!);
        }).ToArray();
        var box = new StackPanel { Spacing = 5 };
        var heading = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap };
        box.Children.Add(heading);
        var search = new TextBox { PlaceholderText = L.Tr("搜索"), IsSpellCheckEnabled = false };
        if (options.Length > 10) box.Children.Add(search);
        var selected = Value(key);
        if (multiple)
        {
            var values = selected?.DeepClone() as JsonArray ?? new();
            void Count() => heading.Text = $"{label} ({values.Count})";
            Count();
            var list = new StackPanel();
            foreach (var (name, value) in options)
            {
                var item = new CheckBox { Content = name, IsChecked = values.Any(v => JsonNode.DeepEquals(v, value)) };
                item.Click += (_, _) =>
                {
                    if (!current()) return;
                    if (item.IsChecked == true) values.Add(value.DeepClone());
                    else values.Remove(values.FirstOrDefault(v => JsonNode.DeepEquals(v, value)));
                    Set(key, values);
                    Count();
                };
                list.Children.Add(item);
            }
            search.TextChanged += (_, _) =>
            {
                foreach (var item in list.Children.OfType<CheckBox>())
                    item.Visibility = item.Content.ToString()!.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)
                        ? Visibility.Visible : Visibility.Collapsed;
            };
            box.Children.Add(new ScrollViewer { Content = list, MaxHeight = 176 });
        }
        else
        {
            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = label };
            bool updating = false;
            void Populate()
            {
                updating = true;
                combo.Items.Clear();
                foreach (var (name, value) in options)
                {
                    bool active = JsonNode.DeepEquals(value, selected) || value.ToString() == selected?.ToString();
                    if (!active && !name.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                    var item = new ComboBoxItem { Content = name, Tag = value };
                    combo.Items.Add(item);
                    if (active) combo.SelectedItem = item;
                }
                updating = false;
            }
            Populate();
            search.TextChanged += (_, _) => Populate();
            combo.SelectionChanged += (_, _) =>
            {
                if (updating || !current() || combo.SelectedItem is not ComboBoxItem { Tag: JsonNode value }) return;
                selected = value;
                Set(key, value);
            };
            box.Children.Add(combo);
        }
        return box;
    }

    private void AddRanges()
    {
        if (_common == null) return;
        foreach (var (key, rule) in _common)
        {
            if (rule?["range"]?.GetValue<bool>() != true) continue;
            var title = key switch { "score" => L.Tr("评分"), "favorites" => L.Tr("收藏数"), "pages" => L.Tr("页数"), _ => key };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            NumberBox Field(string bound, string caption)
            {
                var input = new NumberBox { Width = 146, Header = title + " · " + caption,
                    Minimum = key == "score" ? int.MinValue : 0, Maximum = int.MaxValue };
                if (double.TryParse(_preset["common"]?[key]?[bound]?.ToString(), CultureInfo.InvariantCulture, out var n)) input.Value = n;
                row.Children.Add(input);
                return input;
            }
            _ranges[key] = (Field("min", L.Tr("最小值")), Field("max", L.Tr("最大值")));
            _panel.Children.Add(row);
        }
    }

    internal async Task<JsonObject?> ShowAsync(XamlRoot root, string scope)
    {
        var settings = AppSettings.Instance;
        foreach (var key in _defs.Keys) _panel.Children.Add(_slots[key] = new Border());
        AddRanges();
        CalendarDatePicker DateField(string key, string label)
        {
            var picker = new CalendarDatePicker { Header = label };
            if (DateTimeOffset.TryParse(_preset[key]?.ToString(), out var date)) picker.Date = date;
            _panel.Children.Add(picker);
            return picker;
        }
        var from = DateField("start", L.Tr("起始日期"));
        var to = DateField("end", L.Tr("结束日期"));
        _panel.Children.Add(ParkKit.TonalButton(L.Tr("清除日期"), onClick: () => { from.Date = null; to.Date = null; }));
        var remember = new CheckBox { Content = L.Tr("记住筛选项"), IsChecked = settings.RememberedFilters(scope) != null };
        _panel.Children.Add(remember);
        var dialog = new ContentDialog { XamlRoot = root, Title = _source.Manifest.Name + " · " + L.Tr("筛选"),
            Content = new ScrollViewer { Content = _panel }, PrimaryButtonText = L.Tr("应用筛选"),
            SecondaryButtonText = L.Tr("重置筛选"), CloseButtonText = L.Tr("取消") };
        void Validate() => dialog.IsPrimaryButtonEnabled = !(from.Date > to.Date) && !_ranges.Values.Any(r => r.Low.Value > r.High.Value);
        from.DateChanged += (_, _) => Validate();
        to.DateChanged += (_, _) => Validate();
        foreach (var (low, high) in _ranges.Values)
        {
            low.ValueChanged += (_, _) => Validate();
            high.ValueChanged += (_, _) => Validate();
        }
        Validate();
        dialog.Opened += (_, _) => { Reload(_defs.Keys); };
        ContentDialogResult choice;
        try { choice = await dialog.ShowAsync(); }
        finally { _closed = true; }
        if (choice == ContentDialogResult.None) return null;
        if (choice == ContentDialogResult.Secondary)
        {
            settings.RememberFilters(scope, null);
            return new JsonObject();
        }
        var common = new JsonObject();
        foreach (var (key, (low, high)) in _ranges)
        {
            var range = new JsonObject();
            if (double.IsFinite(low.Value)) range["min"] = (int)low.Value;
            if (double.IsFinite(high.Value)) range["max"] = (int)high.Value;
            if (range.Count != 0) common[key] = range;
        }
        var result = new JsonObject { ["filters"] = _filters, ["common"] = common };
        if (from.Date is { } start) result["start"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (to.Date is { } end) result["end"] = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var saved = (JsonObject)result.DeepClone();
        if (_keyword.Length > 0) ClearKeywordOptions(_source, saved);
        settings.RememberFilters(scope, remember.IsChecked == true ? saved : null);
        return result;
    }
}
