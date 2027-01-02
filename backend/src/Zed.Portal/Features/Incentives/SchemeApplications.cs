using System.Text.Json;
using Zed.Core.Data;

namespace Zed.Portal.Features.Incentives;

/// <summary>
/// A scheme application: a dbo.FinancialAssistance row with SchemeCode (migration 0105; CertificationType = SchemeCode, so the
/// Financial Assistance procedures that read Bronze / Silver / Gold never see it). The flow follows the assessment
/// (2026-11-20, approved): <see cref="Draft"/> → <see cref="Submitted"/> (waiting for an agency) → <see cref="WithAgency"/> →
/// <see cref="WithAssessor"/> → <see cref="Verifying"/> ⇄ <see cref="Correction"/> (rounds) → <see cref="Qc"/> (agency) →
/// <see cref="Approved"/> (NEFT lists it: VerificationStatus 4) → <see cref="Paid"/> (the NEFT page sets VerificationStatus 6);
/// <see cref="Rejected"/> (the applicant may apply again while the window is open); <see cref="OnHold"/> (the
/// Master Admin resumes or rejects; since 2026-12-29 a suspended or withdrawn certificate no longer puts an application on hold).
/// </summary>
public static class SchemeApplications
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string WithAgency = "WithAgency";
    public const string WithAssessor = "WithAssessor";
    public const string Verifying = "Verifying";
    public const string Correction = "Correction";
    public const string Qc = "Qc";
    public const string Approved = "Approved";
    public const string Paid = "Paid";
    public const string Rejected = "Rejected";
    public const string OnHold = "OnHold";

    // 2026-11-20 (phase 2, Desktop + Onsite flow): after the desktop recommendation the application waits for an onsite agency
    // (by the unit's state and district), whose assessor verifies it in the app; the onsite agency then does the QC.
    public const string OnsiteAllot = "OnsiteAllot";
    public const string OnsiteWithAgency = "OnsiteWithAgency";
    public const string OnsiteWithAssessor = "OnsiteWithAssessor";
    /// <summary>The visit started in the app (VisitStartedOn = the date of verification).</summary>
    public const string OnsiteVisit = "OnsiteVisit";

    /// <summary>Users.AgencyKind of an onsite verification agency (migration 0106).</summary>
    public const string OnsiteAgencyKind = "SchemeOnsite";

    /// <summary>The key prefix of the onsite assessor's checks in FormChecks ("onsite:{section}/{item}/{field}").</summary>
    public const string OnsiteCheckPrefix = "onsite:";

    /// <summary>Finished: a new application may follow a rejected one; a paid one closes the claim.</summary>
    public static readonly IReadOnlySet<string> Final = new HashSet<string> { Rejected, Paid };

    /// <summary>
    /// 2027-01-02 (old-versus-new rule 92, the user: "This is okay, please go ahead"): the Master Admin may reject a submitted application at
    /// any step until the agency approves it; not an approved one, whose payment may already be in process.
    /// </summary>
    public static bool MasterAdminMayReject(string status) => status is Submitted or WithAgency or WithAssessor or Verifying or Correction
        or OnsiteAllot or OnsiteWithAgency or OnsiteWithAssessor or OnsiteVisit or Qc or OnHold;

    /// <summary>FinancialAssistance.VerificationStatus for each status (1 new, 2 in progress, 3 QC, 4 approved, 5 rejected, 6 reimbursed).</summary>
    public static int VerificationStatus(string status) => status switch
    {
        Draft or Submitted or WithAgency => 1,
        WithAssessor or Verifying or Correction or OnHold or OnsiteAllot or OnsiteWithAgency or OnsiteWithAssessor or OnsiteVisit => 2,
        Qc => 3,
        Approved => 4,
        Rejected => 5,
        Paid => 6,
        _ => 1,
    };

    /// <summary>The status of a row: SchemeStatus, else from VerificationStatus (the NEFT page sets 6 only).</summary>
    public static string StatusOf(Row r) => r.VerificationStatus == 6 ? Paid : r.SchemeStatus ?? Draft;

    public const string Columns =
        "Id, ZedId, SchemeCode, SchemeLevel, SchemeCertNo, SchemeStatus, VerificationStatus, FormAnswers, FormChecks, ClaimAmount, SharePercent, " +
        "MaxAmount, EligibleAmount, ApprovedAmount, CorrectionRound, CorrectionDueOn, SubmittedOn, DecidedOn, HoldReason, CertificationBodyUserId, " +
        "FinancialAssessorId, AssessorAcceptedOn, ReasonForRejection, ReasonForRejectionAgency, AccountNo, IfscCode, BranchAddress, BankName, " +
        "CreatedDate, AllotmentType, AllotmentDate, RejectedAgencies, ApproverAmount, ApproverReferenceNo, ApproverDateOfReceiptOfPayment, Comments, DatesCheckedFrom, DocumentRule";

    /// <summary>The onsite columns (migration 0106); added to <see cref="Columns"/> by the onsite readers.</summary>
    public const string OnsiteColumns =
        "OnsiteAgencyId, OnsiteAssessorId, OnsiteAllotmentType, OnsiteAllotmentDate, OnsiteRejectedAgencies, VisitStartedOn, VisitLatitude, " +
        "VisitLongitude, VisitSubmittedOn, RepresentativeName, RepresentativeMobile, OnsiteRemarks, OnsiteVerifiedClaim, " +
        // 2026-12-30 (migration 0317, rule 64): the visit as the site assessment (SchemeVisit).
        "VisitVersion, VisitEndedOn, VisitEndLatitude, VisitEndLongitude, VisitFaceIn, VisitFaceOut, VisitMeetingOn, VisitMeetingRemarks, " +
        "VisitParticipants, VisitItems, VisitChecklist";

    public const string ByIdWithOnsiteSql = "SELECT " + Columns + ", " + OnsiteColumns + " FROM dbo.FinancialAssistance WHERE Id = @Id AND SchemeCode IS NOT NULL;";

    /// <summary>The unit's applications of a scheme, newest first.</summary>
    public const string OfUnitSql = "SELECT " + Columns + " FROM dbo.FinancialAssistance WHERE ZedId = @ZedId AND SchemeCode = @SchemeCode ORDER BY Id DESC;";

    /// <summary>All the unit's scheme applications (the dashboard), newest first.</summary>
    public const string AllOfUnitSql = "SELECT " + Columns + " FROM dbo.FinancialAssistance WHERE ZedId = @ZedId AND SchemeCode IS NOT NULL ORDER BY Id DESC;";

    public const string ByIdSql = "SELECT " + Columns + " FROM dbo.FinancialAssistance WHERE Id = @Id AND SchemeCode IS NOT NULL;";

    /// <summary>A new draft (FinancialAssistanceId = Id, as the legacy rows key their documents).</summary>
    public const string InsertDraftSql = """
        INSERT INTO dbo.FinancialAssistance (ZedId, CertificationType, SchemeCode, SchemeLevel, SchemeCertNo, SchemeStatus, VerificationStatus,
            FormAnswers, SharePercent, MaxAmount, CreatedDate, SubmittedFrom)
        VALUES (@ZedId, @SchemeCode, @SchemeCode, @SchemeLevel, @SchemeCertNo, 'Draft', 1, @FormAnswers, @SharePercent, @MaxAmount, GETDATE(), 'Web');
        DECLARE @Id int = CAST(SCOPE_IDENTITY() AS int);
        UPDATE dbo.FinancialAssistance SET FinancialAssistanceId = @Id WHERE Id = @Id;
        SELECT @Id;
        """;

    /// <summary>One application row (the columns of <see cref="Columns"/>).</summary>
    public sealed class Row
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? SchemeCode { get; init; }
        public string? SchemeLevel { get; init; }
        public string? SchemeCertNo { get; init; }
        public string? SchemeStatus { get; init; }
        public int? VerificationStatus { get; init; }
        public string? FormAnswers { get; init; }
        public string? FormChecks { get; init; }
        public decimal? ClaimAmount { get; init; }
        public decimal? SharePercent { get; init; }
        public decimal? MaxAmount { get; init; }
        public string? EligibleAmount { get; init; }
        public decimal? ApprovedAmount { get; init; }
        public int? CorrectionRound { get; init; }
        public DateTime? CorrectionDueOn { get; init; }
        public DateTime? SubmittedOn { get; init; }
        public DateTime? DecidedOn { get; init; }
        public string? HoldReason { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? FinancialAssessorId { get; init; }
        public DateTime? AssessorAcceptedOn { get; init; }
        public string? ReasonForRejection { get; init; }
        public string? ReasonForRejectionAgency { get; init; }
        public string? AccountNo { get; init; }
        public string? IfscCode { get; init; }
        public string? BranchAddress { get; init; }
        public string? BankName { get; init; }
        public DateTime? CreatedDate { get; init; }
        public string? AllotmentType { get; init; }
        public DateTime? AllotmentDate { get; init; }
        public string? RejectedAgencies { get; init; }
        public decimal? ApproverAmount { get; init; }
        public string? ApproverReferenceNo { get; init; }
        public DateTime? ApproverDateOfReceiptOfPayment { get; init; }
        public string? Comments { get; init; }
        /// <summary>
        /// 2026-12-29 (0296): the unit's registration day from which the claim's dates were allowed at the final submit (written by the
        /// server). Null: submitted before that rule, which then never applies to the claim (its corrections neither).
        /// </summary>
        public DateTime? DatesCheckedFrom { get; init; }
        /// <summary>
        /// 2026-12-30 (0308): the claim's document rule (<see cref="ClaimDocumentRule"/>), written at the final submit. Null:
        /// submitted before that rule, which then never applies to the claim (its corrections neither).
        /// </summary>
        public string? DocumentRule { get; init; }
        // Phase 2 (read only by the onsite queries, OnsiteColumns; null otherwise).
        public string? OnsiteAgencyId { get; init; }
        public string? OnsiteAssessorId { get; init; }
        public string? OnsiteAllotmentType { get; init; }
        public DateTime? OnsiteAllotmentDate { get; init; }
        public string? OnsiteRejectedAgencies { get; init; }
        public DateTime? VisitStartedOn { get; init; }
        public string? VisitLatitude { get; init; }
        public string? VisitLongitude { get; init; }
        public DateTime? VisitSubmittedOn { get; init; }
        public string? RepresentativeName { get; init; }
        public string? RepresentativeMobile { get; init; }
        public string? OnsiteRemarks { get; init; }
        public decimal? OnsiteVerifiedClaim { get; init; }
        /// <summary>2026-12-30 (0317): <see cref="SchemeVisit.Version"/> for an application submitted since rule 64; null: the earlier visit.</summary>
        public int? VisitVersion { get; init; }
        /// <summary>The punch out (the time on the selfie).</summary>
        public DateTime? VisitEndedOn { get; init; }
        public string? VisitEndLatitude { get; init; }
        public string? VisitEndLongitude { get; init; }
        /// <summary>The face check of the punch in / out selfie (FaceStatus: Match, Mismatch, NotLive …).</summary>
        public string? VisitFaceIn { get; init; }
        public string? VisitFaceOut { get; init; }
        public DateTime? VisitMeetingOn { get; init; }
        public string? VisitMeetingRemarks { get; init; }
        public string? VisitParticipants { get; init; }
        public string? VisitItems { get; init; }
        /// <summary>The ticked points of the final submission (a JSON list of their texts).</summary>
        public string? VisitChecklist { get; init; }

        public bool NewVisit => SchemeVisit.IsNew(VisitVersion);
        public string Status => StatusOf(this);
        public Incentives.FormAnswers Answers => Incentives.FormAnswers.Parse(FormAnswers);
        public Dictionary<string, FieldCheck> Checks => FieldCheck.Parse(FormChecks);
    }

    /// <summary>
    /// 2026-12-30: notes that the assessor opened a file of the claim: once per file and person, only for the assessor the claim is
    /// with (desktop or onsite) and only on a claim under the document rule. One statement, so two files opened together both stay.
    /// </summary>
    public const string OpenedSql =
        "UPDATE dbo.FinancialAssistance SET DocumentRule = JSON_MODIFY(DocumentRule, 'append $.opened', JSON_QUERY(@Entry)) " +
        "WHERE Id = @Id AND SchemeCode IS NOT NULL AND ISJSON(DocumentRule) = 1 AND " +
        "((FinancialAssessorId = @UserId AND SchemeStatus IN ('WithAssessor', 'Verifying')) OR (OnsiteAssessorId = @UserId AND SchemeStatus IN ('OnsiteWithAssessor', 'OnsiteVisit'))) " +
        "AND NOT EXISTS (SELECT 1 FROM OPENJSON(DocumentRule, '$.opened') WITH ([file] varchar(100) '$.file', [by] varchar(50) '$.by') O WHERE O.[file] = @File AND O.[by] = @UserId);";

    /// <summary>Notes the opening (<see cref="OpenedSql"/>); nothing on a claim sent before the rule. A failure never stops the document itself.</summary>
    public static async Task NoteOpenedAsync(ISqlExecutor db, ILogger log, Row row, string userId, string file, CancellationToken ct)
    {
        if (ClaimDocumentRule.Parse(row.DocumentRule) is not { } rule || rule.OpenedOn(userId, file) is not null) return;
        try
        {
            await db.ExecuteSqlAsync(OpenedSql, new
            {
                row.Id, UserId = Ansi(userId.Trim(), 50), File = Ansi(file, 100),
                Entry = JsonSerializer.Serialize(new DocumentOpened(file, userId.Trim(), DateTime.Now), SchemeRules.Json),
            }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogError(ex, "The opening of {File} of scheme application {Id} by {UserId} was not saved", file, row.Id, userId);
        }
    }

    public static async Task<IReadOnlyList<Row>> OfUnitAsync(ISqlExecutor db, string zedId, string schemeCode, CancellationToken ct) =>
        await db.QuerySqlAsync<Row>(OfUnitSql, new { ZedId = Ansi(zedId, 50), SchemeCode = Ansi(schemeCode, 40) }, ct);

    public static async Task<Row?> ByIdAsync(ISqlExecutor db, int id, CancellationToken ct) =>
        (await db.QuerySqlAsync<Row>(ByIdSql, new { Id = id }, ct)).FirstOrDefault();

    /// <summary>A path of an answer or document in the form: "{section}/{item}/{field}" (item 0 in a plain section).</summary>
    public static string PathOf(string section, int item, string field) => $"{section}/{item}/{field}";

    /// <summary>The check path's last part of an item's pick (e.g. the technology).</summary>
    public const string PickField = "pick";

    /// <summary>What the pick is called: the Admin's label, else the section's title.</summary>
    public static string PickLabel(FormSection s) => string.IsNullOrWhiteSpace(s.Pick?.Label) ? s.Title : s.Pick.Label.Trim();

    // ---- Phase 2: what the onsite assessor checks and photographs (shared by the portal and the mobile API, which links this file).

    /// <summary>An answer the onsite assessor checks (Valid / Not valid), stored in FormChecks under <see cref="OnsiteKey"/>.</summary>
    public sealed record OnsitePlace(string Path, string Label, string Section, int Index, string Field);

    /// <summary>An item the onsite assessor photographs (photos "onsite/{section}/{item}"): each saved "Add more" item, or a plain section.</summary>
    public sealed record OnsiteItem(string Section, int Index, string Title);

    public static string OnsiteKey(string path) => OnsiteCheckPrefix + path;

    public static string OnsitePhotoName(string section, int index) => $"onsite/{section}/{index}";

    private static bool CountedItem(FormSection s, FormItem item) => item.Saved || !s.Repeating;

    /// <summary>
    /// The answers checked at the visit (fields with "checked at" onsite or both, answered or required), in the form's order. In the
    /// new visit (<see cref="SchemeVisit"/>) the claim amounts are not marked Valid / Not valid (the verifier writes the verified amount), and the
    /// bank account and the cancelled cheque come last when the Admin has them checked onsite too.
    /// </summary>
    public static IReadOnlyList<OnsitePlace> OnsitePlacesOf(SchemeDefinition def, FormAnswers answers, bool newVisit = false)
    {
        var list = new List<OnsitePlace>();
        bool Checked(FormSection s, FormField f) =>
            !newVisit && def.Verification.OnsiteFieldsBefore is { } before
                ? def.Verification.Flow == SchemeRules.DesktopOnsite && before.Contains($"{s.Key}.{f.Key}")
                : SchemeRules.OnsiteChecks(f, def.Verification.Flow) && !(newVisit && f.IsClaim);
        foreach (var s in def.Form.Sections)
        {
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            for (var i = 0; i < items.Count; i++)
            {
                if (!CountedItem(s, items[i])) continue;
                foreach (var f in s.Fields.Where(f => Checked(s, f)))
                    if (!string.IsNullOrWhiteSpace(items[i].Values.GetValueOrDefault(f.Key)) || f.Required)
                        list.Add(new(PathOf(s.Key, i, f.Key), f.Label, s.Key, i, f.Key));
            }
        }
        if (newVisit && def.Verification.Flow == SchemeRules.DesktopOnsite && def.Form.Blocks is { BankAccount: true, BankAtVisit: true })
        {
            list.Add(new(PathOf(SchemeVisit.BankSection, 0, SchemeVisit.AccountField), "Account details", SchemeVisit.BankSection, 0, SchemeVisit.AccountField));
            if (answers.Sections.GetValueOrDefault(SchemeVisit.BankSection) is [var bank, ..] && !string.IsNullOrWhiteSpace(bank.Values.GetValueOrDefault(SchemeVisit.ChequeField)))
                list.Add(new(PathOf(SchemeVisit.BankSection, 0, SchemeVisit.ChequeField), "Cancelled cheque", SchemeVisit.BankSection, 0, SchemeVisit.ChequeField));
        }
        return list;
    }

    /// <summary>The items photographed at the visit (<see cref="SchemeVerification.OnsitePhotosMin"/>–Max photos each).</summary>
    public static IReadOnlyList<OnsiteItem> OnsiteItemsOf(SchemeDefinition def, FormAnswers answers)
    {
        var list = new List<OnsiteItem>();
        foreach (var s in def.Form.Sections)
        {
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            for (var i = 0; i < items.Count; i++)
                if (CountedItem(s, items[i]))
                    list.Add(new(s.Key, i, s.Repeating ? $"{s.Title} {i + 1}{(string.IsNullOrWhiteSpace(items[i].PickName) ? "" : " – " + items[i].PickName)}" : s.Title));
        }
        return list;
    }

    public static Dapper.DbString Ansi(string? v, int length) => new() { Value = v, IsAnsi = true, Length = length };
}

/// <summary>
/// The answers of an application (FinancialAssistance.FormAnswers): per section key, its items (one item in a plain section),
/// each with the picked entry (a technology code / an option), the field values and whether the item is saved. A document or
/// photo field's value is a JSON list of stored file names (SchemeUploads, folder "Schemes").
/// </summary>
public sealed record FormAnswers
{
    public Dictionary<string, List<FormItem>> Sections { get; init; } = new();

    public static FormAnswers Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<FormAnswers>(json, SchemeRules.Json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public string Serialize() => JsonSerializer.Serialize(this, SchemeRules.Json);

    /// <summary>The claim: the claim amounts of every saved item.</summary>
    public decimal Claim(SchemeForm form)
    {
        decimal total = 0;
        foreach (var s in form.Sections)
        {
            var claimKeys = s.Fields.Where(f => f.IsClaim).Select(f => f.Key).ToList();
            if (claimKeys.Count == 0 || !Sections.TryGetValue(s.Key, out var items)) continue;
            foreach (var item in items.Where(i => i.Saved || !s.Repeating))
                foreach (var k in claimKeys)
                    if (decimal.TryParse(item.Values.GetValueOrDefault(k), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v))
                        total += v;
        }
        return total;
    }
}

public sealed record FormItem
{
    public string? Pick { get; init; }
    public string? PickName { get; init; }
    public Dictionary<string, string?> Values { get; init; } = new();
    public bool Saved { get; init; }

    /// <summary>2026-12-30 (rule 53): while the unit changes the pick in a correction round, the item as it was submitted; gone once the corrections are sent.</summary>
    public FormItem? Before { get; init; }

    /// <summary>2026-12-30 (rule 53): the name of the pick the unit changed in its last correction, shown to the staff.</summary>
    public string? ChangedFrom { get; init; }
}

/// <summary>
/// The assessor's check of one answer or document (FinancialAssistance.FormChecks, keyed by <see cref="SchemeApplications.PathOf"/>):
/// "Yes" (valid) or "No" (not valid, with the remark the applicant corrects), the correction round and who checked when.
/// </summary>
public sealed record FieldCheck(string Status, string? Remarks, int Round, string? By, DateTime? On)
{
    /// <summary>2026-12-30: a certificate marked valid: where it was checked (text or a web link), as "Source of Validation" of the old claims.</summary>
    public string? Source { get; init; }

    /// <summary>2026-12-30: the screenshots of that check (stored names, Staff.ValidationShots).</summary>
    public IReadOnlyList<string>? Screenshots { get; init; }

    public static Dictionary<string, FieldCheck> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, FieldCheck>>(json, SchemeRules.Json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public static string Serialize(Dictionary<string, FieldCheck> checks) => JsonSerializer.Serialize(checks, SchemeRules.Json);
}

/// <summary>A file of a claim the assessor opened from the page or the app.</summary>
public sealed record DocumentOpened(string File, string By, DateTime On);

/// <summary>
/// 2026-12-30 (old-versus-new rule 50, the user: "Old rule should be implemented. When we click on document, then only the valid
/// button will be there"): the document rule of a claim (FinancialAssistance.DocumentRule, migration 0308), written at its final
/// submit. A document is marked Valid / Not valid only after that assessor opened every file of it (<see cref="Opened"/>, kept by
/// the server, per stored file name: a replaced document has a new name and is opened again); a certificate
/// (<see cref="FormField.IsCertificate"/> when the claim was sent) marked valid needs its source of validation and a screenshot.
/// </summary>
public sealed record ClaimDocumentRule
{
    /// <summary>The certificate fields when the claim was sent, "{section}/{field}" (the Admin's later change is for later claims).</summary>
    public IReadOnlyList<string> Certificates { get; init; } = [];
    public IReadOnlyList<DocumentOpened> Opened { get; init; } = [];

    /// <summary>
    /// 2026-12-30 (old-versus-new rule 53, the user: "when NC is raised, applicant change the technology also from the list"): what an
    /// item picks (the technology) is checked like an answer, and the unit may change it in a correction round when the item has
    /// something marked Not valid. False on a claim sent before this.
    /// </summary>
    public bool ChangePick { get; init; }

    /// <summary>Whether the pick of this item is checked and may be changed (a field of the section with the key "pick" keeps its own path).</summary>
    public static bool ChecksPick(ClaimDocumentRule? rule, FormSection s, FormItem item) =>
        rule?.ChangePick == true && s.Pick is not null && !string.IsNullOrWhiteSpace(item.Pick) && s.Fields.All(f => f.Key != SchemeApplications.PickField);

    /// <summary>The rule of a claim sent now.</summary>
    public static string For(SchemeForm form) => JsonSerializer.Serialize(new ClaimDocumentRule
    {
        ChangePick = true,
        Certificates = form.Sections.SelectMany(s => s.Fields.Where(f => f.IsCertificate).Select(f => $"{s.Key}/{f.Key}")).ToList(),
    }, SchemeRules.Json);

    /// <summary>Null for a claim sent before the rule.</summary>
    public static ClaimDocumentRule? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ClaimDocumentRule>(json, SchemeRules.Json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public bool IsCertificate(string section, string field) => Certificates.Contains($"{section}/{field}", StringComparer.Ordinal);

    /// <summary>When this person opened the file, null when they have not.</summary>
    public DateTime? OpenedOn(string? userId, string file) =>
        Opened.FirstOrDefault(o => string.Equals(o.File, file, StringComparison.OrdinalIgnoreCase) && string.Equals(o.By, userId?.Trim(), StringComparison.OrdinalIgnoreCase))?.On;

    public bool AllOpened(string? userId, IEnumerable<string> files) => files.All(f => OpenedOn(userId, f) is not null);
}
