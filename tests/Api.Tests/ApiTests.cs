using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Api.Tests;

public sealed class ApiTests : IDisposable
{
    private const string TenantId = "11111111-1111-1111-1111-111111111111";
    private const string ClientId = "22222222-2222-2222-2222-222222222222";
    private const string Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };
    private readonly WebApplicationFactory<Program> _factory;

    public ApiTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("TENANT_ID", TenantId);
            builder.UseSetting("API_CLIENT_ID", ClientId);

            // Replace only the key source (no network); all validation rules stay as shipped.
            builder.ConfigureTestServices(services =>
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
                    metadata.SigningKeys.Add(_key);
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                }));
        });
    }

    public void Dispose() => _factory.Dispose();

    private string Token(
        string issuer = Issuer,
        string audience = ClientId,
        string? scope = "access_as_user",
        int expiresInMinutes = 10,
        SecurityKey? key = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["name"] = "Test User",
            ["preferred_username"] = "test@example.com",
            ["oid"] = "33333333-3333-3333-3333-333333333333",
        };
        if (scope is not null) claims["scp"] = scope;

        var expires = DateTime.UtcNow.AddMinutes(expiresInMinutes);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = expires.AddHours(-1),
            NotBefore = expires.AddHours(-1),
            Expires = expires,
            SigningCredentials = new SigningCredentials(key ?? _key, SecurityAlgorithms.RsaSha256),
        });
    }

    private async Task<HttpResponseMessage> GetMe(string? token)
    {
        var client = _factory.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/api/me");
    }

    [Fact]
    public async Task Health_is_public()
    {
        var body = await _factory.CreateClient().GetStringAsync("/health");
        Assert.Equal("""{"status":"ok"}""", body);
    }

    [Theory]
    [InlineData(ClientId, "access_as_user")]
    [InlineData($"api://{ClientId}", "other access_as_user")]
    public async Task Valid_token_returns_claims(string audience, string scope)
    {
        var response = await GetMe(Token(audience: audience, scope: scope));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal("Test User", body!["name"]);
        Assert.Equal("test@example.com", body["preferred_username"]);
        Assert.Equal("33333333-3333-3333-3333-333333333333", body["oid"]);
    }

    [Fact]
    public async Task Missing_token_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetMe(null)).StatusCode);

    [Fact]
    public async Task Expired_token_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetMe(Token(expiresInMinutes: -10))).StatusCode);

    [Fact]
    public async Task Wrong_audience_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetMe(Token(audience: "someone-else"))).StatusCode);

    [Fact]
    public async Task Wrong_issuer_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await GetMe(Token(issuer: $"https://sts.windows.net/{TenantId}/"))).StatusCode);

    [Fact]
    public async Task Wrong_signing_key_is_401()
    {
        var other = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetMe(Token(key: other))).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("access_as_user_extra")]
    public async Task Missing_scope_is_403(string? scope) =>
        Assert.Equal(HttpStatusCode.Forbidden, (await GetMe(Token(scope: scope))).StatusCode);
}
