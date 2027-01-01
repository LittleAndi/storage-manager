using System.Xml.Linq;

namespace StorageManager.Api.Import;

/// <summary>Reads the images in Azure Blob Storage, through an address with a read-only key (SAS) for the container.</summary>
public class BlobImages(HttpClient http, Uri container)
{
    private readonly string address = container.GetLeftPart(UriPartial.Path).TrimEnd('/');
    private readonly string key = container.Query.TrimStart('?');

    /// <summary>The name of the full-size file of each image.</summary>
    public async Task<Dictionary<Guid, string>> List()
    {
        var files = new Dictionary<Guid, string>();
        string marker = "";
        do
        {
            using var response = await http.GetAsync(
                $"{address}?restype=container&comp=list&marker={Uri.EscapeDataString(marker)}&{key}");
            Check(response);
            var page = XDocument.Parse(await response.Content.ReadAsStringAsync());
            foreach (string name in page.Descendants("Blob").Select(b => b.Element("Name")!.Value))
            {
                // <id>/<id>-original.webp, and a thumbnail that is made again here
                if (name.Contains("-original.", StringComparison.Ordinal) && Guid.TryParse(name.Split('/')[0], out var id))
                {
                    files[id] = name;
                }
            }
            marker = page.Root?.Element("NextMarker")?.Value ?? "";
        } while (marker.Length > 0);
        return files;
    }

    public async Task<byte[]> Read(string name)
    {
        using var response = await http.GetAsync($"{address}/{name}?{key}");
        Check(response);
        return await response.Content.ReadAsByteArrayAsync();
    }

    // EnsureSuccessStatusCode could be used too, but the address with the key must never reach a log
    private static void Check(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Azure Blob Storage answered {(int)response.StatusCode} {response.ReasonPhrase}");
        }
    }
}
