using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace MementoMori.Api.Controllers;

/// <summary>
/// Local cache for game images: downloaded from the asset server and saved to disk the first time, returned directly afterwards, cached by the browser for a year
/// </summary>
[ApiController]
[Route("api/assets")]
public partial class AssetsController : ControllerBase
{
    private const string CacheDir = "AssetCache";

    private static readonly Dictionary<string, string> Upstreams = new()
    {
        ["convert"] = "https://list.moonheart.dev/d/public/mmtm/AddressableConvertAssets",
        ["local"] = "https://list.moonheart.dev/d/public/mmtm/AddressableLocalAssets",
    };

    private static readonly HttpClient Http = new() {Timeout = TimeSpan.FromSeconds(30)};
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    // Only allow ordinary asset paths, to prevent ../ and the like from escaping the cache directory
    [GeneratedRegex(@"^[A-Za-z0-9_\-/]+\.(png|jpg|jpeg|webp|json|atlas|txt)$")]
    private static partial Regex SafePath();

    [HttpGet("{source}/{**path}")]
    public async Task<IActionResult> Get(string source, string path, CancellationToken ct)
    {
        if (!Upstreams.TryGetValue(source, out var upstream) || path.Contains("..") || !SafePath().IsMatch(path)) return NotFound();

        var file = Path.GetFullPath(Path.Combine(CacheDir, source, path));
        if (!System.IO.File.Exists(file))
        {
            using var resp = await Http.GetAsync($"{upstream}/{path}", ct);
            if (!resp.IsSuccessStatusCode) return StatusCode((int) resp.StatusCode);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = $"{file}.{Guid.NewGuid():N}.tmp";
            await System.IO.File.WriteAllBytesAsync(tmp, await resp.Content.ReadAsByteArrayAsync(ct), ct);
            System.IO.File.Move(tmp, file, true);
        }

        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return PhysicalFile(file, ContentTypes.TryGetContentType(file, out var type) ? type : "application/octet-stream");
    }
}
