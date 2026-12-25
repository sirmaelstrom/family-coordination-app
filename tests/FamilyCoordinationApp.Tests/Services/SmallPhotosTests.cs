using System.Buffers.Binary;
using FamilyCoordinationApp.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SkiaSharp;

namespace FamilyCoordinationApp.Tests.Services;

public sealed class SmallPhotosTests : IDisposable
{
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), "SmallPhotosTests", Guid.NewGuid().ToString("N"));
    private readonly string _uploads;
    private readonly SmallPhotos _photos = new(NullLogger<SmallPhotos>.Instance);

    public SmallPhotosTests()
    {
        _uploads = Path.Combine(_webRoot, "uploads", "1");
        Directory.CreateDirectory(_uploads);
    }

    public void Dispose() => Directory.Delete(_webRoot, recursive: true);

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "photo.jpg")]
    [InlineData(SKEncodedImageFormat.Png, "photo.png")]
    [InlineData(SKEncodedImageFormat.Webp, "photo.webp")]
    public async Task ALargePhoto_GetsASmallCopy_KeptForNextTime(SKEncodedImageFormat format, string name)
    {
        var original = Write(name, Encode(Quadrants(2000, 1500), format));

        var small = await _photos.GetAsync(original);

        small.Should().NotBeNull();
        using (var picture = SKBitmap.Decode(small))
        {
            (picture.Width, picture.Height).Should().Be((640, 480));
            Corners(picture).Should().Be("red green blue white");
        }
        new FileInfo(small!).Length.Should().BeLessThan(new FileInfo(original).Length / 5);

        var made = File.GetLastWriteTimeUtc(small!);
        (await _photos.GetAsync(original)).Should().Be(small);
        File.GetLastWriteTimeUtc(small!).Should().Be(made, "the second request reads the kept copy");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task APhotoTakenAtAnyAngle_ComesOutTheRightWayUp(int orientation)
    {
        // The picture a person should see is 1200 x 1600: red, green / blue, white. Store it the way a camera held at
        // this angle would, then label it.
        using var shown = Quadrants(1200, 1600);
        using var stored = AsStored(shown, orientation);
        var original = Write("phone.jpg", WithOrientation(Encode(stored, SKEncodedImageFormat.Jpeg), orientation));

        var small = await _photos.GetAsync(original);

        using var picture = SKBitmap.Decode(small);
        (picture.Width, picture.Height).Should().Be((640, 853));
        Corners(picture).Should().Be("red green blue white");
    }

    [Fact]
    public async Task ASeeThroughPicture_StaysSeeThrough()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1600, 1600, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            Noise(canvas, new SKRect(400, 400, 1200, 1200));
        }

        var small = await _photos.GetAsync(Write("logo.png", Encode(bitmap, SKEncodedImageFormat.Png)));

        using var picture = SKBitmap.Decode(small);
        picture.GetPixel(20, 20).Alpha.Should().Be(0);
        picture.GetPixel(320, 320).Alpha.Should().Be(255);
    }

    [Fact]
    public async Task AVeryWideOrTallPicture_KeepsItsShape()
    {
        var tall = await _photos.GetAsync(Write("tall.png", Encode(Quadrants(1000, 9000), SKEncodedImageFormat.Png)));
        var wide = await _photos.GetAsync(Write("wide.png", Encode(Quadrants(9000, 200), SKEncodedImageFormat.Png)));

        using var tallPicture = SKBitmap.Decode(tall);
        using var widePicture = SKBitmap.Decode(wide);
        (tallPicture.Width, tallPicture.Height).Should().Be((640, 5760));
        (widePicture.Width, widePicture.Height).Should().Be((640, 14));
    }

    public static TheoryData<string, byte[]> ServedAsTheyAre()
    {
        var jpeg = Encode(Quadrants(2000, 1500), SKEncodedImageFormat.Jpeg);
        return new TheoryData<string, byte[]>
        {
            { "already-small.jpg", Encode(Quadrants(640, 640), SKEncodedImageFormat.Jpeg) },
            { "moving.gif", Gif(700, 500, frames: 2) },
            { "cut-off.jpg", jpeg[..(jpeg.Length / 2)] },
            { "not-a-picture.jpg", "<svg onload=alert(1)>"u8.ToArray() },
            { "empty.png", [] },
            { "claims-to-be-huge.png", ClaimingSize(Encode(Quadrants(900, 900), SKEncodedImageFormat.Png), 60_000, 60_000) },
            { "too-big-to-hold.png", ClaimingSize(Encode(Quadrants(900, 900), SKEncodedImageFormat.Png), 6_000, 6_000) },
        };
    }

    [Theory]
    [MemberData(nameof(ServedAsTheyAre))]
    public async Task APictureThatCannotOrShouldNotBeShrunk_IsLeftToTheOriginal(string name, byte[] bytes)
    {
        (await _photos.GetAsync(Write(name, bytes))).Should().BeNull();

        FilesUnder(Path.Combine(_uploads, SmallPhotos.Folder)).Should().BeEmpty("nothing half-made may be left behind");
    }

    [Fact]
    public async Task AStillGif_DoesGetASmallCopy()
    {
        // The control for the moving one above: the same picture with one frame.
        (await _photos.GetAsync(Write("still.gif", Gif(700, 500, frames: 1)))).Should().NotBeNull();
    }

    [Fact]
    public async Task ManyRequestsAtOnce_AllGetTheSameWholeCopy()
    {
        var original = Write("busy.jpg", Encode(Quadrants(3000, 2000), SKEncodedImageFormat.Jpeg));

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _photos.GetAsync(original)));

        results.Distinct().Should().ContainSingle().Which.Should().Be(SmallPhotos.PathFor(original));
        FilesUnder(Path.Combine(_uploads, SmallPhotos.Folder)).Should().ContainSingle();
    }

    [Fact]
    public async Task WhenTheCopyCannotBeSaved_TheOriginalIsServed()
    {
        File.WriteAllText(Path.Combine(_uploads, SmallPhotos.Folder), "a file where the folder should go");

        (await _photos.GetAsync(Write("photo.jpg", Encode(Quadrants(2000, 1500), SKEncodedImageFormat.Jpeg)))).Should().BeNull();
    }

    [Fact]
    public async Task DeletingAPhoto_DeletesItsSmallCopy_AndThePhotoChooserNeverListsOne()
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.WebRootPath).Returns(_webRoot);
        var images = new ImageService(environment.Object, NullLogger<ImageService>.Instance);
        var small = await _photos.GetAsync(Write("photo.jpg", Encode(Quadrants(2000, 1500), SKEncodedImageFormat.Jpeg)));

        (await images.ListImagesAsync(1)).Should().Equal("/uploads/1/photo.jpg");
        await images.DeleteImageAsync("/uploads/1/photo.jpg", 1);

        FilesUnder(_uploads).Should().BeEmpty();
        File.Exists(small).Should().BeFalse();
    }

    [Fact]
    public async Task WhenTheFirstCallerGivesUp_TheCopyIsStillFinished()
    {
        var original = Write("photo.jpg", Encode(Quadrants(3000, 2000), SKEncodedImageFormat.Jpeg));
        using var hungUp = new CancellationTokenSource();

        var first = _photos.GetAsync(original, hungUp.Token);
        var second = _photos.GetAsync(original);
        await hungUp.CancelAsync();

        await first.Invoking(f => f).Should().ThrowAsync<OperationCanceledException>();
        (await second).Should().Be(SmallPhotos.PathFor(original));
    }

    [Fact]
    public async Task APhotoDeletedWhileItsCopyIsMade_LeavesNothingBehind()
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.WebRootPath).Returns(_webRoot);
        var images = new ImageService(environment.Object, NullLogger<ImageService>.Instance);
        var bytes = Encode(Quadrants(1200, 900), SKEncodedImageFormat.Jpeg);

        // The delete lands while the copy is being written, when the photo itself has already been read.
        var folder = Path.Combine(_uploads, SmallPhotos.Folder);
        for (var i = 0; i < 40; i++)
        {
            var making = _photos.GetAsync(Write($"photo{i}.jpg", bytes));
            SpinWait.SpinUntil(() => making.IsCompleted || FilesUnder(folder).Length > 0, TimeSpan.FromSeconds(10));
            await images.DeleteImageAsync($"/uploads/1/photo{i}.jpg", 1);
            await making;
        }

        FilesUnder(_uploads).Should().BeEmpty();
    }

    // ─── Pictures ───────────────────────────────────────────────────────────────────

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_uploads, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string[] FilesUnder(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : [];

    /// <summary>Red, green over blue, white, with a noisy middle so the file is as heavy as a photo.</summary>
    private static SKBitmap Quadrants(int width, int height)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        SKColor[] colours = [SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.White];
        for (var i = 0; i < 4; i++)
        {
            using var paint = new SKPaint { Color = colours[i] };
            canvas.DrawRect(i % 2 * width / 2f, i / 2 * height / 2f, width / 2f, height / 2f, paint);
        }
        Noise(canvas, new SKRect(width * 0.25f, height * 0.25f, width * 0.75f, height * 0.75f));
        return bitmap;
    }

    private static void Noise(SKCanvas canvas, SKRect area)
    {
        using var shader = SKShader.CreatePerlinNoiseTurbulence(0.4f, 0.4f, 4, 7);
        using var opaque = SKColorFilter.CreateColorMatrix([1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1]);
        using var paint = new SKPaint { Shader = shader, ColorFilter = opaque };
        canvas.DrawRect(area, paint);
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    private static string Corners(SKBitmap picture)
    {
        int right = picture.Width - 3, bottom = picture.Height - 3;
        return string.Join(' ', new[] { (2, 2), (right, 2), (2, bottom), (right, bottom) }
            .Select(at => picture.GetPixel(at.Item1, at.Item2))
            .Select(c => (c.Red > 200, c.Green > 200, c.Blue > 200) switch
            {
                (true, false, false) => "red",
                (false, true, false) => "green",
                (false, false, true) => "blue",
                (true, true, true) => "white",
                _ => c.ToString(),
            }));
    }

    /// <summary>
    /// The stored pixels for a picture that should be shown as <paramref name="shown"/>, straight from the EXIF
    /// definition: which shown edges the stored first row and first column are.
    /// </summary>
    private static SKBitmap AsStored(SKBitmap shown, int orientation)
    {
        int w = shown.Width, h = shown.Height;
        var turned = orientation >= 5;
        var stored = new SKBitmap(new SKImageInfo(turned ? h : w, turned ? w : h, SKColorType.Rgba8888, SKAlphaType.Premul));
        var from = shown.Pixels;
        var to = new SKColor[from.Length];
        for (var row = 0; row < stored.Height; row++)
        {
            for (var column = 0; column < stored.Width; column++)
            {
                var (x, y) = orientation switch
                {
                    1 => (column, row),                 // row 0 = top,    column 0 = left
                    2 => (w - 1 - column, row),         // row 0 = top,    column 0 = right
                    3 => (w - 1 - column, h - 1 - row), // row 0 = bottom, column 0 = right
                    4 => (column, h - 1 - row),         // row 0 = bottom, column 0 = left
                    5 => (row, column),                 // row 0 = left,   column 0 = top
                    6 => (w - 1 - row, column),         // row 0 = right,  column 0 = top
                    7 => (w - 1 - row, h - 1 - column), // row 0 = right,  column 0 = bottom
                    _ => (row, h - 1 - column),         // row 0 = left,   column 0 = bottom
                };
                to[row * stored.Width + column] = from[y * w + x];
            }
        }
        stored.Pixels = to;
        return stored;
    }

    private static byte[] WithOrientation(byte[] jpeg, int orientation)
    {
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0,
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    /// <summary>A real PNG whose header claims another size, the way a decompression bomb does.</summary>
    private static byte[] ClaimingSize(byte[] png, int width, int height)
    {
        var bytes = png.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(29), PngChecksum(bytes.AsSpan(12, 17)));
        return bytes;
    }

    private static uint PngChecksum(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) == 1 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>
    /// A GIF of random greys. Seven-bit colours with the code table cleared every 100 pixels keep every code exactly
    /// one byte, so no compressor is needed.
    /// </summary>
    private static byte[] Gif(int width, int height, int frames)
    {
        var random = new Random(1);
        using var gif = new MemoryStream();
        void Short(int value) { gif.WriteByte((byte)value); gif.WriteByte((byte)(value >> 8)); }

        gif.Write("GIF89a"u8);
        Short(width); Short(height);
        gif.Write([0xF6, 0, 0]);
        for (var i = 0; i < 128; i++) gif.Write([(byte)(i * 2), (byte)(i * 2), (byte)(i * 2)]);
        for (var frame = 0; frame < frames; frame++)
        {
            gif.Write([0x21, 0xF9, 4, 0, 10, 0, 0, 0, 0x2C]);
            Short(0); Short(0); Short(width); Short(height);
            gif.Write([0, 7]);
            var codes = new List<byte>();
            for (var pixel = 0; pixel < width * height; pixel++)
            {
                if (pixel % 100 == 0) codes.Add(128);
                codes.Add((byte)random.Next(128));
            }
            codes.Add(129);
            foreach (var block in codes.Chunk(255)) { gif.WriteByte((byte)block.Length); gif.Write(block); }
            gif.WriteByte(0);
        }
        gif.WriteByte(0x3B);
        return gif.ToArray();
    }
}
