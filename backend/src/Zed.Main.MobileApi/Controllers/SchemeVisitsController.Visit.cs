using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Assessment;
using Zed.Core.Faces;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models.Assessor;
using Zed.Portal.Features.Incentives;
using static Zed.Portal.Features.Incentives.SchemeApplications;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-30 (the user, rule 64: "The rule will be similar as per the site assessment"): the visit of an application submitted since
/// the rule (<see cref="SchemeVisit"/>): punch in, photos of the unit, opening meeting, each technology on its own, bank account, result, punch
/// out, final submission. The earlier applications keep <c>Start</c> and the calls they had. An app that does not know the new visit is
/// asked to update (<see cref="UpdateApp"/>), so nobody does half of it.
/// </summary>
public sealed partial class SchemeVisitsController
{
    public const string UpdateApp = "This visit needs the new ZED SA app. Please update the app and open the visit again.";
    public const string NeedSelfie = "Please take the selfie.";
    public const string MeetingDone = "The opening meeting is already submitted.";
    public const string PunchedOut = "You have already punched out of this visit.";
    public const string OutBeforeIn = "The punch out is before the punch in. Please check the time of your phone and punch out again.";

    public const string VerifierNameSql = "SELECT TOP 1 UserName FROM dbo.Users WHERE UserId = @UserId;";

    public const string PunchInSql =
        "SET XACT_ABORT ON;\nBEGIN TRAN;\n" +
        "UPDATE dbo.FinancialAssistance SET SchemeStatus = 'OnsiteVisit', VerificationStatus = 2, VisitStartedOn = @On, VisitLatitude = @Latitude, " +
        "VisitLongitude = @Longitude, VisitFaceIn = @Face, VisitSubmittedOn = NULL, " +
        // A visit started again (the agency sent it back) has its own meeting and punch out; what was checked and written stays.
        "VisitEndedOn = NULL, VisitEndLatitude = NULL, VisitEndLongitude = NULL, VisitFaceOut = NULL, VisitMeetingOn = NULL, VisitMeetingRemarks = NULL, " +
        "VisitParticipants = NULL, VisitChecklist = NULL WHERE " + Allotted + " AND SchemeStatus = 'OnsiteWithAssessor' AND VisitVersion >= 2;\n" +
        "DECLARE @Updated int = @@ROWCOUNT;\nIF @Updated = 1\nBEGIN\n" +
        "UPDATE dbo.FinancialAssistancePhotos SET PhotoType = 'OnsiteEarlier' WHERE FinancialAssistanceId = @Id AND Name LIKE 'onsite/%' " +
        "AND ISNULL(PhotoType, 'Onsite') <> 'OnsiteEarlier';\n" +
        InsertPhoto + "VALUES (@ZedId, @PhotoId, 'onsite/selfie', @TimeStamp, @Latitude, @Longitude, 'Onsite', GETDATE(), @SchemeCode, @Id);\nEND\n" +
        "COMMIT;\nSELECT @Updated;";

    public const string PunchOutSql =
        "SET XACT_ABORT ON;\nBEGIN TRAN;\n" +
        "UPDATE dbo.FinancialAssistance SET VisitEndedOn = @On, VisitEndLatitude = @Latitude, VisitEndLongitude = @Longitude, VisitFaceOut = @Face WHERE " +
        Allotted + " AND SchemeStatus = 'OnsiteVisit' AND VisitVersion >= 2 AND VisitEndedOn IS NULL;\n" +
        "DECLARE @Updated int = @@ROWCOUNT;\nIF @Updated = 1\n" +
        InsertPhoto + "VALUES (@ZedId, @PhotoId, 'onsite/out', @TimeStamp, @Latitude, @Longitude, 'Onsite', GETDATE(), @SchemeCode, @Id);\n" +
        "COMMIT;\nSELECT @Updated;";

    public const string MeetingSql =
        "SET XACT_ABORT ON;\nBEGIN TRAN;\n" +
        "UPDATE dbo.FinancialAssistance SET VisitMeetingOn = @On, VisitMeetingRemarks = @Remarks, VisitParticipants = @Participants WHERE " +
        Allotted + " AND SchemeStatus = 'OnsiteVisit' AND VisitVersion >= 2 AND VisitMeetingOn IS NULL;\n" +
        "DECLARE @Updated int = @@ROWCOUNT;\nIF @Updated = 1\n" +
        InsertPhoto + "VALUES (@ZedId, @PhotoId, 'onsite/meeting', @TimeStamp, @Latitude, @Longitude, 'Onsite', GETDATE(), @SchemeCode, @Id);\n" +
        "COMMIT;\nSELECT @Updated;";

    public const string SaveVisitSql =
        "UPDATE dbo.FinancialAssistance SET FormChecks = @FormChecks, OnsiteRemarks = @OnsiteRemarks, VisitItems = @VisitItems WHERE " +
        Allotted + " AND SchemeStatus = 'OnsiteVisit' AND VisitVersion >= 2;\nSELECT @@ROWCOUNT;";

    /// <summary>The other applications (not rejected) with one of the serial numbers.</summary>
    public const string SerialSql =
        "SELECT F.ZedId, F.VisitItems FROM dbo.FinancialAssistance F WHERE F.Id <> @Id AND F.VisitItems IS NOT NULL AND ISNULL(F.SchemeStatus, '') <> 'Rejected' " +
        "AND EXISTS (SELECT 1 FROM OPENJSON(@Keys) K WHERE F.VisitItems LIKE '%\"serialKey\":\"' + CAST(K.value AS varchar(200)) + '\"%') ORDER BY F.Id;";

    public sealed class SerialRow
    {
        public string? ZedId { get; init; }
        public string? VisitItems { get; init; }
    }

    /// <summary>The selfies of a punch checked before it is sent (as SA/CheckFace): nothing is stored, the answer says whether to take them again.</summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    [EnableRateLimiting(RateLimitPolicies.MobileFaceCheck)]
    public async Task<IActionResult> CheckFace(SchemeVisitPunchRequest request, CancellationToken ct)
    {
        var (row, refusal) = await MineAsync(nameof(CheckFace), request, ct);
        if (row is null) return refusal!;
        if (FaceChecks.Bytes(request.selfie?.photo, storage.MaxFileBytes) is not { } selfie) return Fail(NeedSelfie);
        return LegacyJson(await FaceChecks.CheckAsync(HttpContext, db, request.saId!.Trim(), selfie, FaceChecks.Bytes(request.turned?.photo, storage.MaxFileBytes), request.attempt, ct));
    }

    /// <summary>The punch in at the unit: the visit starts (the date of verification is the time on the selfie).</summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public async Task<IActionResult> PunchIn(SchemeVisitPunchRequest request, CancellationToken ct)
    {
        var (row, refusal) = await MineAsync(nameof(PunchIn), request, ct);
        if (row is null) return refusal!;
        if (!row.NewVisit) return Fail(Changed);
        // The Admin's least app version (Admin, Face Check) holds here as for a punch of an assessment.
        if (await AppVersionGate.PunchRefusalAsync(HttpContext, AppVersionGate.Assessor, ct) is { } update) return Fail(update);
        if (PhotoProblem(request.selfie, NeedSelfie) is { } bad) return Fail(bad);
        var selfie = request.selfie!;
        if (row.Status == OnsiteVisit)
            return await StoredAsync(row, SchemeVisitRules.SelfieSlot, selfie, ct)
                ? LegacyJson(new SchemeVisitWriteResponse { status = "1", visitStatus = OnsiteVisit, visitStartedOn = SchemeVisitRules.Iso(row.VisitStartedOn), on = SchemeVisitRules.Iso(row.VisitStartedOn) })
                : Fail("The visit is already started.");
        if (row.Status != OnsiteWithAssessor) return Fail(NotOpen);
        if (PunchClock.Refusal(Config, selfie.timeStamp, PunchClock.IndiaNow, log) is { } wrong) return Fail(wrong);

        var on = PunchClock.Taken(selfie.timeStamp) ?? DateTime.Now;
        var face = await FaceAsync(request, ct);
        if (await WritePhotoAsync(row, request.saId!, selfie, PunchInSql, ct, p => { p.Add("On", on); p.Add("Face", Ansi(face, 20)); }) is null) return Fail(Changed);
        await HistoryAsync(row, $"Onsite verification visit: punch in by the verification officer {request.saId!.Trim()} at {selfie.latitude}, {selfie.longitude}", ct);
        log.LogInformation("Scheme visit: application {Id} punch in by {SaId}, face {Face}", row.Id, request.saId, face);
        return LegacyJson(new SchemeVisitWriteResponse { status = "1", visitStatus = OnsiteVisit, visitStartedOn = SchemeVisitRules.Iso(on), on = SchemeVisitRules.Iso(on) });
    }

    /// <summary>The punch out; once per visit.</summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public async Task<IActionResult> PunchOut(SchemeVisitPunchRequest request, CancellationToken ct)
    {
        var (row, refusal) = await OpenAsync(nameof(PunchOut), request, ct);
        if (row is null) return refusal!;
        if (!row.NewVisit) return Fail(Changed);
        if (PhotoProblem(request.selfie, NeedSelfie) is { } bad) return Fail(bad);
        var selfie = request.selfie!;
        if (row.VisitEndedOn is { } ended)
            return await StoredAsync(row, SchemeVisit.PunchOutSlot, selfie, ct) ? LegacyJson(new SchemeVisitWriteResponse { status = "1", on = SchemeVisitRules.Iso(ended) }) : Fail(PunchedOut);
        if (PunchClock.Refusal(Config, selfie.timeStamp, PunchClock.IndiaNow, log) is { } wrong) return Fail(wrong);
        var on = PunchClock.Taken(selfie.timeStamp) ?? DateTime.Now;
        // The time on a selfie has no seconds: a punch out in the minute of the punch in is not before it.
        if (row.VisitStartedOn is { } started && on < started.AddMinutes(-1)) return Fail(OutBeforeIn);
        var face = await FaceAsync(request, ct);
        if (await WritePhotoAsync(row, request.saId!, selfie, PunchOutSql, ct, p => { p.Add("On", on); p.Add("Face", Ansi(face, 20)); }) is null) return Fail(Changed);
        await HistoryAsync(row, $"Onsite verification visit: punch out by the verification officer {request.saId!.Trim()} at {selfie.latitude}, {selfie.longitude}", ct);
        return LegacyJson(new SchemeVisitWriteResponse { status = "1", on = SchemeVisitRules.Iso(on) });
    }

    /// <summary>
    /// The opening meeting, as the site assessment's: the group photo, the remarks and at least one person of the unit. The verifier's name
    /// comes from the portal and is always the first participant.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public async Task<IActionResult> Meeting(SchemeVisitMeetingRequest request, CancellationToken ct)
    {
        var (row, refusal) = await OpenAsync(nameof(Meeting), request, ct);
        if (row is null) return refusal!;
        if (!row.NewVisit) return Fail(Changed);
        if (PhotoProblem(request.photo, SAController.OpenMeetingNoPhoto) is { } bad) return Fail(bad);
        var photo = request.photo!;
        if (row.VisitMeetingOn is { } held)
            return await StoredAsync(row, SchemeVisit.MeetingSlot, photo, ct) ? LegacyJson(new SchemeVisitWriteResponse { status = "1", on = SchemeVisitRules.Iso(held) }) : Fail(MeetingDone);
        if (SchemeVisitRules.Text(request.remarks, 2000, lines: true) is not { } remarks) return Fail(SAController.OpenMeetingNoRemarks);
        var (participants, problem) = SchemeVisitRules.Participants(request.participants, await VerifierNameAsync(request.saId!, ct));
        if (problem is not null) return Fail(problem);

        var on = PunchClock.Taken(photo.timeStamp) ?? DateTime.Now;
        if (await WritePhotoAsync(row, request.saId!, photo, MeetingSql, ct, p =>
            {
                p.Add("On", on);
                p.Add("Remarks", Ansi(remarks, 2000));
                p.Add("Participants", new DbString { Value = SchemeVisit.Json(participants), IsAnsi = true, Length = -1 });
            }) is null) return Fail(Changed);
        await HistoryAsync(row, $"Onsite verification visit: opening meeting with {participants!.Count} participants recorded by {request.saId!.Trim()}", ct);
        return LegacyJson(new SchemeVisitWriteResponse { status = "1", on = SchemeVisitRules.Iso(on) });
    }

    // ------------------------------------------------------------------ parts of the shared calls

    /// <summary>The slot, title and largest number of a photo of the new visit, or the problem.</summary>
    private static (string? Slot, string Title, int Max, string? Problem) SlotOf(SchemeVisitPhotoRequest request, Row row, SchemeDefinition def)
    {
        const string gone = "The item to photograph was not found. Please refresh the application.";
        var section = request.section?.Trim();
        if (section == SchemeVisit.SiteSection) return (SchemeVisit.SiteSlot, "Site photos", SchemeVisit.SitePhotosMax, null);
        var item = OnsiteItemsOf(def, row.Answers).FirstOrDefault(i => i.Section == section && i.Index == request.index);
        if (item is null) return (null, "", 0, gone);
        if (!SchemeVisit.IsTechnology(def.Form.Sections.First(s => s.Key == item.Section)))
            return (OnsitePhotoName(item.Section, item.Index), item.Title, Math.Max(1, def.Verification.OnsitePhotosMax), null);
        var point = request.point?.Trim();
        return SchemeVisit.IsPoint(point) ? (SchemeVisit.PointSlot(item.Section, item.Index, point!), SchemeVisit.Points.First(p => p.Key == point).Title, 1, null) : (null, "", 0, gone);
    }

    /// <summary>The verifier's entries merged into the stored ones, or the problem of one.</summary>
    private static (Dictionary<string, SchemeVisit.Entry> Entries, string? Problem) MergeEntries(Row row, SchemeDefinition def, IReadOnlyList<SchemeVisitEntry>? sent)
    {
        var entries = SchemeVisit.ParseEntries(row.VisitItems);
        if (sent is not { Count: > 0 }) return (entries, null);
        var lines = SchemeVisit.LinesOf(def, row.Answers, row.Checks, entries).ToDictionary(l => SchemeVisit.EntryKey(l.Section, l.Index));
        foreach (var e in sent)
        {
            var key = SchemeVisit.EntryKey(e.section?.Trim() ?? "", e.index);
            if (!lines.TryGetValue(key, out var line)) return (entries, "An item was not found. Please refresh the application.");
            if (e.amount is { } amount && (!line.HasClaim || amount < 0 || amount > SchemeRules.AmountCeiling || decimal.Round(amount, 2) != amount))
                return (entries, $"\"{line.Title}\": the verified amount is an amount in rupees (up to two decimals).");
            foreach (var (text, max, label) in new[] { (e.reason, SchemeVisitRules.MaxRemarks, "reason"), (e.make, 200, "make"), (e.model, 200, "model"), (e.serial, 200, "serial number") })
                if (!string.IsNullOrWhiteSpace(text) && SchemeVisitRules.Text(text, max, lines: label == "reason") is null) return (entries, $"\"{line.Title}\": the {label} can have at most {max} characters.");
            entries[key] = new SchemeVisit.Entry
            {
                Amount = e.amount, Reason = SchemeVisitRules.Text(e.reason, SchemeVisitRules.MaxRemarks, lines: true), Make = SchemeVisitRules.Text(e.make, 200),
                Model = SchemeVisitRules.Text(e.model, 200), Serial = SchemeVisitRules.Text(e.serial, 200), SerialKey = SchemeVisit.SerialKey(e.serial),
            };
        }
        return (entries, null);
    }

    /// <summary>By item, the unit whose application (or the other item of this one) already has the serial number.</summary>
    private async Task<Dictionary<string, string>> SerialsUsedAsync(Row row, IReadOnlyList<SchemeVisit.Line> lines, CancellationToken ct)
    {
        var used = new Dictionary<string, string>(StringComparer.Ordinal);
        var mine = lines.Where(l => l.Technology && l.Entry.SerialKey is not null).ToList();
        if (mine.Count == 0) return used;
        foreach (var twin in mine.Where(l => l.NeedsPictures).GroupBy(l => l.Entry.SerialKey).Where(g => g.Count() > 1))
            foreach (var l in twin.Skip(1)) used[SchemeVisit.EntryKey(l.Section, l.Index)] = row.ZedId?.Trim() ?? "";
        var rows = await db.QuerySqlAsync<SerialRow>(SerialSql, new { row.Id, Keys = System.Text.Json.JsonSerializer.Serialize(mine.Select(l => l.Entry.SerialKey).Distinct()) }, ct);
        foreach (var other in rows)
        {
            // A technology that counted as Rs. 0 in the other claim was not paid for: its machine may be claimed.
            var theirs = SchemeVisit.ParseEntries(other.VisitItems).Values.Where(e => e.SerialKey is not null && e.Amount != 0).Select(e => e.SerialKey).ToHashSet();
            foreach (var l in mine.Where(l => theirs.Contains(l.Entry.SerialKey))) used.TryAdd(SchemeVisit.EntryKey(l.Section, l.Index), other.ZedId?.Trim() ?? "");
        }
        return used;
    }

    /// <summary>What the new visit adds to the detail.</summary>
    private async Task AddVisitAsync(SchemeVisitDetail visit, Row row, SchemeDefinition def, UnitRow unit, IReadOnlyList<PhotoRow> photos, string saId, CancellationToken ct)
    {
        var lines = SchemeVisit.LinesOf(def, row.Answers, row.Checks, SchemeVisit.ParseEntries(row.VisitItems));
        var used = await SerialsUsedAsync(row, lines, ct);
        SchemeVisitSavedPhoto? One(string slot) => photos.LastOrDefault(p => p.Name?.Trim() == slot) is { } p ? Saved(p) : null;

        visit.visitVersion = SchemeVisit.Version;
        visit.verifierName = await VerifierNameAsync(saId, ct);
        visit.visitEndedOn = SchemeVisitRules.Iso(row.VisitEndedOn);
        visit.faceIn = row.VisitFaceIn?.Trim();
        visit.faceOut = row.VisitFaceOut?.Trim();
        visit.selfieOut = One(SchemeVisit.PunchOutSlot);
        visit.sitePhotos = photos.Where(p => p.Name?.Trim() == SchemeVisit.SiteSlot).Select(Saved).ToList();
        visit.sitePhotosMin = SchemeVisit.SitePhotosMin;
        visit.sitePhotosMax = SchemeVisit.SitePhotosMax;
        visit.meeting = row.VisitMeetingOn is null ? null : new SchemeVisitMeeting
        {
            on = SchemeVisitRules.Iso(row.VisitMeetingOn), remarks = row.VisitMeetingRemarks, photo = One(SchemeVisit.MeetingSlot),
            participants = SchemeVisit.ParseParticipants(row.VisitParticipants).Select(p => new SchemeVisitPerson { name = p.Name, designation = p.Designation, verifier = p.Verifier }).ToList(),
        };
        foreach (var slot in visit.items ?? [])
        {
            var line = lines.First(l => l.Section == slot.section && l.Index == slot.index);
            var key = SchemeVisit.EntryKey(line.Section, line.Index);
            slot.technology = line.Technology;
            slot.claimed = line.HasClaim ? line.Claimed : null;
            slot.claimMake = line.ClaimMake;
            slot.claimModel = line.ClaimModel;
            slot.entry = new SchemeVisitEntry
            {
                section = line.Section, index = line.Index, amount = line.Entry.Amount, reason = line.Entry.Reason, make = line.Entry.Make, model = line.Entry.Model, serial = line.Entry.Serial,
            };
            slot.serialUsedBy = used.GetValueOrDefault(key);
            if (!line.Technology) continue;
            var prefix = OnsitePhotoName(line.Section, line.Index) + "/";
            slot.photos = photos.Where(p => p.Name?.Trim().StartsWith(prefix, StringComparison.Ordinal) == true).Select(Saved).ToList();
        }
        if (!def.Form.Blocks.BankAccount) return;
        var cheque = row.Answers.Sections.GetValueOrDefault(SchemeVisit.BankSection) is [var bank, ..] ? bank.Values.GetValueOrDefault(SchemeVisit.ChequeField) : null;
        visit.bank = new SchemeVisitBank
        {
            unitName = unit.Name, accountNo = row.AccountNo?.Trim(), ifscCode = row.IfscCode?.Trim(), bankName = row.BankName?.Trim(), branch = row.BranchAddress?.Trim(),
            cheque = SchemeVisitRules.FilesOf(cheque).Select(n => new SchemeVisitFile { name = n, isPdf = n.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) }).ToList(),
            checkOnsite = visit.places?.Any(p => p.section == SchemeVisit.BankSection) == true,
        };
    }

    /// <summary>The result of the new visit's Recommend: the problem, or the verified claim (the total of the items).</summary>
    private async Task<(decimal Verified, string? Problem)> VerifyAsync(Row row, SchemeDefinition def, CancellationToken ct)
    {
        var lines = SchemeVisit.LinesOf(def, row.Answers, row.Checks, SchemeVisit.ParseEntries(row.VisitItems));
        var slots = (await PhotosAsync(row.Id, ct)).Select(p => p.Name?.Trim() ?? "").ToList();
        var problems = SchemeVisitRules.VisitProblems(def, row, lines, slots, await SerialsUsedAsync(row, lines, ct));
        return (SchemeVisit.Total(lines), problems.FirstOrDefault());
    }

    // ------------------------------------------------------------------ helpers

    private IConfiguration? Config => HttpContext.RequestServices.GetService<IConfiguration>();

    private static string? PhotoProblem(SchemeVisitPhoto? p, string missing) =>
        p is null || string.IsNullOrWhiteSpace(p.photo) || string.IsNullOrWhiteSpace(p.photoId) ? missing
        : !SchemeVisitRules.HasGps(p.latitude, p.longitude) ? GpsRequired : null;

    /// <summary>The same photo is stored at the slot: a send whose answer was lost.</summary>
    private async Task<bool> StoredAsync(Row row, string slot, SchemeVisitPhoto photo, CancellationToken ct) =>
        (await PhotosAsync(row.Id, ct)).Any(p => p.Name?.Trim() == slot && SchemeVisitRules.SameUpload(p.PhotoId?.Trim(), row.Id, photo.photoId!.Trim()));

    private async Task<string?> FaceAsync(SchemeVisitPunchRequest request, CancellationToken ct) =>
        await FaceChecks.StatusAsync(HttpContext, db, request.saId!.Trim(), request.selfie?.photo, request.turned?.photo, storage.MaxFileBytes, log, ct);

    private async Task<string> VerifierNameAsync(string saId, CancellationToken ct) =>
        (await db.QuerySqlAsync<string?>(VerifierNameSql, new { UserId = Ansi(saId.Trim(), 50) }, ct)).FirstOrDefault()?.Trim() is { Length: > 0 } name ? name : saId.Trim();

    /// <summary>Saves the picture's file and runs the statement that records it; the stored name, or null when the application had changed.</summary>
    private async Task<string?> WritePhotoAsync(Row row, string saId, SchemeVisitPhoto photo, string sql, CancellationToken ct, Action<DynamicParameters> more)
    {
        var name = SchemeVisitRules.PhotoFileName(row.Id, photo.photoId!.Trim(), DateTime.Now);
        await storage.SaveBase64Async(photo.photo!, storage.Folder("Photos", row.ZedId, Folder), name, ct);
        var args = new DynamicParameters();
        args.Add("Id", row.Id);
        foreach (var (key, value) in new[] { ("UserId", saId.Trim()), ("ZedId", row.ZedId?.Trim()), ("SchemeCode", row.SchemeCode?.Trim()), ("PhotoId", name),
                     ("TimeStamp", Cut(photo.timeStamp, 50) ?? " "), ("Latitude", Cut(photo.latitude, 50)), ("Longitude", Cut(photo.longitude, 50)) })
            args.Add(key, Ansi(value, 50));
        more(args);
        return await FirstIntAsync(sql, args, ct) == 1 ? name : null;
    }
}
