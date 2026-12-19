using SkiaSharp;

namespace Zed.Core.Mobile;

/// <summary>
/// 2026-12-19 (security review M-12): the size of an uploaded image is read from its header before it is decoded. A small file
/// can declare a huge picture (a "decompression bomb": a few hundred kB of PNG that decodes to gigabytes), which stopped the
/// server's memory. Pictures past <see cref="MaxPixels"/> are refused unless the format decodes scaled down (JPEG at 1/2, 1/4,
/// 1/8), in which case they are decoded at the scaled size, so phone photos of any camera still work.
/// </summary>
public static class ImageLimits
{
    /// <summary>Setting <c>Images:MaxPixels</c> (every host); default 40 million pixels (about 160 MB decoded).</summary>
    public const string Setting = "Images:MaxPixels";

    public const long DefaultMaxPixels = 40_000_000;

    /// <summary>Most pixels decoded for one image; set at start-up from <see cref="Setting"/> (values below 1 million are ignored).</summary>
    public static long MaxPixels { get; set; } = DefaultMaxPixels;

    public static void Configure(string? value)
    {
        if (long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var max)
            && max >= 1_000_000)
            MaxPixels = max;
    }

    /// <summary>Width and height from the header (no decode), or null when Skia cannot read it.</summary>
    public static (int Width, int Height, bool Jpeg)? Header(byte[] bytes)
    {
        if (bytes is not { Length: > 0 }) return null;
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        return codec is null ? null : (codec.Info.Width, codec.Info.Height, codec.EncodedFormat == SKEncodedImageFormat.Jpeg);
    }

    public static long Pixels(int width, int height) => (long)Math.Max(0, width) * Math.Max(0, height);

    /// <summary>
    /// The size <paramref name="codec"/> decodes to for a picture wanted at least <paramref name="wantedMaxSide"/> pixels on its
    /// longest side: the smallest scale the codec decodes natively (JPEG 1/8, 1/4, 1/2; other formats full size only) that is
    /// still that big, or null when that size is past <see cref="MaxPixels"/>.
    /// </summary>
    public static SKImageInfo? DecodeInfo(SKCodec codec, int wantedMaxSide)
    {
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0) return null;
        var size = new SKSizeI(info.Width, info.Height);
        foreach (var f in new[] { 0.125f, 0.25f, 0.5f })
        {
            var s = codec.GetScaledDimensions(f);
            if (s.Width > 0 && s.Height > 0 && s.Width < info.Width && Math.Max(s.Width, s.Height) >= wantedMaxSide)
            {
                size = s;
                break;
            }
        }
        return Pixels(size.Width, size.Height) > MaxPixels ? null : info.WithSize(size.Width, size.Height);
    }
}
