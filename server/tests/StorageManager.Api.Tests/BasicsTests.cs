using Microsoft.AspNetCore.Hosting;
using System.Net;

namespace StorageManager.Api.Tests;

public class BasicsTests(ApiFixture api)
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/readyz")]
    public async Task Health_checks_need_no_sign_in(string path)
    {
        var response = await api.Browser().GetAsync(path, Stop);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_reports_a_database_that_does_not_answer()
    {
        await using var broken = api.WithWebHostBuilder(b =>
            b.UseSetting("ConnectionStrings:App", "Host=localhost;Port=1;Username=x;Password=x"));
        var response = await broken.CreateClient().GetAsync("/readyz", Stop);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Everything_else_requires_sign_in()
    {
        var response = await api.Browser().GetAsync("/api/anything", Stop);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("Sec-Fetch-Site", "cross-site", HttpStatusCode.Forbidden)]
    [InlineData("Sec-Fetch-Site", "same-site", HttpStatusCode.Forbidden)]
    [InlineData("Sec-Fetch-Site", "same-origin", HttpStatusCode.Unauthorized)]
    [InlineData("Origin", "https://other.test", HttpStatusCode.Forbidden)]
    [InlineData("Origin", "null", HttpStatusCode.Forbidden)]
    [InlineData("Origin", ApiFixture.PublicUrl, HttpStatusCode.Unauthorized)]
    public async Task Changes_from_other_sites_are_refused(string header, string value, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/anything");
        request.Headers.Add(header, value);
        var response = await api.Browser().SendAsync(request, Stop);
        Assert.Equal(expected, response.StatusCode);
    }
}
