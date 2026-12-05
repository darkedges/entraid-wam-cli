# prtcli

A proof of concept for Microsoft Entra ID:

- `api/`: .NET 10 Minimal API that validates Entra ID access tokens.
- `cli/`: Windows CLI (`mycli.exe`) that gets a token through the Web Account Manager (WAM) broker.
- `tests/`: API token-validation tests using a local signing key.

.NET 10 is used because .NET 8 support ended in November 2026.

```
prtcli/
├── PrtCli.slnx
├── api/    Api.csproj  Program.cs  EnvFile.cs  .env.example  Properties/
├── cli/    Cli.csproj  Program.cs  CliConfig.cs  TokenProvider.cs  WindowHandle.cs  mycli.example.json
└── tests/  Api.Tests/
```

## Prerequisites

- Windows 10 or 11
- .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`)
- A Microsoft Entra tenant where you can register apps and grant consent

## 1. Entra ID setup

Use **either** Terraform (below) **or** the manual portal steps (1a and 1b), not both, or you will get duplicate registrations.

### Terraform

You need Terraform 1.9+ and the Azure CLI. Your account must be able to register apps, and to grant admin consent (for example Cloud Application Administrator). Without consent rights, set `grant_admin_consent = false` and ask an admin to grant it.

```powershell
az login --tenant <TENANT_ID> --allow-no-subscriptions
Copy-Item infra\terraform.tfvars.example infra\terraform.tfvars   # set tenant_id
terraform -chdir=infra init
terraform -chdir=infra plan -out tfplan                           # review before applying
terraform -chdir=infra apply tfplan
```

Then write the two config files from the outputs:

```powershell
terraform -chdir=infra output -raw api_env    | Set-Content api\.env
New-Item -ItemType Directory -Force publish | Out-Null
terraform -chdir=infra output -raw mycli_json | Set-Content publish\mycli.json
```

These overwrite any existing `api\.env` and `publish\mycli.json`. State is stored locally in `infra\terraform.tfstate`; use a remote backend if others will manage these apps. `terraform -chdir=infra destroy` removes the registrations.

### Manual alternative

Do this in the [Microsoft Entra admin center](https://entra.microsoft.com) under **Identity > Applications > App registrations**. Menu names can change slightly over time.

### 1a. Register the API

1. **New registration**. Name: `prtcli-api`. Accounts: **this organizational directory only**. No redirect URI. **Register**.
2. From **Overview**, copy the **Application (client) ID** (`API_CLIENT_ID`) and **Directory (tenant) ID** (`TENANT_ID`).
3. **Expose an API** > **Add** next to *Application ID URI* > accept `api://{API_CLIENT_ID}` > **Save**.
4. **Add a scope**:
   - Scope name: `access_as_user`
   - Who can consent: **Admins and users**
   - Admin consent display name: `Access prtcli API`
   - Admin consent description: `Allows the app to call the prtcli API as the signed-in user.`
   - State: **Enabled**
5. **Manifest**: set `api.requestedAccessTokenVersion` to `2` (shown as `accessTokenAcceptedVersion` in the older manifest format) and **Save**.
   This is required. Without it Entra issues v1 tokens, whose issuer is `sts.windows.net`, and the API returns 401.
6. **Token configuration** > **Add optional claim** > token type **Access** > select `preferred_username` > **Add**. Only needed if the username is missing from the output.

### 1b. Register the CLI (public client)

1. **New registration**. Name: `prtcli-cli`. Accounts: **this organizational directory only**. **Register**.
2. Copy its **Application (client) ID** (`CLI_CLIENT_ID`).
3. **Authentication** > **Add a platform** > **Mobile and desktop applications** > under *Custom redirect URIs* enter, with your real ID:
   ```
   ms-appx-web://microsoft.aad.brokerplugin/{CLI_CLIENT_ID}
   ```
   **Configure**.
4. Do **not** create a client secret. A CLI cannot keep one.
5. **API permissions** > **Add a permission** > **APIs my organization uses** (or **My APIs**) > `prtcli-api` > **Delegated permissions** > `access_as_user` > **Add permissions**.
6. **Grant admin consent for {tenant}**. This avoids a consent prompt, which silent sign-in cannot show.

Optional hardening: under **Enterprise applications > prtcli-cli > Properties**, set **Assignment required** and assign only the intended users.

## 2. Check the device and PRT

```powershell
dsregcmd /status
```

| Device type | What to look for | Expected CLI behaviour |
|---|---|---|
| Entra joined or hybrid joined | `AzureAdJoined : YES` and, under *SSO State*, `AzureAdPrt : YES` | Silent sign-in with the Windows account |
| Entra registered (personal or BYOD) | `WorkplaceJoined : YES`; `AzureAdPrt` may show `NO` | May show a WAM account picker the first time, then silent |
| Neither | All `NO` | WAM sign-in dialog |

If a joined device shows `AzureAdPrt : NO`, lock and unlock Windows (or sign out and in) while online, then check again. Run `dsregcmd` as your normal user, not elevated as another account.

## 3. Run the API

```powershell
Copy-Item api\.env.example api\.env    # then edit TENANT_ID and API_CLIENT_ID
dotnet run --project api
```

In another terminal:

```powershell
curl.exe -i http://localhost:5080/health   # 200 {"status":"ok"}
curl.exe -i http://localhost:5080/api/me   # 401
```

The default port is 5080 because Docker or WSL often occupies 5000. `.env` is read only in the `Development` environment, and real environment variables take precedence.

## 4. Build and run the CLI

```powershell
dotnet publish cli -c Release -o publish
Copy-Item cli\mycli.example.json publish\mycli.json   # then edit the values
.\publish\mycli.exe whoami
```

| Setting | Value |
|---|---|
| `TENANT_ID` | Directory (tenant) ID |
| `CLI_CLIENT_ID` | Client ID of `prtcli-cli` |
| `API_SCOPE` | `api://{API_CLIENT_ID}/access_as_user` |
| `API_BASE_URL` | `http://localhost:5080` (HTTPS is required for non-local hosts) |

Environment variables override `mycli.json`. The file is read from the exe's folder only.

To choose a different account:

```powershell
.\publish\mycli.exe whoami --select-account
```

This opens the Windows account picker and remembers the choice for later runs. The account must belong to the tenant (as a member or guest) and, if `assigned_user_object_ids` is set, be listed there. To go back to the default Windows account, delete `%LOCALAPPDATA%\mycli`.

`mycli.exe` is self-contained, so the target machine needs no .NET install. Copy the exe and its `mycli.json`.

Expected output:

```
Name:      Ada Lovelace
Username:  ada@contoso.com
Object ID: 00000000-0000-0000-0000-000000000000
Token via: Broker
```

`Token via` is `Broker` when WAM supplied the token and `Cache` when MSAL reused a cached one. To test sign-in again, delete `%LOCALAPPDATA%\mycli`. This does not remove the account from Windows.

Exit codes: `0` success, `1` configuration, `2` authentication, `3` API or network.

## 5. Tests

```powershell
dotnet test
```

The tests cover valid, missing, expired, wrong-audience, wrong-issuer, wrong-key and missing-scope tokens. They swap in a local signing key, so they do not exercise real Entra metadata, WAM or the PRT.

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| `AADSTS50011` redirect URI mismatch | The broker redirect URI is missing or has the wrong client ID (1b step 3) |
| `AADSTS65001` consent required | Admin consent not granted (1b step 6) |
| `AADSTS500011` resource not found | `API_SCOPE` does not match the Application ID URI, or wrong tenant |
| `AADSTS7000218` client secret required | Redirect URI was added under *Web* instead of *Mobile and desktop applications* |
| `AADSTS53003` blocked by Conditional Access | Tenant policy, for example requiring a compliant device |
| API returns 401 `invalid_token` | v1 token (1a step 5), or `TENANT_ID` / `API_CLIENT_ID` mismatch. The API log gives the reason |
| API returns 403 | Token has no `access_as_user` scope |

## Security notes and production gaps

Built in:

- Signature (RS256 only), issuer, audience, lifetime and scope are validated.
- The CLI sends the token only over HTTPS or to localhost, and does not follow redirects.
- Tokens are not printed unless you pass `--show-token`. The MSAL cache is DPAPI-encrypted per user.
- Your code never handles the PRT. WAM holds it and returns only access tokens.

Still needed before production:

- Serve the API over HTTPS (Kestrel certificate or a TLS-terminating proxy) and set `AllowedHosts`.
- Add rate limiting, central logging and monitoring.
- Authorize beyond the scope (app roles, groups or specific client IDs via `azp`) if not every tenant user should have access.
- Code-sign `mycli.exe`.
- Decide who can write to the folder holding `mycli.exe` and `mycli.json`; anyone who can may redirect your token.
