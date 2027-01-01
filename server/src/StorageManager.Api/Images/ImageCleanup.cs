using Dapper;
using Npgsql;
using StorageManager.Api.Data;

namespace StorageManager.Api.Images;

/// <summary>
/// Removes photos that were uploaded but never saved on a space or box, and files that no
/// longer have a row in the database.
/// </summary>
public class ImageCleanup(Database db, ImageStore files, ILogger<ImageCleanup> log) : BackgroundService
{
    private static readonly TimeSpan Grace = TimeSpan.FromHours(24);
    private const int SmallNumber = 20;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stop))
        {
            try
            {
                await Run(Grace, stop);
            }
            catch (Exception ex) when (ex is NpgsqlException or IOException or UnauthorizedAccessException)
            {
                log.LogError(ex, "The image cleanup failed and is tried again in an hour");
            }
        }
    }

    public async Task Run(TimeSpan grace, CancellationToken stop)
    {
        var loose = (await db.AsSystem(c => c.QueryAsync<Guid>("select app.delete_loose_images(@grace)", new { grace }), stop)).ToArray();
        files.Delete(loose);
        files.DeleteUnfinished(grace);

        Guid[] onDisk = [.. files.FilesOlderThan(grace)];
        var known = (await db.AsSystem(c => c.QueryAsync<Guid>("select app.existing_images(@onDisk)", new { onDisk }), stop)).ToHashSet();
        Guid[] unknown = [.. onDisk.Where(id => !known.Contains(id))];
        // Many unknown files at once points to the wrong database or a restored old one
        if (unknown.Length > SmallNumber && unknown.Length > onDisk.Length / 10)
        {
            log.LogError("{Unknown} of {Total} images are not in the database. Nothing is deleted.", unknown.Length, onDisk.Length);
            return;
        }
        files.Delete(unknown);
        if (loose.Length + unknown.Length > 0)
        {
            log.LogInformation("Removed {Loose} unused photos and {Unknown} leftover files", loose.Length, unknown.Length);
        }
    }
}
