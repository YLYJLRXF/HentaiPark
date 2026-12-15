using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Park.Core.Configuration;
using Park.Engine.Security;

namespace Park.Engine.Network;

public sealed record StoredCookie(
    string Name,
    string Value,
    string Domain,
    string Path,
    bool Secure,
    bool HttpOnly,
    long? ExpiresAtMs,
    bool HostOnly = true,
    string? SameSite = null);

/// <summary>
/// Strictly partitioned cookie jar per source plugin.
/// Secure cookies are never sent over plain HTTP; clear/export/import stay isolated per partition.
/// </summary>
public sealed class SourceCookieStore
{
    private readonly ConcurrentDictionary<string, List<StoredCookie>> _partitions = new(StringComparer.Ordinal);
    private readonly Lock _sync = new();

    public async Task LoadAllAsync(CancellationToken ct = default)
    {
        _partitions.Clear();
        AppPaths.EnsureDirectories();
        foreach (var file in Directory.EnumerateFiles(AppPaths.CookiesDir, "*.json"))
        {
            var partition = Path.GetFileNameWithoutExtension(file);
            try
            {
                var raw = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
                var list = JsonSerializer.Deserialize<List<StoredCookie>>(LocalAccountData.Open("cookies/" + partition, raw)) ?? [];
                _partitions[partition] = PruneExpired(list);
            }
            catch
            {
                // Ignore damaged cache file
            }
        }
    }

    public Dictionary<string, string> GetCookies(string partition, Uri uri)
    {
        return Applicable(partition, uri).GroupBy(c => c.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);
    }

    private StoredCookie[] Applicable(string partition, Uri uri)
    {
        lock (_sync)
        {
            if (!_partitions.TryGetValue(partition, out var list)) return [];
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return list.Where(c => (c.ExpiresAtMs is null || c.ExpiresAtMs > now) &&
                (!c.Secure || uri.Scheme == "https") &&
                (c.HostOnly ? string.Equals(uri.Host,c.Domain,StringComparison.OrdinalIgnoreCase) : DomainMatches(uri.Host,c.Domain)) &&
                (uri.AbsolutePath == c.Path || uri.AbsolutePath.StartsWith(c.Path.EndsWith('/') ? c.Path : c.Path + "/",StringComparison.Ordinal)))
                .OrderByDescending(c => c.Path.Length).ToArray();
        }
    }

    public string BuildCookieHeader(string partition, Uri uri) =>
        string.Join("; ", Applicable(partition,uri).Select(c => $"{c.Name}={c.Value}"));

    public async Task SetCookiesAsync(string partition, Uri uri, IReadOnlyDictionary<string, string> values, bool? forceSecure = null, CancellationToken ct = default)
    {
        var isHttps = forceSecure ?? string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var host = uri.Host.ToLowerInvariant();
        List<StoredCookie> snapshot;

        lock (_sync)
        {
            var list = _partitions.GetOrAdd(partition, _ => []);
            foreach (var (name, val) in values)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                list.RemoveAll(c => string.Equals(c.Name, name, StringComparison.Ordinal) && DomainMatches(host, c.Domain));
                list.Add(new StoredCookie(name.Trim(), val ?? string.Empty, host, "/", isHttps, false, null));
            }
            snapshot = PruneExpired(list);
            _partitions[partition] = snapshot;
        }

        await PersistPartitionAsync(partition, snapshot, ct).ConfigureAwait(false);
    }

    public async Task CaptureSetCookieHeadersAsync(string partition, Uri uri, IEnumerable<string> setCookieHeaders, CancellationToken ct = default)
    {
        var parsed = new List<StoredCookie>();
        foreach (var header in setCookieHeaders)
        {
            var attrs = header.Split(';').Skip(1).Select(attribute => attribute.Trim().Split('=',2)).ToArray();
            var explicitDomain = attrs.Any(a => a[0].Equals("Domain",StringComparison.OrdinalIgnoreCase));
            var sameSite = attrs.LastOrDefault(a => a[0].Equals("SameSite",StringComparison.OrdinalIgnoreCase))?.ElementAtOrDefault(1);
            var container = new CookieContainer();
            try { container.SetCookies(uri,header); } catch (CookieException) { continue; }
            foreach (Cookie c in container.GetAllCookies())
                parsed.Add(new(c.Name,c.Value,c.Domain.TrimStart('.').ToLowerInvariant(),c.Path,c.Secure,c.HttpOnly,
                    c.Expires == DateTime.MinValue ? null : new DateTimeOffset(c.Expires.ToUniversalTime()).ToUnixTimeMilliseconds(),
                    !explicitDomain,sameSite));
        }
        if (parsed.Count == 0) return;

        List<StoredCookie> snapshot;
        lock (_sync)
        {
            var list = _partitions.GetOrAdd(partition, _ => []);
            foreach (var c in parsed)
            {
                list.RemoveAll(old => old.Name == c.Name && old.Domain == c.Domain && old.Path == c.Path);
                list.Add(c);
            }
            snapshot = PruneExpired(list);
            _partitions[partition] = snapshot;
        }

        await PersistPartitionAsync(partition, snapshot, ct).ConfigureAwait(false);
    }

    public async Task ClearAsync(string partition, Uri? uri = null, CancellationToken ct = default)
    {
        List<StoredCookie>? snapshot = null;
        lock (_sync)
        {
            if (uri is null)
            {
                _partitions.TryRemove(partition, out _);
            }
            else if (_partitions.TryGetValue(partition, out var list))
            {
                var host = uri.Host.ToLowerInvariant();
                list.RemoveAll(c => DomainMatches(host, c.Domain));
                snapshot = [.. list];
            }
        }

        var path = GetPartitionPath(partition);
        if (uri is null)
        {
            if (File.Exists(path)) File.Delete(path);
        }
        else if (snapshot is not null)
        {
            await PersistPartitionAsync(partition, snapshot, ct).ConfigureAwait(false);
        }
    }

    public JsonObject ExportAll()
    {
        var obj = new JsonObject();
        lock (_sync)
        {
            foreach (var (part, list) in _partitions)
            {
                var pruned = PruneExpired(list);
                obj[part] = CookieBackup.Encode(pruned);
            }
        }
        return obj;
    }

    public async Task ImportValidatedAsync(string partition, JsonNode cookieNodes, IReadOnlyList<string> allowedDomains, CancellationToken ct = default)
    {
        var accepted = CookieBackup.Decode(cookieNodes, allowedDomains);
        lock (_sync)
        {
            _partitions[partition] = accepted;
        }
        await PersistPartitionAsync(partition, accepted, ct).ConfigureAwait(false);
    }

    private static List<StoredCookie> PruneExpired(IEnumerable<StoredCookie> items)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return items.Where(c => c.ExpiresAtMs is null || c.ExpiresAtMs.Value > now).ToList();
    }

    private static bool DomainMatches(string requestHost, string cookieDomain)
    {
        var d = cookieDomain.TrimStart('.').ToLowerInvariant();
        return requestHost == d || requestHost.EndsWith("." + d, StringComparison.Ordinal);
    }

    private static string GetPartitionPath(string partition)
    {
        var safe = string.Concat(partition.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));
        if (string.IsNullOrEmpty(safe)) safe = "_default";
        return Path.Combine(AppPaths.CookiesDir, $"{safe}.json");
    }

    private readonly ConcurrentDictionary<string, bool> _accountPartitions = new();
    public void ProtectAccount(string partition) => _accountPartitions[partition] = true;

    private Task PersistPartitionAsync(string partition, List<StoredCookie> cookies, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(cookies);
        if (_accountPartitions.ContainsKey(partition)) json = LocalAccountData.Seal("cookies/" + partition, json);
        return AppPaths.WriteTextAtomicAsync(GetPartitionPath(partition), json, ct);
    }
}
