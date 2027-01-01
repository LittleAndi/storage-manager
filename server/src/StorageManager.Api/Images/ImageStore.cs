using Microsoft.Extensions.Options;
using NetVips;

namespace StorageManager.Api.Images;

/// <summary>
/// The image files: one folder per image with the full size and a thumbnail, both WebP.
/// The name of the folder is the image's id, so nothing from the caller becomes part of a path.
/// </summary>
public class ImageStore
{
    public const string Original = "original";
    public const string Thumbnail = "thumbnail";

    private const long MaxPixels = 110_000_000;
    // An ordinary phone photo of 12 megapixels keeps its full size. Larger ones are shrunk to it,
    // since 48 megapixels took 650 MB of memory and 16 seconds to save.
    private const int MaxSide = 4096;
    private static readonly string[] Formats = ["Jpeg", "Png", "Webp", "Nsgif", "Heif"];

    private readonly string root;
    private readonly ILogger<ImageStore> log;
    // A large photo needs a few hundred MB while it is converted, so one at a time
    private readonly SemaphoreSlim turn = new(1);

    static ImageStore()
    {
        // Only read ordinary photo formats. libvips also reads SVG, PDF and others, which are
        // a larger risk with files from strangers.
        Operation.Block("VipsForeignLoad", true);
        foreach (string format in Formats) Operation.Block($"VipsForeignLoad{format}", false);
        // Nothing is converted twice, so the cache only costs memory
        Cache.Max = 0;
        NetVips.NetVips.Concurrency = 2;
    }

    public ImageStore(IOptions<AppOptions> options, ILogger<ImageStore> log)
    {
        root = Directory.CreateDirectory(options.Value.ImagesPath).FullName;
        this.log = log;
    }

    public string PathTo(Guid id, string variant) => Path.Combine(Folder(id), $"{variant}.webp");

    private string Folder(Guid id)
    {
        string name = id.ToString("D");
        return Path.Combine(root, name[..2], name);
    }

    /// <summary>Converts and saves a photo. Refuses files that aren't photos.</summary>
    public async Task Save(Guid id, byte[] upload, CancellationToken stop)
    {
        await turn.WaitAsync(stop);
        string folder = Folder(id);
        string unfinished = folder + ".tmp";
        try
        {
            Directory.CreateDirectory(unfinished);
            await Task.Run(() => Convert(upload, unfinished), stop);
            // The image exists with both files or not at all
            Directory.Move(unfinished, folder);
        }
        catch (VipsException ex)
        {
            log.LogInformation(ex, "An upload could not be read as an image");
            throw Refusal.Invalid("The file isn't a photo that can be read");
        }
        finally
        {
            if (Directory.Exists(unfinished)) Directory.Delete(unfinished, recursive: true);
            turn.Release();
        }
    }

    private static void Convert(byte[] upload, string folder)
    {
        // Only the header is read here
        using (var header = Image.NewFromBuffer(upload))
        {
            if ((long)header.Width * header.Height > MaxPixels) throw Refusal.Invalid("The photo has too many pixels");
        }

        // Without Exif, which can tell where the photo was taken. The colour profile stays.
        const Enums.ForeignKeep keep = Enums.ForeignKeep.Icc;

        // 480x360 covers a card on a computer, and on a phone with a sharp screen
        using (var thumbnail = Image.ThumbnailBuffer(upload, 480, height: 360, crop: Enums.Interesting.Centre))
        {
            thumbnail.Webpsave(Path.Combine(folder, $"{Thumbnail}.webp"), q: 80, keep: keep);
        }

        // Loaded first, because ThumbnailBuffer accepts files that were cut off
        using var whole = Image.NewFromBuffer(upload, access: Enums.Access.Sequential, failOn: Enums.FailOn.Truncated);
        // Turns the photo the right way up too
        using var photo = whole.ThumbnailImage(MaxSide, height: MaxSide, size: Enums.Size.Down);
        photo.Webpsave(Path.Combine(folder, $"{Original}.webp"), q: 90, effort: 4, keep: keep);
    }

    /// <summary>
    /// Deletes files of images that are gone from the database. A failure is only logged,
    /// because the cleanup job tries again.
    /// </summary>
    public void Delete(IEnumerable<Guid> ids)
    {
        foreach (var id in ids)
        {
            try
            {
                Directory.Delete(Folder(id), recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
                // Already gone
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "Could not delete the files of image {Image}", id);
            }
        }
    }

    /// <summary>Deletes what is left of uploads that were cut off by a crash or restart.</summary>
    public void DeleteUnfinished(TimeSpan age)
    {
        var limit = DateTime.UtcNow - age;
        foreach (var folder in Folders().Where(d => d.Name.EndsWith(".tmp", StringComparison.Ordinal) && d.LastWriteTimeUtc < limit).ToArray())
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>The images that have files older than this.</summary>
    public IEnumerable<Guid> FilesOlderThan(TimeSpan age)
    {
        var limit = DateTime.UtcNow - age;
        return Folders()
            .Where(d => d.LastWriteTimeUtc < limit)
            .Select(d => Guid.TryParseExact(d.Name, "D", out var id) ? id : (Guid?)null)
            .OfType<Guid>();
    }

    private IEnumerable<DirectoryInfo> Folders() => new DirectoryInfo(root)
        .EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 });
}
