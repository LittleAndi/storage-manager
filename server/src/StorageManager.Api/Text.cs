namespace StorageManager.Api;

/// <summary>Checks text from the caller.</summary>
public static class Text
{
    public static string Required(string? value, string field, int max = 200) =>
        Limited(value, field, max) ?? throw Refusal.Invalid($"{field} is required");

    /// <summary>Trims, and turns empty text into null.</summary>
    public static string? Limited(string? value, string field, int max = 200)
    {
        string? text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        // Postgres can't store this character
        if (text.Contains('\0')) throw Refusal.Invalid($"{field} contains a character that isn't allowed");
        return text.Length <= max ? text : throw Refusal.Invalid($"{field} can be at most {max} characters");
    }
}
