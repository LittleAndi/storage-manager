using Microsoft.Extensions.Options;

namespace StorageManager.Api;

/// <summary>
/// The API runs behind nginx and a tunnel, which end HTTPS. This gives every request the
/// public scheme and host, so cookies and sign-in return addresses come out right.
/// </summary>
public class PublicUrlMiddleware(RequestDelegate next, IOptions<AppOptions> options)
{
    private readonly string scheme = options.Value.PublicUrl.Scheme;
    private readonly HostString host = HostString.FromUriComponent(options.Value.PublicUrl);

    public Task Invoke(HttpContext context)
    {
        context.Request.Scheme = scheme;
        context.Request.Host = host;
        return next(context);
    }
}
