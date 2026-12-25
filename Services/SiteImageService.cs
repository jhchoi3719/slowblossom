using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace RotationDating.Web.Services;

// 홈페이지 사진을 화면 크기에 맞게 줄인 사본(WebP)으로 내려준다.
// 원본(/uploads/site)은 그대로 두고, 줄인 사본은 {DATA_DIR}/cache/img/{폭}/ 에 한 번만 만든다.
public sealed class SiteImageService
{
    // 홈페이지에서 쓰는 사진 형식만 읽어요. TIFF 등은 부품의 보안 문제(GHSA-v76p-62qx-wwq2)가 있어 아예 열지 않아요
    private static readonly Configuration PhotoFormats = new(
        new SixLabors.ImageSharp.Formats.Jpeg.JpegConfigurationModule(),
        new SixLabors.ImageSharp.Formats.Png.PngConfigurationModule(),
        new SixLabors.ImageSharp.Formats.Gif.GifConfigurationModule(),
        new WebpConfigurationModule());

    public const int Thumb = 640;
    public const int Large = 1600;
    public static readonly int[] Widths = [Thumb, Large];
    public const string CacheControl = "public, max-age=31536000, immutable";

    private const string OriginalPrefix = SiteUploadService.RequestPath + "/";
    private static readonly HashSet<string> Resizable = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private readonly string _originals;
    private readonly string _cache;
    private readonly ILogger<SiteImageService> _logger;

    // Render 인스턴스 메모리가 작아서 한 번에 한 장씩만 줄인다.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SiteImageService(SiteStorageOptions storage, ILogger<SiteImageService> logger)
    {
        _originals = Path.Combine(storage.RootPath, "uploads", "site");
        _cache = Path.Combine(storage.RootPath, "cache", "img");
        _logger = logger;
    }

    // /uploads/site/abc.jpg → /img/640/abc.jpg (줄일 수 없는 주소는 그대로)
    public static string Url(string? url, int width)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith(OriginalPrefix, StringComparison.OrdinalIgnoreCase))
            return url ?? "";
        var file = url[OriginalPrefix.Length..];
        if (!IsSafeName(file) || !Resizable.Contains(Path.GetExtension(file)))
            return url;
        return $"/img/{width}/{file}";
    }

    public static bool IsSafeName(string file) =>
        file.Length is > 0 and < 120 && file == Path.GetFileName(file) && !file.Contains("..", StringComparison.Ordinal);

    public string? OriginalPath(string file)
    {
        if (!IsSafeName(file))
            return null;
        var path = Path.Combine(_originals, file);
        return File.Exists(path) ? path : null;
    }

    // 줄인 사본의 경로. 원본이 없거나 줄이지 못하면 null
    public async Task<string?> GetOrCreateAsync(int width, string file, CancellationToken token = default)
    {
        if (!Widths.Contains(width) || !Resizable.Contains(Path.GetExtension(file)))
            return null;
        var source = OriginalPath(file);
        if (source is null)
            return null;

        var target = Path.Combine(_cache, width.ToString(), Path.GetFileNameWithoutExtension(file) + ".webp");
        if (File.Exists(target))
            return target;

        await _gate.WaitAsync(token);
        try
        {
            if (File.Exists(target))
                return target;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temp = target + ".tmp";
            // 큰 JPEG는 디코딩 단계에서부터 작게 읽어 메모리를 아낀다 (세로 사진도 폭 기준이 되도록 높이는 넉넉히)
            var options = new DecoderOptions { Configuration = PhotoFormats, TargetSize = new Size(width, width * 3) };
            using (var image = await Image.LoadAsync(options, source, token))
            {
                image.Mutate(x => x.AutoOrient());
                if (image.Width > width)
                    image.Mutate(x => x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(width, 0) }));
                image.Metadata.ExifProfile = null;
                await image.SaveAsync(temp, new WebpEncoder { Quality = 78 }, token);
            }
            File.Move(temp, target, overwrite: true);
            return target;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not resize {File} to {Width}px", file, width);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    // 서버가 켜질 때 미리 줄여 두어, 첫 방문자가 기다리지 않게 한다.
    public async Task WarmAsync(CancellationToken token = default)
    {
        if (!Directory.Exists(_originals))
            return;
        var made = 0;
        foreach (var path in Directory.EnumerateFiles(_originals))
        {
            var file = Path.GetFileName(path);
            if (!Resizable.Contains(Path.GetExtension(file)))
                continue;
            foreach (var width in Widths)
            {
                var target = Path.Combine(_cache, width.ToString(), Path.GetFileNameWithoutExtension(file) + ".webp");
                if (File.Exists(target))
                    continue;
                if (await GetOrCreateAsync(width, file, token) is not null)
                    made++;
            }
        }
        _logger.LogInformation("Site images ready ({Made} resized).", made);
    }
}
