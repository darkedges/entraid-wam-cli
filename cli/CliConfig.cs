using System.Text.Json;

namespace Cli;

internal sealed record CliConfig(string TenantId, string ClientId, string ApiScope, Uri ApiBaseUrl)
{
    private const string FileName = "mycli.json";

    /// <summary>Environment variables take precedence over mycli.json next to the exe.</summary>
    public static CliConfig Load()
    {
        // The file is looked up beside the exe, never in the current directory, so that
        // running mycli inside an untrusted folder cannot redirect the token elsewhere.
        var path = Path.Combine(AppContext.BaseDirectory, FileName);
        var file = ReadFile(path);

        string Get(string key)
        {
            var value = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrWhiteSpace(value)) value = file.GetValueOrDefault(key);
            return string.IsNullOrWhiteSpace(value)
                ? throw new ConfigException($"{key} is not set. Set the environment variable or add it to {path}.")
                : value.Trim();
        }

        string GetGuid(string key) =>
            Guid.TryParse(Get(key), out var id) && id != Guid.Empty
                ? id.ToString()
                : throw new ConfigException($"{key} must be a non-zero GUID.");

        return new CliConfig(GetGuid("TENANT_ID"), GetGuid("CLI_CLIENT_ID"), Get("API_SCOPE"), ParseBaseUrl(Get("API_BASE_URL")));
    }

    private static Dictionary<string, string> ReadFile(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [];
        }
        catch (JsonException ex)
        {
            throw new ConfigException($"{path} is not a valid JSON object of string values: {ex.Message}");
        }
    }

    private static Uri ParseBaseUrl(string value)
    {
        if (!Uri.TryCreate(value.TrimEnd('/') + "/", UriKind.Absolute, out var url))
            throw new ConfigException("API_BASE_URL is not a valid absolute URL.");

        var secure = url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback);
        return secure ? url : throw new ConfigException("API_BASE_URL must use https (http is allowed for localhost only).");
    }
}

internal sealed class ConfigException(string message) : Exception(message);
