using System.Security.Claims;
using Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

const string RequiredScope = "access_as_user";

var builder = WebApplication.CreateBuilder(args);

// Convenience for local development only. Real environment variables always win.
if (builder.Environment.IsDevelopment())
{
    EnvFile.Load(Path.Combine(builder.Environment.ContentRootPath, ".env"));
    builder.Configuration.AddEnvironmentVariables();
}

var tenantId = RequireGuid("TENANT_ID");
var clientId = RequireGuid("API_CLIENT_ID");
var authority = $"https://login.microsoftonline.com/{tenantId}/v2.0";

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Signing keys come from the jwks_uri in this document; they are cached
        // and refreshed automatically, which covers key rollover.
        options.MetadataAddress = $"{authority}/.well-known/openid-configuration";
        options.MapInboundClaims = false; // keep "scp", "oid", "name" as issued

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = authority,
            ValidateAudience = true,
            ValidAudiences = [clientId, $"api://{clientId}"],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(RequiredScope, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => HasScope(context.User, RequiredScope)));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/api/me", (ClaimsPrincipal user) => Results.Ok(new Dictionary<string, string?>
{
    ["name"] = user.FindFirstValue("name"),
    ["preferred_username"] = user.FindFirstValue("preferred_username"),
    ["oid"] = user.FindFirstValue("oid"),
}))
.RequireAuthorization(RequiredScope);

app.Run();

string RequireGuid(string key) =>
    Guid.TryParse(builder.Configuration[key], out var value) && value != Guid.Empty
        ? value.ToString()
        : throw new InvalidOperationException($"{key} must be set to a GUID (see api/.env.example).");

// "scp" is a space-separated list; match whole entries only.
static bool HasScope(ClaimsPrincipal user, string scope) =>
    user.FindAll("scp")
        .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(scope, StringComparer.Ordinal);

public partial class Program;
