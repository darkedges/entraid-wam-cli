using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Microsoft.Identity.Client.Extensions.Msal;

namespace Cli;

internal sealed class TokenProvider
{
    private readonly IPublicClientApplication _app;
    private readonly string[] _scopes;

    // Holds the ID (not a credential) of the account picked with --select-account.
    private readonly string _selectionFile;

    private TokenProvider(IPublicClientApplication app, string[] scopes, string selectionFile) =>
        (_app, _scopes, _selectionFile) = (app, scopes, selectionFile);

    public static async Task<TokenProvider> CreateAsync(CliConfig config)
    {
        var app = PublicClientApplicationBuilder
            .Create(config.ClientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, config.TenantId)
            .WithDefaultRedirectUri()
            .WithParentActivityOrWindow(WindowHandle.ForConsole)
            .WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows) { Title = "mycli" })
            .Build();

        // DPAPI-encrypted, per-user cache so the chosen account is remembered between runs.
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mycli");
        var storage = new StorageCreationPropertiesBuilder($"{config.ClientId}.cache", directory).Build();
        var cache = await MsalCacheHelper.CreateAsync(storage);
        cache.RegisterCache(app.UserTokenCache);

        return new TokenProvider(app, [config.ApiScope], Path.Combine(directory, $"{config.ClientId}.account"));
    }

    /// <summary>
    /// Silent first; interactive WAM only if UI is required. An account chosen with
    /// --select-account is used exclusively, so the CLI does not silently switch to another.
    /// </summary>
    public async Task<AuthenticationResult> AcquireAsync(bool selectAccount, CancellationToken cancellationToken)
    {
        if (selectAccount)
        {
            var picked = await _app.AcquireTokenInteractive(_scopes)
                .WithPrompt(Prompt.SelectAccount)
                .ExecuteAsync(cancellationToken);
            await RememberAsync(picked.Account, cancellationToken);
            return picked;
        }

        var selectedId = File.Exists(_selectionFile)
            ? (await File.ReadAllTextAsync(_selectionFile, cancellationToken)).Trim()
            : null;
        var accounts = (await _app.GetAccountsAsync()).ToList();
        var preferred = selectedId is null
            ? accounts.FirstOrDefault()
            : accounts.FirstOrDefault(a => a.HomeAccountId?.Identifier == selectedId);

        List<IAccount> candidates = [];
        if (preferred is not null) candidates.Add(preferred);
        if (selectedId is null) candidates.Add(PublicClientApplication.OperatingSystemAccount);

        foreach (var account in candidates)
        {
            try
            {
                return await _app.AcquireTokenSilent(_scopes, account).ExecuteAsync(cancellationToken);
            }
            catch (MsalUiRequiredException)
            {
                // Try the next account, then fall back to interactive.
            }
        }

        Console.Error.WriteLine("Silent sign-in was not possible; opening the Windows sign-in dialog...");
        var interactive = _app.AcquireTokenInteractive(_scopes);
        if (preferred is not null) interactive = interactive.WithAccount(preferred);
        var result = await interactive.ExecuteAsync(cancellationToken);

        if (selectedId is not null) await RememberAsync(result.Account, cancellationToken);
        return result;
    }

    private async Task RememberAsync(IAccount account, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_selectionFile)!);
        await File.WriteAllTextAsync(_selectionFile, account.HomeAccountId.Identifier, cancellationToken);
    }
}
