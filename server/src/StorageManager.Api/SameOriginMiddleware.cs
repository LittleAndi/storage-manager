using Microsoft.Extensions.Options;

namespace StorageManager.Api;

/// <summary>
/// Refuses changing requests that a browser sends from another site. SameSite cookies do not
/// cover other apps on the same domain, which count as the same site but not the same origin.
/// </summary>
public class SameOriginMiddleware(RequestDelegate next, IOptions<AppOptions> options)
{
    private readonly string origin = options.Value.PublicUrl.GetLeftPart(UriPartial.Authority);

    public Task Invoke(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || IsSameOrigin(request.Headers))
        {
            return next(context);
        }
        return Results.Problem("Requests from other sites are not allowed",
            statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
    }

    private bool IsSameOrigin(IHeaderDictionary headers)
    {
        string fetchSite = headers["Sec-Fetch-Site"].ToString();
        if (fetchSite.Length > 0) return fetchSite is "same-origin";
        string from = headers.Origin.ToString();
        // Browsers send at least one of the two. Without both it is not a browser.
        return from.Length == 0 || string.Equals(from, origin, StringComparison.OrdinalIgnoreCase);
    }
}
