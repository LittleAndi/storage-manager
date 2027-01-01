using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using StorageManager.Api.Data;

namespace StorageManager.Api.Auth;

/// <summary>The signed-in session: an encrypted cookie that holds only the user's id.</summary>
public static class Session
{
    public const string Scheme = "session";
    // The __Host- prefix makes the browser refuse the cookie for any other host
    public const string CookieName = "__Host-session";

    public static void AddUserSession(this IServiceCollection services) => services
        .AddAuthentication(Scheme)
        .AddCookie(Scheme, options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromDays(60);
            options.SlidingExpiration = true;
            // A deleted account is signed out everywhere, also where the cookie is still valid
            options.Events.OnValidatePrincipal = async context =>
            {
                var id = context.Principal?.TryGetUserId();
                var db = context.HttpContext.RequestServices.GetRequiredService<Database>();
                bool exists = id is not null && await db.AsUser(id.Value,
                    c => c.QuerySingleAsync<bool>("select exists (select 1 from users)"), context.HttpContext.RequestAborted);
                if (exists) return;
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(Scheme);
            };
            // An API answers with a status code, it does not redirect to a sign-in page
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

    public static ClaimsPrincipal CreatePrincipal(Guid userId) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], Scheme));

    public static Guid UserId(this ClaimsPrincipal user) =>
        user.TryGetUserId() ?? throw new InvalidOperationException("The request has no signed-in user");

    public static Guid? TryGetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
