using System.Net;
using Xunit;

namespace Ephemeris.Tests.Integration;

[Collection("auth-api")]
public sealed class SpaFallbackTests(AuthApiFixture fixture)
{
    [Theory]
    [InlineData("/404")]
    [InlineData("/this-route-does-not-exist")]
    [InlineData("/api/not-real")]
    public async Task UnknownRoutesReturn404(string path)
    {
        using HttpClient client = fixture.NewClient();
        HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/dashboard")]
    [InlineData("/projects")]
    [InlineData("/projects/ephemeris")]
    [InlineData("/proposals")]
    [InlineData("/sources")]
    [InlineData("/settings")]
    public async Task KnownSpaRoutesReturn200(string path)
    {
        using HttpClient client = fixture.NewClient();
        HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", response.Content.Headers.ContentType?.ToString());
    }
}
