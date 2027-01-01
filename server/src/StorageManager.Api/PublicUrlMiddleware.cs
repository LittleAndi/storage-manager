using Microsoft.Extensions.Options;

namespace StorageManager.Api;

/// <summary>
/// The API runs behind nginx and a tunnel, which end HTTPS. This gives every request the
/// public scheme and host, so cookies and sign-in return addresses come out right.
/// </summary>
public class PublicUrlMiddleware(RequestDelegate next, IOptions<AppOptions> options)
{
    private readonly string scheme = options.Value.PublicUrl.Scheme;
    // Authority leaves out the default port. With ":443" the return address doesn't match the
    // one that is registered at Google and Facebook.
    private readonly HostString host = new(options.Value.PublicUrl.Authority);

    public Task Invoke(HttpContext context)
    {
        context.Request.Scheme = scheme;
        context.Request.Host = host;
        return next(context);
    }
}
