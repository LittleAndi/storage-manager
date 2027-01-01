using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using StorageManager.Api.Data;

namespace StorageManager.Api.Auth;

public static class AuthEndpoints
{
    private record Profile
    {
        public Guid Id { get; init; }
        public string? Email { get; init; }
        public string? FullName { get; init; }
        public string? AvatarUrl { get; init; }
        /// <summary>The providers this user can sign in with.</summary>
        public string[] Providers { get; init; } = [];
    }

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");

        // The providers that are set up, so the sign-in page only shows those
        auth.MapGet("/providers", async (IAuthenticationSchemeProvider schemes) =>
            (await schemes.GetAllSchemesAsync()).Select(s => s.Name).Where(n => n != Session.Scheme)).AllowAnonymous();

        auth.MapGet("/{provider}", async (string provider, string? returnUrl, IAuthenticationSchemeProvider schemes) =>
            await IsProvider(schemes, provider)
                ? Results.Challenge(new AuthenticationProperties { RedirectUri = ReturnUrl.Clean(returnUrl) }, [provider])
                : Results.NotFound()).AllowAnonymous();

        // POST, so that another site can't start it
        auth.MapPost("/{provider}/link", async (string provider, string? returnUrl, ClaimsPrincipal user,
            IAuthenticationSchemeProvider schemes) =>
            await IsProvider(schemes, provider)
                ? Results.Challenge(Providers.LinkProperties(user.UserId(), ReturnUrl.Clean(returnUrl ?? "/profile")), [provider])
                : Results.NotFound());

        auth.MapPost("/logout", () => Results.SignOut(authenticationSchemes: [Session.Scheme])).AllowAnonymous();

        app.MapGet("/api/me", async (ClaimsPrincipal user, Database db, CancellationToken stop) =>
            await db.AsUser(user.UserId(), c => c.QuerySingleAsync<Profile>("""
                select id, email, full_name, avatar_url,
                  array(select provider from identities order by provider) as providers
                from users
                """), stop));

        app.MapDelete("/api/me", async (ClaimsPrincipal user, Database db, CancellationToken stop) =>
            await db.AsUser(user.UserId(), c => c.QuerySingleAsync<bool>("select app.delete_account()"), stop)
                ? Results.SignOut(authenticationSchemes: [Session.Scheme])
                : Results.Problem("Hand over or delete the spaces you share with others first",
                    statusCode: StatusCodes.Status409Conflict));
    }

    private static async Task<bool> IsProvider(IAuthenticationSchemeProvider schemes, string name) =>
        name is Providers.Google or Providers.Facebook && await schemes.GetSchemeAsync(name) is not null;
}
