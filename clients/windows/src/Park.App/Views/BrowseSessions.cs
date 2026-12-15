using System.Text.Json.Nodes;

namespace Park.App.Views;

// One keyword and a bounded number of sibling feeds, scoped to one source view.
// No session data is persisted by this cache.
internal sealed class BrowseSessions<T>
{
    internal sealed record Snapshot(string Keyword, JsonObject Preset, T[] Items,
        int Page, string? Cursor, bool HasNext, double Offset);

    private readonly Dictionary<string, Snapshot> _feeds = new();
    private readonly Queue<string> _order = new();
    public Snapshot? Search { get; private set; }

    public void Store(string? feed, Snapshot state)
    {
        if (state.Keyword.Length > 0) { Search = state; return; }
        if (feed == null) return;
        if (!_feeds.ContainsKey(feed)) _order.Enqueue(feed);
        _feeds[feed] = state;
        if (_order.Count > 6) _feeds.Remove(_order.Dequeue());
    }

    public Snapshot? Find(string? feed, string keyword) => keyword.Length > 0
        ? Search?.Keyword == keyword ? Search : null
        : feed == null ? null : _feeds.GetValueOrDefault(feed);

    public static bool Same(JsonObject a, JsonObject b)
    {
        static JsonNode? Value(JsonObject obj, string key) =>
            obj[key] is JsonObject { Count: 0 } ? null : obj[key];
        return new[] { "filters", "common", "start", "end" }
            .All(key => JsonNode.DeepEquals(Value(a, key), Value(b, key)));
    }
}
