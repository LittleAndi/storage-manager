using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

public enum TokenCheck
{
    Valid,
    Invalid,
    // Supabase could not answer, so nothing is known about the token
    Unavailable,
    // VITE_SUPABASE_URL or VITE_SUPABASE_ANON_KEY is missing
    NotConfigured
}

/// <summary>
/// Asks Supabase Auth whether an access token belongs to a signed-in user. Asking Supabase
/// works for every signing key type and also rejects the public anon key, which is a validly
/// signed JWT but does not belong to a user.
/// </summary>
public class SupabaseTokenValidator(HttpClient http, IMemoryCache cache, ILogger<SupabaseTokenValidator> log)
{
    // Accepted tokens are remembered briefly so that listing images does not call Supabase
    // every time. A token can therefore outlive sign-out or expiry by at most this long.
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

    public async Task<TokenCheck> CheckAsync(string token, CancellationToken cancellationToken)
    {
        // Same names as the web app's build variables, so each value has one name everywhere
        string? supabaseUrl = Environment.GetEnvironmentVariable("VITE_SUPABASE_URL");
        string? anonKey = Environment.GetEnvironmentVariable("VITE_SUPABASE_ANON_KEY");
        if (string.IsNullOrWhiteSpace(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
        {
            log.LogError("VITE_SUPABASE_URL or VITE_SUPABASE_ANON_KEY not configured");
            return TokenCheck.NotConfigured;
        }

        // Only a hash of the token is kept in memory
        string cacheKey = "token:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        if (cache.TryGetValue(cacheKey, out _)) return TokenCheck.Valid;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{supabaseUrl.Trim().TrimEnd('/')}/auth/v1/user");
            request.Headers.Add("apikey", anonKey.Trim());
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                cache.Set(cacheKey, true, CacheTime);
                return TokenCheck.Valid;
            }

            log.LogWarning("Supabase answered {StatusCode} to a token check", (int)response.StatusCode);
            bool rejected = (int)response.StatusCode is >= 400 and < 500
                && response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout);
            return rejected ? TokenCheck.Invalid : TokenCheck.Unavailable;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            log.LogError(ex, "Could not reach Supabase to check a token");
            return TokenCheck.Unavailable;
        }
    }
}
