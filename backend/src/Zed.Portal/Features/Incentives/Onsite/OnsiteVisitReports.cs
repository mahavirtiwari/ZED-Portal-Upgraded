using Zed.Portal.Features.Incentives.Staff;
using static Zed.Portal.Features.Incentives.SchemeApplications;

namespace Zed.Portal.Features.Incentives.Onsite;

/// <summary>
/// 2026-12-30 (the user, rule 64): the visit that works like the site assessment (<see cref="SchemeVisit"/>), as the onsite agency sees it at its
/// quality check and the Master Admin on the application: the punches with their face check, who was present, the ticked final checklist,
/// each technology with its amounts, reason, label and answers, and the bank account.
/// </summary>
public sealed record OnsiteVisitReport(
    DateTime? EndedOn, string? EndLatitude, string? EndLongitude, string? FaceIn, string? FaceOut, DateTime? MeetingOn, string? MeetingRemarks,
    IReadOnlyList<SchemeVisit.Participant> Participants, IReadOnlyList<string> Checklist, IReadOnlyList<OnsiteVisitItem> Items, IReadOnlyList<OnsiteVisitAnswer> Bank);

/// <summary>One item of the claim (<see cref="Key"/> "section/index", by which its photos are found) with its answers.</summary>
public sealed record OnsiteVisitItem(string Key, string Title, bool Technology, decimal? Claimed, decimal? Verified, string? Reason, string? Make, string? Model, string? Serial,
    bool? MakeMatches, bool? ModelMatches, IReadOnlyList<OnsiteVisitAnswer> Answers);

/// <summary>An answer or document in the claim, the verifier's mark and what was found at the visit (the remark, or the label's text).</summary>
public sealed record OnsiteVisitAnswer(string Path, string Label, string Type, string? Value, IReadOnlyList<SchemeReview.FileItem> Files, string? Status, string? Found);

public static class OnsiteVisitReports
{
    public static OnsiteVisitReport Build(SchemeDefinition def, Row row, IReadOnlyDictionary<string, FieldCheck> checks, Func<string, SchemeReview.FileItem> file)
    {
        var answers = row.Answers;
        var places = OnsitePlacesOf(def, answers, newVisit: true);
        var labels = def.Form.Sections.SelectMany(s => s.Fields.Select(f => (Key: $"{s.Key}/{f.Key}", Field: f))).ToDictionary(x => x.Key, x => x.Field);

        OnsiteVisitAnswer Answer(OnsitePlace p, SchemeVisit.Line? line)
        {
            var value = answers.Sections.GetValueOrDefault(p.Section) is { } list && p.Index < list.Count ? list[p.Index].Values.GetValueOrDefault(p.Field) : null;
            if (p.Section == SchemeVisit.BankSection && p.Field == SchemeVisit.AccountField) value = SchemeReview.AccountText(row);
            var files = SchemeReview.FilesOf(value);
            var check = checks.GetValueOrDefault(OnsiteKey(p.Path));
            // What the label says stands beside the claim's make and model.
            var label = line is not { Technology: true } ? null : p.Field switch { "manufacturer" => line.Entry.Make, "model" => line.Entry.Model, _ => null };
            var found = check?.Remarks is { Length: > 0 } remark ? remark : label is null ? null : $"{label} (label)";
            return new(p.Path, p.Label, labels.GetValueOrDefault($"{p.Section}/{p.Field}")?.Type ?? (files.Count > 0 ? "document" : "text"), files.Count > 0 ? null : SchemeReview.Display(value),
                files.Select(file).ToList(), check?.Status, found);
        }

        var lines = SchemeVisit.LinesOf(def, answers, checks, SchemeVisit.ParseEntries(row.VisitItems));
        var items = lines.Select(l => new OnsiteVisitItem(SchemeVisit.EntryKey(l.Section, l.Index), l.Title, l.Technology,
            l.HasClaim ? l.Claimed : null, l.HasClaim ? l.Verified : null, l.Entry.Reason, l.Entry.Make, l.Entry.Model, l.Entry.Serial, l.MakeMatches, l.ModelMatches,
            places.Where(p => p.Section == l.Section && p.Index == l.Index).Select(p => Answer(p, l)).ToList())).ToList();

        return new OnsiteVisitReport(row.VisitEndedOn, row.VisitEndLatitude, row.VisitEndLongitude, row.VisitFaceIn?.Trim(), row.VisitFaceOut?.Trim(), row.VisitMeetingOn, row.VisitMeetingRemarks,
            SchemeVisit.ParseParticipants(row.VisitParticipants), SchemeVisit.ParseTexts(row.VisitChecklist), items,
            places.Where(p => p.Section == SchemeVisit.BankSection).Select(p => Answer(p, null)).ToList());
    }
}
