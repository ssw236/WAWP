using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace WAWP.Helpers;

// Only map backgrounds are converted. The original agent, rank and weapon icons stay transparent.
public static class MapImages
{
    private static string Folder => Path.Combine(Constants.LocalAppDataPath, "ValAPI", "mapsimg");
    private static string PathFor(Guid id) => Path.Combine(Folder, $"{id}.webp");

    private static SKCodec Open(string path)
    {
        if (!File.Exists(path)) return null;
        return SKCodec.Create(path);
    }

    private static bool FullHd(SKCodec codec) =>
        codec is { EncodedFormat: SKEncodedImageFormat.Webp, Info: { Width: 1920, Height: 1080 } };

    public static bool Available(string path)
    {
        try
        {
            using var codec = Open(path);
            return FullHd(codec);
        }
        catch (IOException) { return false; }
    }

    // PNG sources sometimes reverse the wide and tall names. Never promote the tiny strip.
    public static bool Store(Guid id, byte[] first, byte[] second)
    {
        using var a = first == null ? null : SKCodec.Create(new MemoryStream(first, false));
        using var b = second == null ? null : SKCodec.Create(new MemoryStream(second, false));
        static bool Suitable(SKCodec candidate) => candidate != null &&
            candidate.Info.Width is >= 1920 and <= 4096 && candidate.Info.Height is >= 1080 and <= 2304 &&
            candidate.Info.Width * 9 == candidate.Info.Height * 16;
        var codec = Suitable(a) ? a : Suitable(b) ? b : null;
        if (codec == null) return false;
        using var original = Decode(codec, codec.Info.Width, codec.Info.Height);
        using var reduced = original.Width == 1920 ? null : original.Resize(
            new SKImageInfo(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.High);
        var bitmap = reduced ?? original;
        if (bitmap.Width != 1920) return false;
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Webp, 90);
        if (encoded == null) return false;
        Directory.CreateDirectory(Folder);
        var path = PathFor(id);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(temp)) encoded.SaveTo(file);
            using (var check = Open(temp))
            {
                if (!FullHd(check)) return false;
                using var verified = Decode(check, 1920, 1080);
            }
            File.Move(temp, path, true);
            return true;
        }
        finally { File.Delete(temp); }
    }

    // Migrate only the app's own GUID-named downloads, one at a time. Never discard
    // an old pair on a decode, verification or write failure.
    public static void Migrate()
    {
        var folders = new[] { Folder, ValApi.TallMapsFolder };
        var files = folders.Where(Directory.Exists).SelectMany(f => Directory.GetFiles(f, "*.png"))
            .Where(p => Guid.TryParseExact(Path.GetFileNameWithoutExtension(p), "D", out _))
            .GroupBy(p => Guid.Parse(Path.GetFileNameWithoutExtension(p)));
        foreach (var pair in files)
        {
            try
            {
                var sources = pair.Select(File.ReadAllBytes).ToArray();
                if (!Store(pair.Key, sources[0], sources.ElementAtOrDefault(1))) continue;
                foreach (var file in pair) File.Delete(file);
            }
            catch (Exception ex) { Constants.Log?.Warning("Map conversion skipped: {Reason}", ex.Message); }
        }
    }

    private static SKBitmap Decode(SKCodec codec, int width, int height)
    {
        var pixels = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (codec.GetPixels(pixels.Info, pixels.GetPixels()) == SKCodecResult.Success) return pixels;
        pixels.Dispose();
        throw new InvalidDataException("Could not decode map art.");
    }

    // Decode WebP at the requested scale. Copy only the visible centre crop into WPF.
    public static BitmapSource Read(Uri uri, int width, int height)
    {
        if (uri is not { IsAbsoluteUri: true, IsFile: true } || width <= 0 || height <= 0) return null;
        var path = uri.LocalPath;
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id) && File.Exists(PathFor(id)))
            path = PathFor(id);
        using var codec = Open(path);
        if (codec == null) return null;
        var info = codec.Info;
        if (info.Width is <= 0 or > 4096 || info.Height is <= 0 or > 2304) return null;
        var scale = Math.Min(1, Math.Max((double)width / info.Width, (double)height / info.Height));
        var size = codec.GetScaledDimensions((float)scale);
        using var source = Decode(codec, size.Width, size.Height);
        // Maintain uniform-to-fill proportions even for a narrow banner.
        var cropWidth = Math.Clamp((int)Math.Round(size.Height * (double)width / height), 1, size.Width);
        var cropHeight = Math.Clamp((int)Math.Round(size.Width * (double)height / width), 1, size.Height);
        using var crop = new SKBitmap();
        if (!source.ExtractSubset(crop, SKRectI.Create((size.Width - cropWidth) / 2,
                (size.Height - cropHeight) / 2, cropWidth, cropHeight))) return null;
        using var scaled = cropWidth > width || cropHeight > height
            ? crop.Resize(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.Medium)
            : null;
        var image = scaled ?? crop;
        var frame = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Pbgra32, null,
            image.GetPixels(), (image.Height - 1) * image.RowBytes + image.Width * 4, image.RowBytes);
        frame.Freeze();
        return frame;
    }
}
