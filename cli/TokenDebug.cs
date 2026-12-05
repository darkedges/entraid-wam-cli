using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace Cli;

/// <summary>
/// Decodes an access token for troubleshooting. Nothing is verified here, and the signature
/// is never decoded or printed. Entra says clients should not depend on a token's format,
/// so this is for display only.
/// </summary>
internal static class TokenDebug
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Describe(string accessToken)
    {
        try
        {
            var parts = accessToken.Split('.');
            if (parts.Length != 3) return "Token is not a readable JWT.";

            var output = new StringBuilder();
            using var header = Decode(parts[0]);
            output.AppendLine("Header:").AppendLine(Format(header));

            using var payload = Decode(parts[1]);
            output.AppendLine("Claims:").AppendLine(Format(payload));

            foreach (var (claim, label) in new[] { ("iat", "Issued"), ("nbf", "Not before"), ("exp", "Expires") })
            {
                if (payload.RootElement.TryGetProperty(claim, out var value) && value.TryGetInt64(out var seconds))
                    output.AppendLine($"{label + ":",-12}{DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}");
            }

            return output.ToString().TrimEnd();
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            return "Token is not a readable JWT.";
        }
    }

    private static JsonDocument Decode(string segment) => JsonDocument.Parse(Base64Url.DecodeFromChars(segment));

    private static string Format(JsonDocument document) => JsonSerializer.Serialize(document.RootElement, Indented);
}
