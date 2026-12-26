using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Legivum.Modules.IdentityAccess.Domain;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

// What Legivum takes from an OAuth Client ID Metadata Document. Everything in
// it is the client's own claim; only the address it was read from is a fact.
internal sealed record ClientMetadata(
    string ClientId,
    string Host,
    string Name,
    IReadOnlyList<Uri> RedirectUris,
    bool IsNative)
{
    private const int MaximumRedirectUris = 10;
    private const int MaximumRedirectUriLength = 512;

    // The identifier doubles as an address to fetch, so it is narrower than the
    // draft allows: a host name on the default port, a path, and nothing else.
    internal static bool TryParseAddress(string? clientId, out Uri address)
    {
        address = null!;
        if (clientId is null ||
            clientId.Length > AssistantConnection.MaximumClientIdLength ||
            !AssistantSignInPolicy.IsAssistantClient(clientId) ||
            clientId.Any(character => character is <= ' ' or >= '\u007f' or '\\') ||
            !Uri.TryCreate(clientId, UriKind.Absolute, out Uri? parsed) ||
            parsed.HostNameType != UriHostNameType.Dns ||
            !parsed.Host.Contains('.', StringComparison.Ordinal) ||
            !parsed.IsDefaultPort ||
            parsed.UserInfo.Length != 0 ||
            parsed.Query.Length != 0 ||
            parsed.Fragment.Length != 0 ||
            parsed.AbsolutePath == "/" ||
            // Refuses every spelling that means the same place, such as dot
            // segments, capitals in the host or a written-out port.
            !string.Equals(parsed.AbsoluteUri, clientId, StringComparison.Ordinal))
        {
            return false;
        }

        address = parsed;
        return true;
    }

    internal static ClientMetadata? Parse(Uri address, ReadOnlySpan<byte> document)
    {
        ArgumentNullException.ThrowIfNull(address);
        try
        {
            var reader = new Utf8JsonReader(document, new JsonReaderOptions { MaxDepth = 8 });
            using JsonDocument json = JsonDocument.ParseValue(ref reader);
            JsonElement root = json.RootElement;
            if (reader.Read() ||
                root.ValueKind != JsonValueKind.Object ||
                ReadString(root, "client_id") != address.AbsoluteUri ||
                root.TryGetProperty("client_secret", out _) ||
                !AllowsPublicClient(root) ||
                !AllowsCodeGrant(root) ||
                ReadRedirectUris(root, address) is not { } redirectUris)
            {
                return null;
            }

            return new ClientMetadata(
                address.AbsoluteUri,
                address.IdnHost,
                CleanName(ReadString(root, "client_name")) ?? Shorten(address.IdnHost),
                redirectUris,
                redirectUris.Any(uri => uri.IsLoopback));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Legivum accepts public clients with PKCE only, so the client has to be
    // able to work without a key or a secret.
    private static bool AllowsPublicClient(JsonElement root)
    {
        if (root.TryGetProperty("token_endpoint_auth_methods_supported", out JsonElement methods))
        {
            return Contains(methods, "none");
        }

        return !root.TryGetProperty("token_endpoint_auth_method", out JsonElement method) ||
            (method.ValueKind == JsonValueKind.String && method.ValueEquals("none"));
    }

    private static bool AllowsCodeGrant(JsonElement root) =>
        !root.TryGetProperty("grant_types", out JsonElement grants) ||
        Contains(grants, "authorization_code");

    private static List<Uri>? ReadRedirectUris(JsonElement root, Uri address)
    {
        if (!root.TryGetProperty("redirect_uris", out JsonElement values) ||
            values.ValueKind != JsonValueKind.Array ||
            values.GetArrayLength() is 0 or > MaximumRedirectUris)
        {
            return null;
        }

        var redirectUris = new List<Uri>();
        foreach (JsonElement value in values.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String ||
                value.GetString() is not { Length: <= MaximumRedirectUriLength } text ||
                !Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ||
                uri.UserInfo.Length != 0 ||
                uri.Fragment.Length != 0 ||
                text.Contains('*', StringComparison.Ordinal) ||
                !(IsLoopbackReturn(uri) || IsSameOrigin(uri, address)))
            {
                return null;
            }
            redirectUris.Add(uri);
        }
        return redirectUris;
    }

    // A program on the reader's own device (RFC 8252).
    private static bool IsLoopbackReturn(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp &&
        (uri.Host == "localhost" ||
         (IPAddress.TryParse(uri.Host.Trim('[', ']'), out IPAddress? ip) && IPAddress.IsLoopback(ip)));

    // A web client may only return to where its identity lives. Otherwise a
    // document could borrow a known name and send the code somewhere else.
    private static bool IsSameOrigin(Uri uri, Uri address) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Authority, address.Authority, StringComparison.OrdinalIgnoreCase);

    private static bool Contains(JsonElement values, string expected) =>
        values.ValueKind == JsonValueKind.Array &&
        values.EnumerateArray().Any(value =>
            value.ValueKind == JsonValueKind.String && value.ValueEquals(expected));

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    // Drops line breaks and the invisible characters that can reorder or hide
    // text on the consent page.
    private static string? CleanName(string? name)
    {
        if (name is null)
        {
            return null;
        }

        var text = new StringBuilder();
        foreach (Rune rune in name.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune))
            {
                if (text.Length > 0 && text[^1] != ' ')
                {
                    text.Append(' ');
                }
            }
            else if (category is not (
                UnicodeCategory.Control or
                UnicodeCategory.Format or
                UnicodeCategory.PrivateUse or
                UnicodeCategory.OtherNotAssigned) &&
                rune != Rune.ReplacementChar)
            {
                text.Append(rune.ToString());
            }
        }
        string cleaned = text.ToString().Trim();
        return cleaned.Length == 0 ? null : Shorten(cleaned);
    }

    private static string Shorten(string text)
    {
        const int Maximum = AssistantConnection.MaximumClientNameLength;
        if (text.Length <= Maximum)
        {
            return text;
        }
        int length = char.IsHighSurrogate(text[Maximum - 2]) ? Maximum - 2 : Maximum - 1;
        return string.Concat(text.AsSpan(0, length), "…");
    }
}
