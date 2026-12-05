using System.CommandLine;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Cli;
using Microsoft.Identity.Client;

var whoami = new Command("whoami", "Sign in with Windows and show the identity the API sees.");
var selectAccount = new Option<bool>("--select-account")
{
    Description = "Open the Windows account picker and remember the chosen account.",
};
whoami.Options.Add(selectAccount);
whoami.SetAction((result, cancellationToken) => WhoAmIAsync(result.GetValue(selectAccount), cancellationToken));

var root = new RootCommand("CLI for the Entra ID protected API.") { whoami };
return await root.Parse(args).InvokeAsync();

// Exit codes: 0 success, 1 configuration, 2 authentication, 3 API or network.
static async Task<int> WhoAmIAsync(bool selectAccount, CancellationToken cancellationToken)
{
    try
    {
        var config = CliConfig.Load();
        var tokens = await TokenProvider.CreateAsync(config);
        var token = await tokens.AcquireAsync(selectAccount, cancellationToken);

        // Redirects are disabled so the Authorization header only goes to the configured host.
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { BaseAddress = config.ApiBaseUrl, Timeout = TimeSpan.FromSeconds(30) };
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var response = await http.SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var hint = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "The API rejected the token (check tenant, audience and token version).",
                HttpStatusCode.Forbidden => "The token is missing the 'access_as_user' scope.",
                _ => "The request failed.",
            };
            Console.Error.WriteLine($"API returned {(int)response.StatusCode}. {hint}");
            var challenge = response.Headers.WwwAuthenticate.ToString();
            if (challenge.Length > 0) Console.Error.WriteLine($"WWW-Authenticate: {challenge}");
            return 3;
        }

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Console.WriteLine($"Name:      {Field(body, "name")}");
        Console.WriteLine($"Username:  {Field(body, "preferred_username")}");
        Console.WriteLine($"Object ID: {Field(body, "oid")}");
        Console.WriteLine($"Token via: {token.AuthenticationResultMetadata.TokenSource}");
        return 0;
    }
    catch (ConfigException ex)
    {
        Console.Error.WriteLine($"Configuration error: {ex.Message}");
        return 1;
    }
    catch (MsalException ex)
    {
        Console.Error.WriteLine($"Authentication failed ({ex.ErrorCode}): {ex.Message}");
        return 2;
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
    {
        Console.Error.WriteLine($"Could not get a valid response from the API: {ex.Message}");
        return 3;
    }

    static string Field(JsonDocument body, string name) =>
        body.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : "(not in token)";
}
