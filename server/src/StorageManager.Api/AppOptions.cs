namespace StorageManager.Api;

/// <summary>Settings under "App", for example the environment variable App__PublicUrl.</summary>
public class AppOptions
{
    public const string Section = "App";

    /// <summary>
    /// The address people open in the browser. Links and the sign-in return address are
    /// built from it, never from request headers, which the caller controls.
    /// </summary>
    public Uri PublicUrl { get; set; } = null!;

    /// <summary>Folder for the keys that encrypt the session cookie. Losing it signs everyone out.</summary>
    public string KeysPath { get; set; } = "";

    /// <summary>Folder for uploaded images.</summary>
    public string ImagesPath { get; set; } = "";
}
