using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace StorageManager.Api.Tests;

/// <summary>A person's account at Google or Facebook.</summary>
public record Account(string Provider, string Id, string? Email = null, string? Name = null, bool EmailVerified = true);

/// <summary>
/// Answers the calls the API makes to Google and Facebook. The account travels inside the
/// code and the access token, so nothing needs to be set up in advance.
/// </summary>
public class FakeProviders : HttpMessageHandler
{
    public static string CodeFor(Account account) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(account));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        string url = request.RequestUri!.GetLeftPart(UriPartial.Path);
        if (request.Content is not null || url.EndsWith("/access_token", StringComparison.Ordinal))
        {
            var form = QueryHelpers.ParseQuery(request.Content is null
                ? request.RequestUri.Query : await request.Content.ReadAsStringAsync(stop));
            Assert.StartsWith(ApiFixture.PublicUrl + "/api/auth/", form["redirect_uri"].ToString());
            return Json(new { access_token = form["code"].ToString(), token_type = "bearer", expires_in = 3600 });
        }

        string token = request.Headers.Authorization?.Parameter
            ?? QueryHelpers.ParseQuery(request.RequestUri.Query)["access_token"].ToString();
        var account = JsonSerializer.Deserialize<Account>(Base64Url.DecodeFromChars(token))!;
        return request.RequestUri.Host.EndsWith("googleapis.com", StringComparison.Ordinal)
            ? Json(new
            {
                sub = account.Id,
                email = account.Email,
                email_verified = account.EmailVerified,
                name = account.Name,
                picture = "https://google.test/picture"
            })
            : Json(new
            {
                id = account.Id,
                email = account.Email,
                name = account.Name,
                picture = new { data = new { url = "https://facebook.test/picture" } }
            });
    }

    private static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}
