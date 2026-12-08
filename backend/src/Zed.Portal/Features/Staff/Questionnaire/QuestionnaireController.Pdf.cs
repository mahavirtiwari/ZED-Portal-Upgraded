using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using SkiaSharp;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;

namespace Zed.Portal.Features.Staff.Questionnaire;

/// <summary>
/// 2026-12-03 (the product owner: "generate one designed PDF with the content in questionnaire section parameters requirement
/// purpose benefits evidence and action items"): the Certification Requirements PDF drawn from a level's questionnaire, for a
/// NIC sector (the parameters limited to other sectors left out) or for every sector. A cover page, then each parameter in the
/// order of its number on screen ("Shown as", migration 0126) with its requirements: the requirement, its purpose and
/// benefits, and a table of its checkpoints with the evidence to keep ready (mandatory ones marked) and the action items when
/// a checkpoint is not met. Disabled parameters are left out. Nothing is stored: drawn on each request. The Admin downloads it
/// from Masters → Parameters; the ZED MSME app gets it from "Open PDF" when no uploaded PDF matches the unit
/// (<see cref="Zed.Core.Content.RequirementPdfs"/>).
/// </summary>
public sealed partial class QuestionnaireController
{
    public const string PdfTitle = "Certification Requirements";

    [HttpGet(LevelBase + "pdf")]
    public async Task<ActionResult> RequirementsPdf(string sectionType, string? sector, CancellationToken ct)
    {
        var nic = Zed.Core.Forms.AppFormUnit.SectorOf(sector);
        if (!string.IsNullOrWhiteSpace(sector) && nic is null) return this.Problem400("Please choose a valid NIC sector.");
        return await DesignedPdfAsync(sectionType, nic, ct) is { } pdf ? File(pdf.Bytes, "application/pdf", pdf.FileName) : NotFound();
    }

    internal sealed record PdfParameter(string Code, string Number, string Name, string? Description, IReadOnlyList<Requirement> Requirements);

    /// <summary>The level's designed PDF for a NIC sector (null = every sector); null for an unknown level.</summary>
    internal async Task<(string FileName, byte[] Bytes)?> DesignedPdfAsync(string sectionType, string? nicSector, CancellationToken ct)
    {
        var level = await Zed.Portal.Features.CertLevels.CertificationLevels.FindAsync(db, sectionType, log, ct,
            HttpContext is { } http && Masters.StaffMastersController.LevelsFromMain(http));
        if (level is null) return null;
        var rows = (await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTIONS", new { SectionType = level.Code }, ct))[0];
        var parameters = new List<PdfParameter>();
        foreach (var r in rows)
        {
            var code = r.Text("SectionCode").Trim();
            if (code.Length == 0 || Bit(r, "IsDisabled") || parameters.Any(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase))) continue;
            var sectors = r.Text("NicSectors").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (nicSector is not null && sectors.Length > 0 && !sectors.Contains(nicSector, StringComparer.Ordinal)) continue;
            var section = new Section(level.Code, code, r.Text("SectionName"));
            parameters.Add(new PdfParameter(code, Zed.Core.Assessment.ParameterNumbers.Valid(r.Text("ShownAs")) ?? code, section.Name.Trim(),
                r.Text("iButton").Trim() is { Length: > 0 } d ? d : null,
                // 2026-12-09: a disabled requirement is not asked of new applications, so it is not in their PDF either.
                (await FullAsync(section, ct)).Where(q => !q.IsDisabled).ToList()));
        }
        parameters = parameters.OrderBy(p => Order(p.Number)).ThenBy(p => Order(p.Code)).ThenBy(p => p.Code, StringComparer.OrdinalIgnoreCase).ToList();
        var sectorLabel = nicSector is null ? "All NIC sectors" : $"NIC sector {nicSector}" + (await SectorNameAsync(nicSector, ct) is { } n ? $" - {n}" : "");
        var bytes = DrawRequirementsPdf(level.Name, sectorLabel, parameters, DateTime.Now);
        var file = $"certification-requirements-{level.Code.ToLowerInvariant()}{(nicSector is null ? "" : "-nic-" + nicSector)}.pdf";
        return (file, bytes);
    }

    private async Task<string?> SectorNameAsync(string code, CancellationToken ct)
    {
        try
        {
            return (await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct))[0]
                .FirstOrDefault(r => r.Text("SectorCode").Trim() == code)?.Text("SectorName").Trim() is { Length: > 0 } name ? name : null;
        }
        catch (System.Data.Common.DbException)
        {
            return null;
        }
    }

    private static readonly SKColor PdfTeal = ReportPdf.Teal;
    private static readonly SKColor PdfDark = new(0x1F, 0x5F, 0x66);
    private static readonly SKColor PdfMuted = new(0x5F, 0x6F, 0x70);
    private static readonly SKColor PdfTint = new(0xE8, 0xF4, 0xF5);

    /// <summary>Draws the PDF (A4, SkiaSharp vector text).</summary>
    internal static byte[] DrawRequirementsPdf(string levelName, string sectorLabel, IReadOnlyList<PdfParameter> parameters, DateTime generated)
    {
        var footer = $"{LevelRegistry.ZedTitle(levelName)} - {PdfTitle}";
        var texts = new List<string> { levelName, sectorLabel, footer, "•–—’‘“”…" };
        foreach (var p in parameters)
        {
            texts.Add(p.Name);
            texts.Add(p.Description ?? "");
            foreach (var r in p.Requirements)
            {
                texts.AddRange([r.RequirementName ?? "", r.Purpose ?? "", r.Benefits ?? ""]);
                foreach (var pt in r.Points)
                {
                    texts.Add(pt.Name);
                    texts.AddRange(pt.Bullets.Select(b => b.Name));
                    texts.AddRange(pt.Actions ?? []);
                }
                texts.AddRange(r.MandatoryEvidences.Concat(r.OptionalEvidences).Select(e => e.EvidenceName));
            }
        }
        using var pdf = new ReportPdf(footer, null, texts.SelectMany(t => t));
        Cover(pdf, levelName, sectorLabel, parameters, generated);

        pdf.NewPage();
        foreach (var p in parameters)
        {
            ParameterBand(pdf, p.Number, p.Name);
            if (p.Description is { } description) pdf.Paragraph(description, 9, italic: true, color: PdfMuted);
            var requirements = p.Requirements.OrderBy(r => Order(Trim(r.RequirementCode))).ToList();
            if (requirements.Count == 0) pdf.Paragraph("No requirements yet.", 9, italic: true, color: PdfMuted);
            foreach (var r in requirements) RequirementBlock(pdf, p.Number, r);
            pdf.Space(6);
        }
        return pdf.Finish();
    }

    private static void Cover(ReportPdf pdf, string levelName, string sectorLabel, IReadOnlyList<PdfParameter> parameters, DateTime generated)
    {
        var canvas = pdf.BarePage();
        const float w = ReportPdf.PageWidth, m = ReportPdf.Margin;
        using (var band = ReportPdf.Paint(PdfTeal)) canvas.DrawRect(SKRect.Create(0, 0, w, 300), band);
        using (var dark = ReportPdf.Paint(PdfDark)) canvas.DrawRect(SKRect.Create(0, 300, w, 8), dark);
        using var white = ReportPdf.Paint(SKColors.White);
        using (var small = pdf.Font(11, bold: true)) canvas.DrawText("ZED CERTIFICATION SCHEME", m, 90, SKTextAlign.Left, small, white);
        using (var big = pdf.Font(30, bold: true)) canvas.DrawText(PdfTitle, m, 140, SKTextAlign.Left, big, white);
        using (var levelFont = pdf.Font(22)) canvas.DrawText(levelName, m, 180, SKTextAlign.Left, levelFont, white);
        using (var note = pdf.Font(11))
            foreach (var (line, i) in ReportPdf.Wrap(sectorLabel, note, w - 2 * m).Take(2).Select((l, i) => (l, i)))
                canvas.DrawText(line, m, 220 + i * 16, SKTextAlign.Left, note, white);

        var requirements = parameters.Sum(p => p.Requirements.Count);
        var checkpoints = parameters.Sum(p => p.Requirements.Sum(r => r.Points.Count));
        var y = 350f;
        using var ink = ReportPdf.Paint(ReportPdf.Ink);
        using var muted = ReportPdf.Paint(PdfMuted);
        using var tint = ReportPdf.Paint(PdfTint);
        using var valueFont = pdf.Font(20, bold: true);
        using var labelFont = pdf.Font(9);
        var boxW = (w - 2 * m - 20) / 3;
        foreach (var (value, label, i) in new[] { (parameters.Count, "Parameters", 0), (requirements, "Requirements", 1), (checkpoints, "Checkpoints", 2) })
        {
            var x = m + i * (boxW + 10);
            canvas.DrawRoundRect(SKRect.Create(x, y, boxW, 64), 6, 6, tint);
            canvas.DrawText(value.ToString(CultureInfo.InvariantCulture), x + 14, y + 32, SKTextAlign.Left, valueFont, ink);
            canvas.DrawText(label, x + 14, y + 50, SKTextAlign.Left, labelFont, muted);
        }

        pdf.Space(y + 90 - pdf.Y);
        pdf.Paragraph("How to read this document", 12, bold: true, color: PdfDark);
        pdf.Paragraph("Each parameter lists its requirements. For every requirement you will find its purpose and benefits, the " +
            "checkpoints the assessor looks at, the evidence to keep ready for each checkpoint (mandatory evidence is marked) and the " +
            "action items to take when a checkpoint is not met yet.", 9.5f);
        pdf.Space(6);
        pdf.Paragraph("Parameters", 12, bold: true, color: PdfDark);
        foreach (var p in parameters)
            pdf.Paragraph($"{p.Number}.  {p.Name}  ({p.Requirements.Count} requirement{(p.Requirements.Count == 1 ? "" : "s")})", 9.5f, indent: 12, bullet: "•");
        pdf.Space(8);
        pdf.Paragraph($"Generated on {generated.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)} from the {levelName} questionnaire.", 8.5f,
            italic: true, color: PdfMuted);
    }

    private static void ParameterBand(ReportPdf pdf, string number, string name)
    {
        using var font = pdf.Font(12, bold: true);
        var lines = ReportPdf.Wrap($"{number}.  {name}", font, pdf.ContentWidth - 20);
        var h = 12 + lines.Count * font.Spacing;
        pdf.Ensure(h + 80);
        using (var band = ReportPdf.Paint(PdfTeal)) pdf.Canvas.DrawRoundRect(SKRect.Create(ReportPdf.Margin, pdf.Y, pdf.ContentWidth, h), 4, 4, band);
        using var white = ReportPdf.Paint(SKColors.White);
        for (var i = 0; i < lines.Count; i++)
            pdf.Canvas.DrawText(lines[i], ReportPdf.Margin + 10, pdf.Y + 6 + font.Size + i * font.Spacing, SKTextAlign.Left, font, white);
        pdf.Space(h + 8);
    }

    private static void RequirementBlock(ReportPdf pdf, string parameterNumber, Requirement r)
    {
        var code = Trim(r.RequirementCode);
        pdf.Ensure(90);
        pdf.Paragraph($"{parameterNumber}.{code}  {r.RequirementName ?? "Requirement " + parameterNumber + "." + code}", 10.5f, bold: true, color: PdfDark);
        if (r.Purpose is { Length: > 0 } purpose) Labelled(pdf, "Purpose", purpose);
        if (r.Benefits is { Length: > 0 } benefits) Labelled(pdf, "Benefits", benefits);

        var table = new TableSpec(0.5f, 3.1f, 2.7f, 2.7f)
        {
            Header = [Cell.Of("#"), Cell.Of("Checkpoint"), Cell.Of("Evidence"), Cell.Of("Action items")],
            FontSize = 8.5f,
        };
        foreach (var p in r.Points.OrderBy(p => Order(Trim(p.OptionCode))))
        {
            var point = new List<CellItem> { new CellText(p.Name) };
            point.AddRange(p.Bullets.Select(b => new CellText(b.Name, Bullet: "•")));
            table.Row(Cell.Of(Trim(p.OptionCode), center: true), new Cell(point), EvidenceCell(r, Trim(p.OptionCode)),
                new Cell((p.Actions ?? []).Count == 0 ? [new CellText("—")] : (p.Actions ?? []).Select(a => (CellItem)new CellText(a, Bullet: "•")).ToList()));
        }
        if (EvidencesOf(r, null).Any())
            table.Row(Cell.Of("", center: true), new Cell([new CellText("For the whole requirement", Italic: true)]), EvidenceCell(r, null), Cell.Of("—"));
        if (table.Rows.Count > 0) pdf.Table(table);
        else pdf.Space(4);
    }

    private static Cell EvidenceCell(Requirement r, string? optionCode)
    {
        var evidences = EvidencesOf(r, optionCode).ToList();
        if (evidences.Count == 0) return Cell.Of("—");
        return new Cell(evidences.Select(e => (CellItem)new CellText(
            e.EvidenceName + (IsMandatory(r, e) ? " (Mandatory)" : "") + (e.ValidationRequired ? " (Validated from source)" : ""),
            Bold: IsMandatory(r, e), Bullet: "•")).ToList());
    }

    private static void Labelled(ReportPdf pdf, string label, string text)
    {
        pdf.Paragraph(label.ToUpperInvariant(), 7.5f, bold: true, color: PdfTeal);
        pdf.Paragraph(text, 9);
    }
}
