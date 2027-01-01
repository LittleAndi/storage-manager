using System.Security.Claims;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OAuth;
using StorageManager.Api.Data;

namespace StorageManager.Api.Auth;

/// <summary>
/// Sign-in with Google and Facebook. ASP.NET Core does the exchange with the provider and
/// checks that the answer belongs to this browser. What is ours is finding the user.
/// </summary>
public static class Providers
{
    public const string Google = "google";
    public const string Facebook = "facebook";

    private const string LinkTo = "link_to";
    private const string Picture = "picture";
    private const string EmailVerified = "email_verified";

    /// <summary>Adds the providers that have a client id. The others don't exist for the app.</summary>
    public static void AddProviders(this IServiceCollection services, IConfiguration configuration)
    {
        var auth = services.AddAuthentication();

        var google = configuration.GetSection("Auth:Google");
        if (!string.IsNullOrEmpty(google["ClientId"]))
        {
            auth.AddGoogle(Google, options =>
            {
                options.ClientId = google["ClientId"]!;
                options.ClientSecret = google["ClientSecret"] ?? "";
                options.UsePkce = true;
                // Let people with several Google accounts choose
                options.AdditionalAuthorizationParameters["prompt"] = "select_account";
                options.ClaimActions.MapJsonKey(Picture, "picture");
                options.ClaimActions.MapJsonKey(EmailVerified, "email_verified");
                Configure(options, Google);
            });
        }

        var facebook = configuration.GetSection("Auth:Facebook");
        if (!string.IsNullOrEmpty(facebook["AppId"]))
        {
            auth.AddFacebook(Facebook, options =>
            {
                options.AppId = facebook["AppId"]!;
                options.AppSecret = facebook["AppSecret"] ?? "";
                options.Fields.Add("picture.type(large)");
                options.ClaimActions.MapCustomJson(Picture, FacebookPicture);
                Configure(options, Facebook);
            });
        }
    }

    public static bool IsLinking(this AuthenticationProperties properties) => properties.Items.ContainsKey(LinkTo);

    /// <summary>Starts adding a provider to a signed-in user, instead of signing in with it.</summary>
    public static AuthenticationProperties LinkProperties(Guid userId, string returnUrl) => new()
    {
        RedirectUri = returnUrl,
        Items = { [LinkTo] = userId.ToString() }
    };

    private static void Configure(OAuthOptions options, string provider)
    {
        options.SignInScheme = Session.Scheme;
        options.CallbackPath = $"/api/auth/{provider}/callback";
        options.CorrelationCookie.Name = "__Host-sign-in-";
        options.CorrelationCookie.Path = "/";
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;

        options.Events.OnTicketReceived = context => Received(context, provider);
        options.Events.OnRedirectToAuthorizationEndpoint = context =>
        {
            // Linking is started with a fetch, which can't follow a redirect to another site
            if (context.Properties.IsLinking())
            {
                return context.Response.WriteAsJsonAsync(new { url = context.RedirectUri });
            }
            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnAccessDenied = context => Failed(context, context.Properties, "cancelled");
        options.Events.OnRemoteFailure = context =>
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(Providers)).LogWarning(context.Failure, "Sign-in with {Provider} failed", provider);
            return Failed(context, context.Properties, "failed");
        };
    }

    private static async Task Received(TicketReceivedContext context, string provider)
    {
        var account = context.Principal!;
        var db = context.HttpContext.RequestServices.GetRequiredService<Database>();
        var stop = context.HttpContext.RequestAborted;
        string providerUserId = account.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException($"{provider} gave no user id");
        string returnUrl = context.ReturnUri ?? "/";

        if (context.Properties!.Items.TryGetValue(LinkTo, out string? linkTo))
        {
            // The same person must still be signed in, in the same browser
            var session = await context.HttpContext.AuthenticateAsync(Session.Scheme);
            string result = session.Principal?.TryGetUserId() is { } current && current.ToString() == linkTo
                ? await db.AsUser(current, c => c.QuerySingleAsync<string>(
                    "select app.link_identity(@provider, @providerUserId)", new { provider, providerUserId }), stop)
                : "failed";
            context.Response.Redirect(WithQuery(returnUrl, "link", result));
            context.HandleResponse();
            return;
        }

        var userId = await db.AsSystem(c => c.QuerySingleAsync<Guid>(
            "select app.sign_in(@provider, @providerUserId, @email, @verified, @name, @picture)",
            new
            {
                provider,
                providerUserId,
                email = account.FindFirstValue(ClaimTypes.Email),
                // Facebook doesn't say whether an address is verified, so it never counts as that
                verified = bool.TryParse(account.FindFirstValue(EmailVerified), out bool verified) && verified,
                name = account.FindFirstValue(ClaimTypes.Name),
                picture = account.FindFirstValue(Picture)
            }), stop);

        // Nothing from the provider goes into the cookie, only our own user id
        context.Principal = Session.CreatePrincipal(userId);
        context.Properties = new AuthenticationProperties { IsPersistent = true };
    }

    private static Task Failed<T>(HandleRequestContext<T> context, AuthenticationProperties? properties, string reason)
        where T : AuthenticationSchemeOptions
    {
        context.Response.Redirect(properties?.IsLinking() == true
            ? WithQuery(properties.RedirectUri ?? "/", "link", reason)
            : WithQuery("/auth", "error", reason));
        context.HandleResponse();
        return Task.CompletedTask;
    }

    private static string WithQuery(string path, string name, string value) =>
        Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(path, name, value);

    private static string? FacebookPicture(JsonElement user) =>
        user.TryGetProperty("picture", out var picture) && picture.TryGetProperty("data", out var data)
            && data.TryGetProperty("url", out var url) ? url.GetString() : null;
}
