namespace StorageManager.Api.Auth;

public static class ReturnUrl
{
    /// <summary>
    /// The page to go to after sign-in, if it is a page in the app. Anything else becomes the
    /// start page, so a link to the sign-in can't send people to another site.
    /// </summary>
    public static string Clean(string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/' || url.Any(char.IsControl) || url.Contains('\\')) return "/";
        // "//other.site" is a full address without a scheme
        if (url.StartsWith("//", StringComparison.Ordinal)) return "/";
        bool isApi = url.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
        return isApi ? "/" : url;
    }
}
