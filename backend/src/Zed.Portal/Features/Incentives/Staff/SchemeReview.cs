using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Incentives.Applicant;
using Zed.Portal.Features.Msme.Schemes;
using static Zed.Portal.Features.Incentives.SchemeApplications;

namespace Zed.Portal.Features.Incentives.Staff;

/// <summary>What the staff pages show of a scheme application: the list rows, the detail (answers by section and item, documents,
/// checks, totals, history) and the documents themselves.</summary>
public static class SchemeReview
{
    /// <summary>The unit's upload folder of scheme documents (SchemeUploads, under mobileapi/Photos/{ZedId}).</summary>
    public const string UploadFolder = "Schemes";
    public const string Yes = "Yes";
    public const string No = "No";
    public const int MaxRemarks = 1000;

    /// <summary>The statuses of the counts tiles, in the flow's order.</summary>
    public static readonly IReadOnlyList<string> Statuses =
        [Submitted, WithAgency, WithAssessor, Verifying, Correction, OnsiteAllot, OnsiteWithAgency, OnsiteWithAssessor, OnsiteVisit, Qc, Approved, Paid, Rejected, OnHold];

    // ----- list -----

    private const string ListSelect = """
        SELECT F.Id, F.ZedId, F.SchemeCode, F.SchemeLevel, F.SchemeStatus, F.VerificationStatus, F.ClaimAmount, F.EligibleAmount, F.ApprovedAmount,
            F.SubmittedOn, F.DecidedOn, F.CorrectionRound, F.CorrectionDueOn, F.HoldReason, F.CertificationBodyUserId, F.FinancialAssessorId,
            F.AllotmentType, F.ReasonForRejection, F.ReasonForRejectionAgency, F.AssessorAcceptedOn,
            F.OnsiteAgencyId, F.OnsiteAssessorId, F.OnsiteAllotmentType, F.VisitStartedOn, F.ApproverAmount,
            M.UnitName, M.PStateName, M.PDistrictName, A.UserName AS AgencyName, S.UserName AS AssessorName,
            OA.UserName AS OnsiteAgencyName, OS.UserName AS OnsiteAssessorName
        FROM dbo.FinancialAssistance F
        OUTER APPLY (SELECT TOP 1 COALESCE(NULLIF(LTRIM(RTRIM(X.PUnitName)), ''), X.EnterpriseName) AS UnitName, X.PStateName, X.PDistrictName FROM dbo.Msme X WHERE X.ZedId = F.ZedId) M
        LEFT JOIN dbo.Users A ON A.UserId = F.CertificationBodyUserId AND A.RoleId = 2
        LEFT JOIN dbo.Users S ON S.UserId = F.FinancialAssessorId AND S.RoleId = 3
        LEFT JOIN dbo.Users OA ON OA.UserId = F.OnsiteAgencyId AND OA.RoleId = 2
        LEFT JOIN dbo.Users OS ON OS.UserId = F.OnsiteAssessorId AND OS.RoleId = 3
        WHERE F.SchemeCode IS NOT NULL AND ISNULL(F.SchemeStatus, 'Draft') <> 'Draft'
        """;

    internal const string ListAllSql = ListSelect + " ORDER BY F.Id DESC;";
    // Phase 2: the desktop agency does not see the onsite stage (the onsite agency's allotment and its final QC).
    internal const string ListAgencySql = ListSelect + " AND F.CertificationBodyUserId = @UserId " +
        "AND ISNULL(F.SchemeStatus, '') NOT IN ('OnsiteAllot', 'OnsiteWithAgency', 'OnsiteWithAssessor', 'OnsiteVisit') " +
        "AND NOT (F.SchemeStatus = 'Qc' AND F.OnsiteAgencyId IS NOT NULL) ORDER BY F.Id DESC;";
    /// <summary>Phase 2: the onsite agency's applications (allotted to it for the onsite verification).</summary>
    internal const string ListOnsiteAgencySql = ListSelect + " AND F.OnsiteAgencyId = @UserId ORDER BY F.Id DESC;";
    internal const string ListAssessorSql = ListSelect + " AND F.FinancialAssessorId = @UserId ORDER BY F.Id DESC;";

    public sealed class ListRow
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? SchemeCode { get; init; }
        public string? SchemeLevel { get; init; }
        public string? SchemeStatus { get; init; }
        public int? VerificationStatus { get; init; }
        public decimal? ClaimAmount { get; init; }
        public string? EligibleAmount { get; init; }
        public decimal? ApprovedAmount { get; init; }
        public DateTime? SubmittedOn { get; init; }
        public DateTime? DecidedOn { get; init; }
        public int? CorrectionRound { get; init; }
        public DateTime? CorrectionDueOn { get; init; }
        public string? HoldReason { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? FinancialAssessorId { get; init; }
        public string? AllotmentType { get; init; }
        public string? ReasonForRejection { get; init; }
        public string? ReasonForRejectionAgency { get; init; }
        public DateTime? AssessorAcceptedOn { get; init; }
        public string? UnitName { get; init; }
        public string? PStateName { get; init; }
        public string? AgencyName { get; init; }
        public string? AssessorName { get; init; }
        public string? PDistrictName { get; init; }
        public string? OnsiteAgencyId { get; init; }
        public string? OnsiteAssessorId { get; init; }
        public string? OnsiteAllotmentType { get; init; }
        public DateTime? VisitStartedOn { get; init; }
        /// <summary>2026-11-27: the amount the MSME DFO recorded as paid (NEFT approval).</summary>
        public decimal? ApproverAmount { get; init; }
        public string? OnsiteAgencyName { get; init; }
        public string? OnsiteAssessorName { get; init; }

        public string Status => VerificationStatus == 6 ? Paid : SchemeStatus ?? Draft;
    }

    public sealed record ListItem(
        int Id, string ZedId, string? UnitName, string? State, string SchemeCode, string SchemeName, string? Level, string? LevelName, string Status,
        decimal? ClaimAmount, decimal? EligibleAmount, decimal? ApprovedAmount, DateTime? SubmittedOn, DateTime? DecidedOn, int CorrectionRound,
        DateTime? CorrectionDueOn, string? HoldReason, string? Agency, string? AgencyName, string? Assessor, string? AssessorName, string? AllotmentType,
        string? ReasonForRejection, string? AgencyRemarks, DateTime? AssessorAcceptedOn,
        string? District = null, string? OnsiteAgency = null, string? OnsiteAgencyName = null, string? OnsiteAssessor = null, string? OnsiteAssessorName = null,
        string? OnsiteAllotmentType = null, DateTime? VisitStartedOn = null, decimal? PaidAmount = null);

    public sealed record Option(string Code, string Name);

    /// <param name="Agencies">2026-12-11 (the user): the verification agencies (desktop and onsite) of the rows, for the Agency filter.</param>
    public sealed record ListResponse(IReadOnlyList<ListItem> Rows, IReadOnlyDictionary<string, int> Counts, IReadOnlyList<Option> Schemes, IReadOnlyList<string> States,
        IReadOnlyList<Option>? Agencies = null);

    /// <param name="Agency">2026-12-11 (the user): the applications whose desktop or onsite verification agency is this user ID.</param>
    public sealed record ListFilter(string? Scheme, string? Status, string? State, DateOnly? From, DateOnly? To, string? Agency = null)
    {
        /// <summary>The filters other than the status (the counts tiles follow them).</summary>
        public bool MatchesBase(ListItem r) =>
            (Agency is null || string.Equals(r.Agency, Agency, StringComparison.OrdinalIgnoreCase) || string.Equals(r.OnsiteAgency, Agency, StringComparison.OrdinalIgnoreCase))
            && (Scheme is null || string.Equals(r.SchemeCode, Scheme, StringComparison.OrdinalIgnoreCase))
            && (State is null || string.Equals(r.State, State, StringComparison.OrdinalIgnoreCase))
            && (From is null || (r.SubmittedOn is { } s && DateOnly.FromDateTime(s) >= From))
            && (To is null || (r.SubmittedOn is { } t && DateOnly.FromDateTime(t) <= To));
    }

    /// <param name="scope">2026-11-20: the Master Admin's login scope (states / levels / category), applied before the counts.</param>
    public static async Task<ListResponse> ListAsync(ISqlExecutor db, SchemeStore store, string sql, string? userId, ListFilter filter, CancellationToken ct,
        Func<List<ListItem>, Task<List<ListItem>>>? scope = null)
    {
        var schemes = await store.AllAsync(ct);
        var names = schemes.ToDictionary(s => s.Code, s => s.Name, StringComparer.OrdinalIgnoreCase);
        var rows = (await db.QuerySqlAsync<ListRow>(sql, new { UserId = Ansi(userId, 50) }, ct))
            .Select(r => new ListItem(r.Id, r.ZedId?.Trim() ?? "", r.UnitName?.Trim(), r.PStateName?.Trim(), r.SchemeCode?.Trim() ?? "",
                names.GetValueOrDefault(r.SchemeCode?.Trim() ?? "") ?? r.SchemeCode?.Trim() ?? "", r.SchemeLevel, LevelName(r.SchemeLevel), r.Status,
                r.ClaimAmount, SchemeCases.ParseMoney(r.EligibleAmount), r.ApprovedAmount, r.SubmittedOn, r.DecidedOn, r.CorrectionRound ?? 0, r.CorrectionDueOn,
                r.HoldReason, SchemeCase.Blank(r.CertificationBodyUserId), r.AgencyName?.Trim(), SchemeCase.Blank(r.FinancialAssessorId), r.AssessorName?.Trim(),
                r.AllotmentType, r.ReasonForRejection, r.ReasonForRejectionAgency, r.AssessorAcceptedOn,
                r.PDistrictName?.Trim(), SchemeCase.Blank(r.OnsiteAgencyId), r.OnsiteAgencyName?.Trim(), SchemeCase.Blank(r.OnsiteAssessorId), r.OnsiteAssessorName?.Trim(),
                r.OnsiteAllotmentType, r.VisitStartedOn, r.ApproverAmount))
            .ToList();
        if (scope is not null) rows = await scope(rows);
        // 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the State list is the chosen
        // scheme's, the Agency list the chosen scheme's and state's (a state not in its list does not narrow the agencies: the page clears it).
        static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
        var ofScheme = rows.Where(r => filter.Scheme is null || Same(r.SchemeCode, filter.Scheme)).ToList();
        var states = ofScheme.Select(r => r.State).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        var ofState = filter.State is { } st && states.Any(x => Same(x, st)) ? ofScheme.Where(r => Same(r.State, st)).ToList() : ofScheme;
        var basic = rows.Where(filter.MatchesBase).ToList();
        var counts = Statuses.ToDictionary(s => s, s => basic.Count(r => r.Status == s));
        var shown = filter.Status is null ? basic : basic.Where(r => r.Status == filter.Status).ToList();
        var options = schemes.Select(s => new Option(s.Code, s.Name))
            .Concat(rows.Select(r => r.SchemeCode).Distinct(StringComparer.OrdinalIgnoreCase).Where(c => !names.ContainsKey(c)).Select(c => new Option(c, c)))
            .ToList();
        var agencies = ofState.Select(r => (Id: r.Agency, Name: r.AgencyName)).Concat(ofState.Select(r => (Id: r.OnsiteAgency, Name: r.OnsiteAgencyName)))
            .Where(a => !string.IsNullOrWhiteSpace(a.Id)).GroupBy(a => a.Id!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new Option(g.Key, g.Select(a => a.Name?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? g.Key))
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new ListResponse(shown, counts, options, states, agencies);
    }

    /// <summary>The list's query filters checked; null with a problem text when one is invalid.</summary>
    public static ListFilter? Filter(string? scheme, string? status, string? state, DateOnly? from, DateOnly? to, out string? problem, string? agency = null)
    {
        problem = null;
        var st = string.IsNullOrWhiteSpace(status) ? null : Statuses.FirstOrDefault(s => string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status) && st is null) { problem = "Invalid status."; return null; }
        if (from is not null && to is not null && from > to) { problem = "The 'from' date is after the 'to' date."; return null; }
        var sc = string.IsNullOrWhiteSpace(scheme) || scheme.Trim().Length > 40 ? null : scheme.Trim();
        var sn = string.IsNullOrWhiteSpace(state) || state.Trim().Length > 100 ? null : state.Trim();
        var ag = string.IsNullOrWhiteSpace(agency) || agency.Trim().Length > 60 ? null : agency.Trim();
        return new ListFilter(sc, st, sn, from, to, ag);
    }

    public static string? LevelName(string? level) =>
        string.IsNullOrWhiteSpace(level) ? null : LevelRegistry.Find(level) is { } e ? e.Name : level;

    // ----- detail -----

    public sealed record Person(string UserId, string? Name);
    public sealed record FileItem(string Name, string Url, bool IsPdf)
    {
        /// <summary>2026-12-30: when the claim's assessor opened it (claims under the document rule).</summary>
        public DateTime? OpenedOn { get; init; }
    }
    public sealed record Check(string Status, string? Remarks, int Round, string? By, DateTime? On)
    {
        /// <summary>2026-12-30: a certificate marked valid: its source of validation and the screenshots.</summary>
        public string? Source { get; init; }
        public IReadOnlyList<FileItem>? Screenshots { get; init; }
    }
    public sealed record Field(string Key, string Label, string Type, string? Value, IReadOnlyList<FileItem> Files, string? Path, bool IsClaim, Check? Check)
    {
        /// <summary>2026-12-29: the unit's other claims with this bill number (<see cref="Staff.BillUses"/>), null when none.</summary>
        public IReadOnlyList<BillUse>? UsedIn { get; init; }

        /// <summary>2026-12-29: a date that starts on the unit's registration in ZED: that registration day (yyyy-MM-dd), else null.</summary>
        public string? RegisteredOn { get; init; }

        /// <summary>2026-12-30: a document checked only once the assessor opened all its files (false on a claim sent before that rule).</summary>
        public bool OpenFirst { get; init; }

        /// <summary>2026-12-30: the certificate: marked valid with its source of validation and a screenshot.</summary>
        public bool IsCertificate { get; init; }

        /// <summary>2026-12-30 (rule 53): the technology the unit changed in its last correction (the earlier one's name).</summary>
        public string? ChangedFrom { get; init; }
    }
    public sealed record Item(int Index, string? Pick, string? PickName, IReadOnlyList<Field> Fields);
    public sealed record Section(string Key, string Title, bool Repeating, IReadOnlyList<Item> Items);
    public sealed record Totals(decimal Claimed, decimal Verified, decimal Eligible, decimal? SharePercent, decimal? MaxAmount);
    public sealed record HistoryItem(DateTime? On, string Text);

    public sealed record Application(
        int Id, string ZedId, string? UnitName, string? UnitAddress, string SchemeCode, string SchemeName, string? Level, string? LevelName, string? CertNo,
        string Status, decimal? ClaimAmount, decimal? EligibleAmount, decimal? ApprovedAmount, int CorrectionRound, int CorrectionRounds, int CorrectionDays,
        DateTime? CorrectionDueOn, DateTime? SubmittedOn, DateTime? DecidedOn, string? HoldReason, Person? Agency, Person? Assessor,
        DateTime? AssessorAcceptedOn, string? AllotmentType, string? ReasonForRejection, string? AgencyRemarks, string? AccountNo, string? IfscCode,
        string? BranchAddress, string? BankName)
    {
        /// <summary>
        /// 2026-12-29: the unit's registration day from which the certificate and invoice dates were allowed at the final submit.
        /// Null: the claim was sent before that rule, which does not apply to it.
        /// </summary>
        public DateTime? DatesCheckedFrom { get; init; }
    }

    /// <summary>What the signed-in user may do now (the API checks each action again).</summary>
    public sealed record Actions(
        bool Allot = false, bool Hold = false, bool Respond = false, bool Qc = false, bool Accept = false, bool Check = false,
        bool Correction = false, bool Reject = false, bool Recommend = false, int RoundsLeft = 0, int Checked = 0, int Checkable = 0, int NotValid = 0,
        bool OnsiteAllot = false, bool OnsiteRespond = false, bool OnsiteAssessor = false, bool OnsiteQc = false,
        bool CorrectionRejects = false, bool DesktopAssessor = false, bool AdminReject = false);

    public sealed record Detail(Application Application, IReadOnlyList<Section> Sections, Totals Totals, IReadOnlyList<HistoryItem> History, Actions Actions)
    {
        /// <summary>Phase 2: the onsite stage of a Desktop + Onsite application (null for a Desktop one).</summary>
        public global::Zed.Portal.Features.Incentives.Onsite.OnsiteReport? Onsite { get; init; }
    }

    /// <summary>A place in the form the assessor checks: a field with AssessorChecks, or a document / photo with files.</summary>
    public sealed record Checkable(string Path, string Label, string Section, int Index, string Field);

    private static bool IsFile(string type) => type is "document" or "photo";

    /// <summary>The stored file names of a document / photo value (a JSON list of names).</summary>
    public static IReadOnlyList<string> FilesOf(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.TrimStart().StartsWith('[')) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<string?>>(value) ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).ToList();
        }
        catch (JsonException) { return []; }
    }

    private static bool Counted(FormSection s, FormItem item) => item.Saved || !s.Repeating;

    /// <summary>Every place the assessor checks (in the form's order), extra answer sections' documents included.</summary>
    /// <param name="rule">The claim's own rule: with it, what an item picks (the technology) is checked too (2026-12-30, rule 53).</param>
    public static IReadOnlyList<Checkable> CheckablesOf(SchemeDefinition? def, FormAnswers answers, ClaimDocumentRule? rule = null)
    {
        var list = new List<Checkable>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in def?.Form.Sections ?? [])
        {
            known.Add(s.Key);
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            for (var i = 0; i < items.Count; i++)
            {
                if (!Counted(s, items[i])) continue;
                if (ClaimDocumentRule.ChecksPick(rule, s, items[i])) list.Add(new(PathOf(s.Key, i, PickField), PickLabel(s), s.Key, i, PickField));
                foreach (var f in s.Fields)
                {
                    var value = items[i].Values.GetValueOrDefault(f.Key);
                    // Phase 2: in the Desktop + Onsite flow a field checked only at the visit is not checked at the desktop.
                    if (IsFile(f.Type) ? FilesOf(value).Count > 0 : SchemeRules.DesktopChecks(f, def!.Verification.Flow) && (!string.IsNullOrWhiteSpace(value) || f.Required))
                        list.Add(new(PathOf(s.Key, i, f.Key), f.Label, s.Key, i, f.Key));
                }
            }
        }
        foreach (var (key, items) in answers.Sections.Where(kv => !known.Contains(kv.Key)))
            for (var i = 0; i < items.Count; i++)
                foreach (var (field, value) in items[i].Values)
                    if (FilesOf(value).Count > 0) list.Add(new(PathOf(key, i, field), Words(field), key, i, field));
        // 2026-11-20 (the product owner): with the bank block on, the account details (number, IFSC, bank, branch) are checked too,
        // so the assessor can mark them Not valid and the unit corrects them (the applicant side takes the new account then).
        if (def?.Form.Blocks.BankAccount == true)
            list.Add(new(AccountPath, AccountLabel, ApplicantForm.BankSection, 0, ApplicantForm.AccountField));
        return list;
    }

    /// <summary>The check path of the bank account details (ApplicantForm.AccountPath: "_bank/0/account").</summary>
    public static string AccountPath => ApplicantForm.AccountPath;

    /// <summary>The label of the account details' check (the staff page shows it through its Texts key).</summary>
    public const string AccountLabel = "Bank account details";

    /// <summary>The account details as one line: number, IFSC, bank, branch.</summary>
    public static string? AccountText(Row row)
    {
        var parts = new[] { row.AccountNo, row.IfscCode, row.BankName, row.BranchAddress }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>Every stored file name the application refers to (the only files the staff file endpoint serves).</summary>
    public static HashSet<string> AllFiles(FormAnswers answers) =>
        answers.Sections.Values.SelectMany(items => items).SelectMany(i => i.Values.Values).SelectMany(FilesOf).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The verified claim: the claim amounts of the counted items, without an amount the assessor marked not valid.</summary>
    public static decimal Verified(SchemeForm form, FormAnswers answers, IReadOnlyDictionary<string, FieldCheck> checks)
    {
        decimal total = 0;
        foreach (var s in form.Sections)
        {
            var claimKeys = s.Fields.Where(f => f.IsClaim).Select(f => f.Key).ToList();
            if (claimKeys.Count == 0 || !answers.Sections.TryGetValue(s.Key, out var items)) continue;
            for (var i = 0; i < items.Count; i++)
            {
                if (!Counted(s, items[i])) continue;
                foreach (var k in claimKeys)
                {
                    if (checks.TryGetValue(PathOf(s.Key, i, k), out var c) && c.Status == No) continue;
                    if (decimal.TryParse(items[i].Values.GetValueOrDefault(k), NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) total += v;
                }
            }
        }
        return total;
    }

    /// <summary>The grade of the application: the share and cap saved with it, else the scheme's grading for its level / the unit's size.</summary>
    public static async Task<SchemeGrade?> GradeAsync(ISqlExecutor db, SchemeDefinition? def, Row row, ILogger log, CancellationToken ct)
    {
        if (row.SharePercent is { } share && row.MaxAmount is { } max) return new SchemeGrade(row.SchemeLevel ?? "", share, max);
        if (def is null) return null;
        var facts = await SchemeEligibility.FactsAsync(db, row.ZedId?.Trim() ?? "", true, log, ct);
        return SchemeEligibility.Grade(def.Grading, row.SchemeLevel ?? "", facts);
    }

    /// <param name="withOnsite">Phase 2: add the onsite stage (the Master Admin and the onsite agency; the photos under "{fileBase}/{id}/onsite-photos/").</param>
    internal static async Task<Detail> DetailAsync(ISqlExecutor db, SchemeStore store, SchemeCase c, string fileBase, Actions actions, ILogger log, CancellationToken ct,
        bool withOnsite = false)
    {
        var row = c.Row;
        var def = await store.FindAsync(c.Code, ct);
        var answers = row.Answers;
        var checks = c.Checks;
        var unit = await SchemeCases.UnitAsync(db, c.ZedId, ct);
        var agency = c.Agency is null ? null : new Person(c.Agency, (await SchemeCases.UserAsync(db, c.Agency, ct))?.UserName);
        var assessor = c.Assessor is null ? null : new Person(c.Assessor, (await SchemeCases.UserAsync(db, c.Assessor, ct))?.UserName);

        var rule = ClaimDocumentRule.Parse(row.DocumentRule);
        var checkable = CheckablesOf(def, answers, rule).Select(x => x.Path).ToHashSet(StringComparer.Ordinal);

        FileItem File(string name) => FileOf(fileBase, c.Id, name) with { OpenedOn = rule?.OpenedOn(c.Assessor, name) };
        Check? CheckOf(string path) => checks.TryGetValue(path, out var x)
            ? new Check(x.Status, x.Remarks, x.Round, x.By, x.On)
            {
                Source = x.Source,
                Screenshots = x.Screenshots?.Select(n => new FileItem(n, $"{fileBase}/{c.Id}/screenshots/{Uri.EscapeDataString(n)}", SchemeUploads.IsPdf(n))).ToList(),
            }
            : null;

        // 2026-12-29 (the user): the same bill for another certificate is accepted; the staff see at the bill where else it was used.
        var bills = BillUses.Asked(def) ? await BillUses.ReadAsync(db, [c.ZedId], log, ct) : BillUses.None;

        var sections = new List<Section>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in def?.Form.Sections ?? [])
        {
            known.Add(s.Key);
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            var shown = new List<Item>();
            for (var i = 0; i < items.Count; i++)
            {
                if (!Counted(s, items[i])) continue;
                var fields = s.Fields.Select(f =>
                {
                    var value = items[i].Values.GetValueOrDefault(f.Key);
                    var path = PathOf(s.Key, i, f.Key);
                    var files = IsFile(f.Type) ? FilesOf(value).Select(File).ToList() : [];
                    return new Field(f.Key, f.Label, f.Type, IsFile(f.Type) ? null : Display(value), files,
                        checkable.Contains(path) ? path : null, f.IsClaim, CheckOf(path))
                    {
                        UsedIn = f.Unique && f.UniqueWith is not null && bills.Of(def, c.ZedId, c.Id, f.Key, value) is { Count: > 0 } uses ? uses : null,
                        RegisteredOn = SchemeRules.IsFromRegistration(f) ? IsoDay(unit?.RegisteredOn) : null,
                        OpenFirst = rule is not null && files.Count > 0,
                        IsCertificate = files.Count > 0 && rule?.IsCertificate(s.Key, f.Key) == true,
                    };
                }).ToList();
                if (ClaimDocumentRule.ChecksPick(rule, s, items[i]))
                {
                    var path = PathOf(s.Key, i, PickField);
                    fields.Insert(0, new Field(PickField, PickLabel(s), "text", items[i].PickName ?? items[i].Pick, [], path, false, CheckOf(path)) { ChangedFrom = items[i].ChangedFrom });
                }
                shown.Add(new Item(i, items[i].Pick, items[i].PickName, fields));
            }
            sections.Add(new Section(s.Key, s.Title, s.Repeating, shown));
        }
        foreach (var (key, items) in answers.Sections.Where(kv => !known.Contains(kv.Key)))
        {
            var shown = items.Select((item, i) => new Item(i, item.Pick, item.PickName, item.Values.Select(kv =>
            {
                var files = FilesOf(kv.Value);
                var path = PathOf(key, i, kv.Key);
                return new Field(kv.Key, Words(kv.Key), files.Count > 0 ? "document" : "text", files.Count > 0 ? null : Display(kv.Value),
                    files.Select(File).ToList(), checkable.Contains(path) ? path : null, false, CheckOf(path)) { OpenFirst = rule is not null && files.Count > 0 };
            }).ToList())).ToList();
            sections.Add(new Section(key, Words(key), items.Count > 1, shown));
        }
        if (checkable.Contains(AccountPath))
        {
            // The bank block's account details, with their check, in the bank section (added when the answers have none).
            var account = new Field(ApplicantForm.AccountField, AccountLabel, "text", AccountText(row), [], AccountPath, false, CheckOf(AccountPath));
            var at = sections.FindIndex(x => x.Key == ApplicantForm.BankSection);
            if (at < 0) sections.Add(new Section(ApplicantForm.BankSection, Words(ApplicantForm.BankSection), false, [new Item(0, null, null, [account])]));
            else
            {
                var bank = sections[at];
                var items = bank.Items.ToList();
                if (items.Count == 0) items.Add(new Item(0, null, null, [account]));
                else items[0] = items[0] with { Fields = [account, .. items[0].Fields] };
                sections[at] = bank with { Items = items };
            }
        }

        var claimed = def is null ? row.ClaimAmount ?? 0 : answers.Claim(def.Form);
        var verified = def is null ? claimed : Verified(def.Form, answers, checks);
        var grade = await GradeAsync(db, def, row, log, ct);
        var totals = new Totals(claimed, verified, SchemeEligibility.Eligible(verified, grade), grade?.SharePercent, grade?.MaxAmount);

        IReadOnlyList<HistoryItem> history = [];
        try
        {
            history = (await db.QuerySqlAsync<SchemeCases.HistoryRow>(SchemeCases.HistorySql, new { ZedId = Ansi(c.ZedId, 50), Code = Ansi(c.Code, 50) }, ct))
                .Select(h => new HistoryItem(h.CreatedDate, h.Descrip ?? "")).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "History of scheme application {Id} not read", c.Id);
        }

        var app = new Application(c.Id, c.ZedId, unit?.Name, unit?.Address, c.Code, def?.Name ?? c.Code, row.SchemeLevel, LevelName(row.SchemeLevel), row.SchemeCertNo,
            row.Status, row.ClaimAmount, SchemeCases.ParseMoney(c.EligibleAmount), c.ApprovedAmount, c.CorrectionRound ?? 0,
            def?.Verification.CorrectionRounds ?? 0, def?.Verification.CorrectionDays ?? 0, c.CorrectionDueOn, row.SubmittedOn, c.DecidedOn, c.HoldReason,
            agency, assessor, c.AssessorAcceptedOn, c.AllotmentType, c.ReasonForRejection, c.ReasonForRejectionAgency,
            row.AccountNo, row.IfscCode, row.BranchAddress, row.BankName) { DatesCheckedFrom = row.DatesCheckedFrom };
        var onsite = withOnsite && (def?.Verification.Flow == SchemeRules.DesktopOnsite || c.OnsiteAgency is not null || row.VisitStartedOn is not null)
            ? await global::Zed.Portal.Features.Incentives.Onsite.OnsiteReports.BuildAsync(db, def, c, fileBase, log, ct)
            : null;
        return new Detail(app, sections, totals, history, actions) { Onsite = onsite };
    }

    /// <summary>A stored document with its address on the staff pages.</summary>
    internal static FileItem FileOf(string fileBase, int id, string name) => new(name, $"{fileBase}/{id}/files/{Uri.EscapeDataString(name)}", SchemeUploads.IsPdf(name));

    internal static string? IsoDay(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string? Display(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        var v = value.Trim();
        if (v.StartsWith('['))
        {
            try { return string.Join(", ", JsonSerializer.Deserialize<List<string?>>(v)?.Where(x => !string.IsNullOrWhiteSpace(x)) ?? []); }
            catch (JsonException) { /* plain text */ }
        }
        return value;
    }

    private static string Words(string key)
    {
        var s = key.Replace('_', ' ').Trim();
        return s.Length == 0 ? key : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>One of the application's documents, from the unit's scheme upload folder (only names the answers list).</summary>
    internal static IActionResult File(ControllerBase controller, SchemeCase c, string name, IWebHostEnvironment env, PortalOptions portal)
    {
        if (!AllFiles(c.Row.Answers).Contains(name)) return controller.NotFound();
        var full = SchemeUploads.Find(SchemeUploads.StorageRoot(env, portal), c.ZedId, UploadFolder, name);
        return full is null ? controller.NotFound() : SchemeUploads.Serve(controller, full);
    }

    /// <summary>One of the screenshots saved with the claim's checks (only names a check lists).</summary>
    internal static IActionResult Screenshot(ControllerBase controller, SchemeCase c, string name, IWebHostEnvironment env, PortalOptions portal) =>
        c.Checks.Values.Any(x => x.Screenshots?.Contains(name, StringComparer.OrdinalIgnoreCase) == true)
        && ValidationShots.Find(SchemeUploads.StorageRoot(env, portal), c.Id, name) is { } full
            ? SchemeUploads.Serve(controller, full)
            : controller.NotFound();

    /// <summary>A reviewer's text: trimmed, at most <paramref name="max"/> characters, no control characters but new lines.</summary>
    public static string? Text(string? value, int max) => Zed.Portal.Features.Staff.Schemes.SchemeRows.CleanText(value, max);
}
