using System.Text.Json;
using QRCoder;
using SkiaSharp;

namespace Zed.Core.Certificates;

/// <summary>
/// One field position from the legacy Utils/*Certification.json layout files
/// (pixel coordinates on a 300 dpi template image, font size in points).
/// </summary>
public sealed class CertificateField
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Font { get; set; }
    public string Color { get; set; } = "#000000";
    public float? Width { get; set; }
    public float? Height { get; set; }
    /// <summary>V4, boxed texts: at most this many lines; the font gets smaller (to <see cref="MinFont"/>) until it fits.</summary>
    public int? MaxLines { get; set; }
    /// <summary>V4: the smallest font size (points) <see cref="MaxLines"/> may shrink to.</summary>
    public float? MinFont { get; set; }
    /// <summary>
    /// V4, QR fields: the legacy encoder's QRCodeScale (3 when not given). As in the old sites the QR is drawn at
    /// 300/96 of it (see <see cref="CertificateComposer.QrModulePixels"/>).
    /// </summary>
    public float? Module { get; set; }
    /// <summary>V4: the font family when not Arial (a word set into the artwork's own text, e.g. "Times New Roman").</summary>
    public string? Family { get; set; }
    /// <summary>
    /// 2026-12-03 (the new certificate design's 21 mm QR boxes), QR fields: the side of the square (template pixels) the QR is
    /// fitted into, its version as small as the content allows; without it the QR is the legacy size (<see cref="Module"/>).
    /// </summary>
    public float? Size { get; set; }
    /// <summary>
    /// 2026-12-17, boxed texts: the distance between two lines as a multiple of the font size (the artwork's CSS line-height,
    /// e.g. 1.25); the font's own line spacing when not given.
    /// </summary>
    public float? LineHeight { get; set; }
}

/// <summary>2026-12-03: a QR code besides the verification one (the new design's "ZED Benefits"), at its layout field.</summary>
public sealed record CertificateQr(string Field, string Content);

/// <summary>A boxed text as drawn: its lines and the font size used (points).</summary>
public sealed record CertificateTextLayout(IReadOnlyList<string> Lines, float FontPoints);

public enum TextAnchor
{
    /// <summary>X is the horizontal centre, Y the top of the text (GDI+ StringAlignment.Center).</summary>
    TopCenter,
    /// <summary>Text wrapped inside the Width x Height box, centred and bottom aligned.</summary>
    BoxBottomCenter,
    /// <summary>X is the left edge, Y the top of the text (GDI+ DrawString at a point without a StringFormat).</summary>
    TopLeft,
    /// <summary>Text wrapped inside the Width x Height box, centred and top aligned (GDI+ RectangleF with StringAlignment.Center).</summary>
    BoxTopCenter,
}

/// <param name="Lead">2026-12-17, boxed texts: bold words before the value, on its first line (the new design's footer
/// "<b>Surveillance:</b> This certificate is valid ..."), in the field's font family.</param>
public sealed record CertificateText(string Field, string? Value, bool Bold = false, TextAnchor Anchor = TextAnchor.TopCenter, string? Lead = null);

public sealed record CertificateRequest(
    string TemplateImagePath,
    IReadOnlyDictionary<string, CertificateField> Layout,
    IReadOnlyList<CertificateText> Texts,
    string? QrField = null,
    string? QrContent = null,
    // Embed only the glyphs the texts use (Zed.Core.Documents.FontSubsetter): a few KB instead of ~1 MB of Arial.
    bool SubsetFonts = false,
    IReadOnlyList<CertificateImage>? Images = null,
    IReadOnlyList<CertificateQr>? MoreQrs = null);

/// <summary>
/// A picture drawn over the template (template pixels): fitted into the square of side <paramref name="Size"/> centred
/// on (<paramref name="CenterX"/>, <paramref name="CenterY"/>), on a white disc of radius <paramref name="ClearRadius"/>
/// when one is given (to cover the badge of the artwork). Used for a level's logo uploaded by the Admin.
/// </summary>
public sealed record CertificateImage(byte[] Data, float CenterX, float CenterY, float Size, float? ClearRadius = null);

/// <summary>
/// Cross-platform replacement for the System.Drawing + iTextSharp certificate code.
/// The template image is embedded unchanged and the text is drawn as vector text on an A4 page,
/// so the PDF is smaller and sharper than the old rasterised version.
/// </summary>
public static class CertificateComposer
{
    private const float TemplateDpi = 300f;
    private const float A4WidthPt = 595f, A4HeightPt = 842f;
    private const string FontFamily = "Arial";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyDictionary<string, CertificateField> LoadLayout(string jsonPath) =>
        JsonSerializer.Deserialize<Dictionary<string, CertificateField>>(File.ReadAllText(jsonPath), JsonOptions)
        ?? throw new InvalidDataException($"Certificate layout {jsonPath} is empty.");

    public static byte[] RenderPdf(CertificateRequest request)
    {
        using var template = SKImage.FromEncodedData(request.TemplateImagePath)
            ?? throw new FileNotFoundException("Certificate template not found or unreadable.", request.TemplateImagePath);

        using var output = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(output))
        {
            var canvas = doc.BeginPage(A4WidthPt, A4HeightPt);
            canvas.Scale(Math.Min(A4WidthPt / template.Width, A4HeightPt / template.Height));
            Draw(canvas, template, request, request.SubsetFonts);
            doc.EndPage();
            doc.Close();
        }
        return output.ToArray();
    }

    /// <summary>
    /// 2026-12-02 (Administration → Certification Levels, certificate designs): the same drawing as <see cref="RenderPdf"/> as a
    /// PNG picture of <paramref name="width"/> pixels across (the Admin's preview of a design with sample texts).
    /// </summary>
    public static byte[] RenderPng(CertificateRequest request, int width = 1241)
    {
        using var template = SKImage.FromEncodedData(request.TemplateImagePath)
            ?? throw new FileNotFoundException("Certificate template not found or unreadable.", request.TemplateImagePath);
        var scale = Math.Clamp(width, 100, template.Width) / (float)template.Width;
        using var surface = SKSurface.Create(new SKImageInfo((int)Math.Round(template.Width * scale), (int)Math.Round(template.Height * scale)))
            ?? throw new InvalidOperationException("The certificate preview could not be drawn.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale(scale);
        Draw(canvas, template, request, subset: false);
        canvas.Flush();
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>The template, the pictures, the texts and the QR, in template pixels.</summary>
    private static void Draw(SKCanvas canvas, SKImage template, CertificateRequest request, bool subset)
    {
        canvas.DrawImage(template, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        foreach (var image in request.Images ?? []) DrawImage(canvas, image);

        var characters = request.Texts.SelectMany(t => (t.Value ?? "") + (t.Lead ?? "")).ToList();
        using var regular = Typeface(FontFamily, bold: false, subset, characters);
        using var bold = Typeface(FontFamily, bold: true, subset, characters);
        var others = new Dictionary<(string, bool), SKTypeface>();
        try
        {
            foreach (var text in request.Texts)
            {
                if (string.IsNullOrEmpty(text.Value) || !request.Layout.TryGetValue(text.Field, out var field)) continue;
                SKTypeface Face(bool isBold)
                {
                    if (field.Family is not { Length: > 0 } family || family == FontFamily) return isBold ? bold : regular;
                    if (!others.TryGetValue((family, isBold), out var face))
                        others[(family, isBold)] = face = Typeface(family, isBold, subset, characters);
                    return face;
                }
                if (text.Lead is { Length: > 0 } && field.Width is > 0) DrawLeadText(canvas, text, field, Face(text.Bold), Face(true));
                else DrawText(canvas, text, field, Face(text.Bold));
            }
        }
        finally
        {
            foreach (var t in others.Values) t.Dispose();
        }

        if (request.QrField is not null && !string.IsNullOrEmpty(request.QrContent) &&
            request.Layout.TryGetValue(request.QrField, out var qr))
            DrawQr(canvas, request.QrContent, qr);
        foreach (var more in request.MoreQrs ?? [])
            if (!string.IsNullOrEmpty(more.Content) && request.Layout.TryGetValue(more.Field, out var field))
                DrawQr(canvas, more.Content, field);
    }

    private static void DrawQr(SKCanvas canvas, string content, CertificateField field)
    {
        if (field.Size is > 0) DrawFittedQr(canvas, content, field.X, field.Y, field.Size.Value);
        else DrawQr(canvas, content, field.X, field.Y, field.Module);
    }

    /// <summary>
    /// 2026-12-03: error correction M on a white square of <paramref name="size"/> pixels, the modules filling it (no quiet zone:
    /// the square's white is the artwork's box), the version the content needs.
    /// </summary>
    private static void DrawFittedQr(SKCanvas canvas, string content, float x, float y, float size)
    {
        const int quietZone = 4;
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = false };
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        var matrix = data.ModuleMatrix;
        var modules = matrix.Count - 2 * quietZone;
        var moduleSize = size / modules;
        canvas.DrawRect(x, y, size, size, white);
        // One path for the dark modules: PDF viewers draw no hairline seams between neighbouring modules of a fractional size.
        using var path = new SKPath();
        for (var row = quietZone; row < matrix.Count - quietZone; row++)
            for (var col = quietZone; col < matrix[row].Length - quietZone; col++)
                if (matrix[row][col])
                    path.AddRect(SKRect.Create(x + (col - quietZone) * moduleSize, y + (row - quietZone) * moduleSize, moduleSize, moduleSize));
        path.FillType = SKPathFillType.Winding;
        canvas.DrawPath(path, paint);
    }

    private static void DrawImage(SKCanvas canvas, CertificateImage image)
    {
        using var picture = SKImage.FromEncodedData(image.Data);
        if (picture is null) return;
        if (image.ClearRadius is { } r)
        {
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawCircle(image.CenterX, image.CenterY, r, white);
        }
        var scale = image.Size / Math.Max(picture.Width, picture.Height);
        var w = picture.Width * scale;
        var h = picture.Height * scale;
        canvas.DrawImage(picture, SKRect.Create(image.CenterX - w / 2, image.CenterY - h / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear));
    }

    private static SKTypeface Typeface(string family, bool bold, bool subset, IEnumerable<char> characters)
    {
        var typeface = SKTypeface.FromFamilyName(family, bold ? SKFontStyle.Bold : SKFontStyle.Normal);
        if (!subset) return typeface;
        var small = Documents.FontSubsetter.Subset(typeface, characters);
        if (!ReferenceEquals(small, typeface)) typeface.Dispose();
        return small;
    }

    /// <summary>
    /// The lines of a boxed text and its font size: wrapped to the box width; with <see cref="CertificateField.MaxLines"/>,
    /// the font shrinks by half points (not below <see cref="CertificateField.MinFont"/>) until the text fits in that many
    /// lines. The portal pages use it to break a text where the PDF does.
    /// </summary>
    public static CertificateTextLayout Fit(string value, CertificateField field, bool bold)
    {
        using var typeface = SKTypeface.FromFamilyName(FontFamily, bold ? SKFontStyle.Bold : SKFontStyle.Normal);
        var (lines, points) = Fit(value, field, typeface);
        return new CertificateTextLayout(lines, points);
    }

    private static (List<string> Lines, float Points) Fit(string value, CertificateField field, SKTypeface typeface)
    {
        var points = field.Font;
        if (field.Width is not > 0) return ([value], points);
        while (true)
        {
            using var font = new SKFont(typeface, points * TemplateDpi / 72f);
            var lines = Wrap(value, font, field.Width.Value);
            if (field.MaxLines is not { } max || lines.Count <= max || points - 0.5f < (field.MinFont ?? field.Font)) return (lines, points);
            points -= 0.5f;
        }
    }

    private static void DrawText(SKCanvas canvas, CertificateText text, CertificateField field, SKTypeface typeface)
    {
        var boxed = text.Anchor is TextAnchor.BoxBottomCenter or TextAnchor.BoxTopCenter && field.Width is > 0;
        var (fitted, points) = boxed ? Fit(text.Value!, field, typeface) : ([text.Value!], field.Font);
        using var font = new SKFont(typeface, points * TemplateDpi / 72f);
        using var paint = new SKPaint { Color = SKColor.Parse(field.Color), IsAntialias = true };
        var ascent = -font.Metrics.Ascent;
        var lineHeight = LineSpacing(font, field);

        if (boxed)
        {
            var lines = fitted;
            var boxBottom = field.Y + (field.Height ?? lineHeight * lines.Count);
            var top = text.Anchor == TextAnchor.BoxTopCenter ? field.Y : boxBottom - lineHeight * lines.Count;
            var centre = field.X + field.Width!.Value / 2;
            for (var i = 0; i < lines.Count; i++)
                canvas.DrawText(lines[i], centre, top + ascent + i * lineHeight, SKTextAlign.Center, font, paint);
            return;
        }

        canvas.DrawText(text.Value!, field.X, field.Y + ascent,
            text.Anchor == TextAnchor.TopLeft ? SKTextAlign.Left : SKTextAlign.Center, font, paint);
    }

    private static float LineSpacing(SKFont font, CertificateField field) => field.LineHeight is > 0 ? font.Size * field.LineHeight.Value : font.Spacing;

    /// <summary>
    /// A boxed text whose first words (<see cref="CertificateText.Lead"/>) are bold: wrapped word by word with each word's own
    /// font, the lines centred in the box as <see cref="DrawText"/> does (top or bottom aligned), shrunk to
    /// <see cref="CertificateField.MaxLines"/> the same way.
    /// </summary>
    private static void DrawLeadText(SKCanvas canvas, CertificateText text, CertificateField field, SKTypeface typeface, SKTypeface leadTypeface)
    {
        var words = text.Lead!.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => (Word: w, Lead: true))
            .Concat((text.Value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => (Word: w, Lead: false))).ToList();
        var points = field.Font;
        while (true)
        {
            using var font = new SKFont(typeface, points * TemplateDpi / 72f);
            using var leadFont = new SKFont(leadTypeface, points * TemplateDpi / 72f);
            var lines = WrapWords(words, font, leadFont, field.Width!.Value);
            if (field.MaxLines is { } max && lines.Count > max && points - 0.5f >= (field.MinFont ?? field.Font))
            {
                points -= 0.5f;
                continue;
            }
            using var paint = new SKPaint { Color = SKColor.Parse(field.Color), IsAntialias = true };
            var ascent = -font.Metrics.Ascent;
            var lineHeight = LineSpacing(font, field);
            var boxBottom = field.Y + (field.Height ?? lineHeight * lines.Count);
            var top = text.Anchor == TextAnchor.BoxBottomCenter ? boxBottom - lineHeight * lines.Count : field.Y;
            var centre = field.X + field.Width!.Value / 2;
            var space = font.MeasureText(" ");
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var width = line.Sum(w => (w.Lead ? leadFont : font).MeasureText(w.Word)) + space * (line.Count - 1);
                var x = centre - width / 2;
                foreach (var (word, lead) in line)
                {
                    var f = lead ? leadFont : font;
                    canvas.DrawText(word, x, top + ascent + i * lineHeight, SKTextAlign.Left, f, paint);
                    x += f.MeasureText(word) + space;
                }
            }
            return;
        }
    }

    private static List<List<(string Word, bool Lead)>> WrapWords(List<(string Word, bool Lead)> words, SKFont font, SKFont leadFont, float maxWidth)
    {
        var lines = new List<List<(string Word, bool Lead)>>();
        var current = new List<(string Word, bool Lead)>();
        float width = 0, space = font.MeasureText(" ");
        foreach (var w in words)
        {
            var wordWidth = (w.Lead ? leadFont : font).MeasureText(w.Word);
            var candidate = current.Count == 0 ? wordWidth : width + space + wordWidth;
            if (current.Count > 0 && candidate > maxWidth)
            {
                lines.Add(current);
                current = [w];
                width = wordWidth;
            }
            else
            {
                current.Add(w);
                width = candidate;
            }
        }
        if (current.Count > 0) lines.Add(current);
        return lines;
    }

    private static List<string> Wrap(string value, SKFont font, float maxWidth)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && font.MeasureText(candidate) > maxWidth)
            {
                lines.Add(current);
                current = word;
            }
            else current = candidate;
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    /// <summary>
    /// The old sites' QR (ThoughtWorks QRCodeEncoder: version 4, error correction M, byte mode, QRCodeScale 3) was a
    /// 96 dpi bitmap of (33 x scale + 1) px, white, without a quiet zone, which Graphics.DrawImage(image, PointF) drew at
    /// its physical size on the 300 dpi artwork: 300/96 larger, about 312 px (2026-11-21, measured on the old portal's
    /// certificates: 308 px of modules). This is that size: template pixels per module.
    /// </summary>
    public static float QrModulePixels(float? scale) => (scale ?? LegacyQrScale) * LegacyDpiRatio;

    /// <summary>The side of the white square the QR sits on (the legacy bitmap's 33 x scale + 1 px, at 300/96).</summary>
    public static float QrSidePixels(float? scale) => (QrModules * (scale ?? LegacyQrScale) + 1) * LegacyDpiRatio;

    private const float LegacyQrScale = 3, LegacyDpiRatio = 300f / 96f;
    /// <summary>Modules of a version 4 QR code.</summary>
    public const int QrModules = 33;

    /// <summary>Version 4, error correction M, at (x, y) on a white square, as the old sites drew it (see <see cref="QrModulePixels"/>).</summary>
    private static void DrawQr(SKCanvas canvas, string content, float x, float y, float? scale)
    {
        const int quietZone = 4;
        using var generator = new QRCodeGenerator();
        QRCodeData data;
        try
        {
            data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M, requestedVersion: 4);
        }
        catch (QRCoder.Exceptions.DataTooLongException)
        {
            // 2026-12-19 (security review L-02): a longer verification address (12-character codes on a long site name) than
            // version 4 holds: the version it needs, fitted in the same white square.
            DrawFittedQr(canvas, content, x, y, QrSidePixels(scale));
            return;
        }
        using var _ = data;
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = false };
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        var moduleSize = QrModulePixels(scale);
        var side = QrSidePixels(scale);
        canvas.DrawRect(x, y, side, side, white);
        var matrix = data.ModuleMatrix;
        for (var row = quietZone; row < matrix.Count - quietZone; row++)
            for (var col = quietZone; col < matrix[row].Length - quietZone; col++)
                if (matrix[row][col])
                    canvas.DrawRect(x + (col - quietZone) * moduleSize, y + (row - quietZone) * moduleSize,
                        moduleSize, moduleSize, paint);
    }
}
