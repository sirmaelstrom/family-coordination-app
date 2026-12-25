using System.Collections.Concurrent;
using SkiaSharp;

namespace FamilyCoordinationApp.Services;

/// <summary>
/// Small copies of stored photos for lists and pickers, made the first time one is asked for and kept in
/// <c>uploads/{householdId}/small/</c>. Making them on demand means photos stored before this existed, and photos
/// fetched by an agent or copied from another household, need no conversion.
///
/// <para>A small copy is only ever an optimisation: <see cref="GetAsync"/> returns null whenever it cannot or should
/// not make one, and the caller serves the original.</para>
///
/// <para>The bytes come from members and other sites, so what a decode may cost is bounded before it starts: the
/// declared size is checked first, at most <see cref="Workers"/> run at once, and a request that cannot get a turn
/// in <see cref="MaxWait"/> gets the original instead of queueing.</para>
/// </summary>
public sealed class SmallPhotos(ILogger<SmallPhotos> logger)
{
    /// <summary>The one width on offer. Accepting any width would let a caller fill the disk with copies.</summary>
    public const int Width = 640;

    public const string Folder = "small";
    public const string ContentType = "image/webp";

    /// <summary>Largest original this will open. A progressive JPEG is held whole in memory, so this bounds that.</summary>
    internal const long MaxSourcePixels = 64_000_000;

    /// <summary>Largest picture this will hold decoded (4 bytes a pixel). JPEG and WebP decode below full size.</summary>
    internal const long MaxDecodedPixels = 25_000_000;

    private const int Quality = 80;
    private const int Workers = 2;
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _turns = new(Workers, Workers);
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _making = new();

    /// <summary>Where the small copy of <paramref name="originalFullPath"/> is kept.</summary>
    public static string PathFor(string originalFullPath) =>
        Path.Combine(Path.GetDirectoryName(originalFullPath)!, Folder, Path.GetFileName(originalFullPath) + ".webp");

    /// <summary>The full path of the small copy, or null when the original should be served.</summary>
    public async Task<string?> GetAsync(string originalFullPath, CancellationToken cancellationToken = default)
    {
        var smallPath = PathFor(originalFullPath);
        if (File.Exists(smallPath)) return smallPath;

        // Requests for the same photo share one piece of work, which no single caller's cancellation may end.
        var making = _making.GetOrAdd(
            smallPath, _ => new Lazy<Task<string?>>(() => MakeInTurnAsync(originalFullPath, smallPath)));
        return await making.Value.WaitAsync(cancellationToken);
    }

    private async Task<string?> MakeInTurnAsync(string originalFullPath, string smallPath)
    {
        try
        {
            if (!await _turns.WaitAsync(MaxWait)) return null;
            try
            {
                // It may have been finished between the caller's look and this one.
                return File.Exists(smallPath) ? smallPath : await Task.Run(() => TryMake(originalFullPath, smallPath));
            }
            finally
            {
                _turns.Release();
            }
        }
        finally
        {
            _making.TryRemove(smallPath, out _);
        }
    }

    private string? TryMake(string originalFullPath, string smallPath)
    {
        string? unfinished = null;
        try
        {
            using var small = Shrink(originalFullPath);
            if (small is null || small.Size >= new FileInfo(originalFullPath).Length) return null;

            Directory.CreateDirectory(Path.GetDirectoryName(smallPath)!);
            // Written aside and moved, so a reader never sees half a file and a crash leaves no broken copy behind.
            unfinished = $"{smallPath}.{Guid.NewGuid():N}.tmp";
            using (var stream = File.Create(unfinished)) small.SaveTo(stream);
            File.Move(unfinished, smallPath, overwrite: true);
            // The photo may have been deleted meanwhile. A delete removes the original first and then its copy, so
            // whichever of the two finishes last leaves nothing behind.
            if (File.Exists(originalFullPath)) return smallPath;
            File.Delete(smallPath);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not make a small copy of {FileName}; serving the original", Path.GetFileName(originalFullPath));
            if (unfinished is not null)
            {
                try { File.Delete(unfinished); } catch { /* best-effort cleanup */ }
            }
            return null;
        }
    }

    /// <summary>The encoded small copy, or null when this picture is better served as it is.</summary>
    private static SKData? Shrink(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null) return null;

        var source = codec.Info;
        if (source.Width <= 0 || source.Height <= 0 || (long)source.Width * source.Height > MaxSourcePixels) return null;
        // A small copy would hold only the first frame.
        if (codec.FrameCount > 1) return null;

        // Phones store the photo as the sensor saw it, with a note saying which way is up.
        var origin = codec.EncodedOrigin;
        var sideways = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var shownWidth = sideways ? source.Height : source.Width;
        var shownHeight = sideways ? source.Width : source.Height;
        if (shownWidth <= Width) return null;

        var scale = (float)Width / shownWidth;
        // JPEG and WebP can be read at a fraction of their size, which is what keeps a phone photo cheap. JPEG offers
        // eighths and answers with the nearest, so step up to the first that is not below the target.
        var decodeSize = new SKSizeI(source.Width, source.Height);
        for (var eighths = (int)Math.Ceiling(scale * 8); eighths < 8; eighths++)
        {
            var offered = codec.GetScaledDimensions(eighths / 8f);
            if ((sideways ? offered.Height : offered.Width) < Width) continue;
            decodeSize = offered;
            break;
        }
        if ((long)decodeSize.Width * decodeSize.Height > MaxDecodedPixels) return null;

        using var srgb = SKColorSpace.CreateSrgb();
        var decodeInfo = new SKImageInfo(decodeSize.Width, decodeSize.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb);
        using var decoded = new SKBitmap();
        if (!decoded.TryAllocPixels(decodeInfo)) return null;
        // Anything but a complete decode (a truncated upload, say) is left to the browser, which shows what it can.
        if (codec.GetPixels(decodeInfo, decoded.GetPixels()) != SKCodecResult.Success) return null;

        // Lets the image below share these pixels instead of copying them.
        decoded.SetImmutable();

        var target = new SKImageInfo(
            Width, Math.Max(1, (int)Math.Round(shownHeight * scale)), SKColorType.Rgba8888, SKAlphaType.Premul, srgb);
        using var surface = SKSurface.Create(target);
        if (surface is null) return null;

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Concat(Upright(origin, target.Width, target.Height));
        using var image = SKImage.FromBitmap(decoded);
        var drawn = sideways ? new SKRect(0, 0, target.Height, target.Width) : new SKRect(0, 0, target.Width, target.Height);
        canvas.DrawImage(image, drawn, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

        using var result = surface.Snapshot();
        return result.Encode(SKEncodedImageFormat.Webp, Quality);
    }

    /// <summary>Turns stored pixels the way they should be seen, for a picture <paramref name="w"/> by <paramref name="h"/> when shown.</summary>
    private static SKMatrix Upright(SKEncodedOrigin origin, float w, float h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, w, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, w, -1, 0, h, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, h, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
