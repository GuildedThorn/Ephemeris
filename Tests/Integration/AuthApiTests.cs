using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Ephemeris.Tests.Integration;

[Collection("auth-api")]
public class AuthApiTests(AuthApiFixture fixture)
{
    private static string NewUsername() => "user_" + Guid.NewGuid().ToString("N")[..10];

    private static async Task RegisterAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/auth/register", new { username, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task RegisterThenLoginIssuesCookieAndNeverLeaksPasswordHash()
    {
        using HttpClient client = fixture.NewClient();
        string username = NewUsername();
        const string password = "Sup3rSecret!";
        await RegisterAsync(client, username, password);

        HttpResponseMessage login = await client.PostAsJsonAsync(
            "/api/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("token=", string.Join(";", login.Headers.GetValues("Set-Cookie")));
        JsonElement body = await login.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("twoFactorRequired").GetBoolean());

        HttpResponseMessage me = await client.GetAsync("/api/user/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        string meJson = await me.Content.ReadAsStringAsync();
        Assert.Contains(username, meJson);
        Assert.DoesNotContain("passwordhash", meJson, StringComparison.OrdinalIgnoreCase);

        HttpResponseMessage authMe = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, authMe.StatusCode);
        Assert.DoesNotContain("passwordhash", await authMe.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WrongPasswordReturnsUnauthorized()
    {
        using HttpClient client = fixture.NewClient();
        string username = NewUsername();
        await RegisterAsync(client, username, "correct-horse-battery");
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/auth/login", new { username, password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AnonymousMeReturnsNoContent()
    {
        using HttpClient client = fixture.NewClient();
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.GetAsync("/api/user/me")).StatusCode);
    }

    [Fact]
    public async Task TwoFactorCannotBeEnabledWithoutSecurityKey()
    {
        using HttpClient client = fixture.NewClient();
        string username = NewUsername();
        const string password = "password-12345";
        await RegisterAsync(client, username, password);
        await client.PostAsJsonAsync("/api/auth/login", new { username, password });

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/webauthn/two-factor", new { enabled = true });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
