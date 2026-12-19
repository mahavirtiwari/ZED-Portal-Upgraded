using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SkiaSharp;
using Zed.Core.Mobile;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-19 (security review M-12): a small upload that declares a huge picture is refused from its header, before any
/// decode; a large JPEG is decoded scaled down.
/// </summary>
public sealed class ImageLimitsTests
{
    /// <summary>A valid PNG header for <paramref name="width"/> x <paramref name="height"/> with a tiny (truncated) image body.</summary>
    private static byte[] PngBomb(int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB
        Chunk(ms, "IHDR", ihdr);
        using (var z = new MemoryStream())
        {
            using (var deflate = new ZLibStream(z, CompressionLevel.SmallestSize, leaveOpen: true))
                deflate.Write(new byte[64 * 1024]);
            Chunk(ms, "IDAT", z.ToArray());
        }
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(typed);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        s.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    private static byte[] Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    [Fact]
    public void A_picture_declaring_more_pixels_than_the_limit_is_not_decoded()
    {
        var bomb = PngBomb(30_000, 30_000); // 900 million pixels, about 3.6 GB decoded
        Assert.True(bomb.Length < 10_000);
        Assert.Equal((30_000, 30_000, false), ImageLimits.Header(bomb));
        Assert.Null(EvidenceImages.ToAppJpeg(bomb));
        Assert.Null(EvidenceImages.ImagesToPdf([bomb]));
        Assert.Null(FacePhotos.Normalise(bomb));
        using var matcher = new Zed.Core.Faces.OpenCvFaceMatcher(Zed.Core.Faces.OpenCvFaceMatcher.DefaultFolder,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Faces.OpenCvFaceMatcher>.Instance);
        Assert.Equal(Zed.Core.Faces.FaceStatus.Error, matcher.Feature(bomb).Problem);
    }

    [Fact]
    public void A_large_jpeg_is_decoded_scaled_down()
    {
        var photo = Jpeg(4000, 3000);
        using (var codec = SKCodec.Create(SKData.CreateCopy(photo)))
            Assert.Equal((2000, 1500), (ImageLimits.DecodeInfo(codec, EvidenceImages.PhotoMaxSide)!.Value.Width, ImageLimits.DecodeInfo(codec, EvidenceImages.PhotoMaxSide)!.Value.Height));
        var stored = EvidenceImages.ToAppJpeg(photo)!;
        Assert.Equal((1080, 810, true), ImageLimits.Header(stored));
        Assert.NotNull(FacePhotos.Normalise(photo));
    }
}
