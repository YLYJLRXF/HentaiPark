using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Park.Engine.Security;

// Read legacy JSON as-is. Sealed files are scoped to this Windows user, site and purpose.
internal static class LocalAccountData
{
    private const string Marker = "hp.dpapi.v1";
    public static string Seal(string scope, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        try
        {
            var blob = ProtectedData.Protect(bytes, Encoding.UTF8.GetBytes(scope), DataProtectionScope.CurrentUser);
            return new JsonObject { [Marker] = Convert.ToBase64String(blob) }.ToJsonString();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static string Open(string scope, string json)
    {
        if (JsonNode.Parse(json) is not JsonObject obj || obj[Marker] == null) return json;
        var clear = ProtectedData.Unprotect(Convert.FromBase64String(obj[Marker]!.GetValue<string>()),
            Encoding.UTF8.GetBytes(scope), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
}
