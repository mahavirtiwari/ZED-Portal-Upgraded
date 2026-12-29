using System.Globalization;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Payments;
using Zed.Portal.Features.Msme.Schemes;
using Zed.Portal.Features.Staff.Schemes;
using static Zed.Portal.Features.Incentives.Applicant.ApplicantForm;
using static Zed.Portal.Features.Incentives.SchemeEligibility;
using Row = Zed.Portal.Features.Incentives.SchemeApplications.Row;

namespace Zed.Portal.Features.Incentives.Applicant;

/// <summary>
/// The applicant side of the incentive schemes (2026-11-20, approved design), shared by the web page
/// (<see cref="MsmeIncentiveSchemesController"/>, sign-in cookie) and the ZED MSME app (<see cref="MsmeAppIncentiveSchemesController"/>,
/// app sign-in token, 2026-11-25): the dashboard tiles of the Admin's schemes (and the Technology Upgradation card's direct
/// scheme, the Financial Assistance card's "Activates after"), and one scheme's page: the draft for the open claim window, the
/// plain sections and the "Add more" items saved one by one, the documents, the bank block, the submission (claim and eligible
/// amount computed here, documents recorded as FinancialAssistancePhotos rows, then <see cref="ISchemeWorkflow.AfterSubmitAsync"/>),
/// and the answers to a correction round. One application in progress per scheme. Every call takes the ZED ID of the caller's
/// sign-in (the cookie or the app token); it never comes from the request.
/// </summary>
public sealed class SchemeApplicantService(
    ISqlExecutor db,
    SchemeStore store,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    IServiceProvider services,
    ILogger<SchemeApplicantService> log)
{
    public const string TuCard = "TECHNOLOGY_UPGRADATION";
    public const string FaCard = "FINANCIAL_ASSISTANCE";

    /// <summary>
    /// Masters → Technologies (main), active ones, of the unit's 2-digit NIC sector when filtered. 2026-11-23 (end-to-end run):
    /// by the code, not the whole text: Masters stores "24-Manufacture of basic metals,25-…" while the unit has
    /// "24 - Manufacture of basic metals", so the old CHARINDEX of the text never matched a technology given sectors.
    /// </summary>
    public const string TechnologiesSql =
        "SELECT TechnologyCode AS Code, TechnologyName AS Name, Description FROM dbo.Technologies WHERE IsActive = 1 AND TechnologyCode IS NOT NULL " +
        "AND (@Filter = 0 OR Sectors IS NULL OR LTRIM(RTRIM(Sectors)) = '' " +
        "OR (@Sector IS NOT NULL AND ',' + REPLACE(Sectors, ' ', '') LIKE '%,' + @Sector + '-%')) ORDER BY OrderNo, TechnologyCode;";

    /// <summary>The 2-digit NIC code at the start of the unit's sector ("24 - Manufacture of basic metals" → "24"), or null.</summary>
    public static string? SectorCode(string? twoDigitActivity) =>
        twoDigitActivity is null ? null
        : System.Text.RegularExpressions.Regex.Match(twoDigitActivity, @"^\s*(\d{1,4})") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The answers of a draft (or of an application in correction).</summary>
    public const string SaveAnswersSql =
        "UPDATE dbo.FinancialAssistance SET FormAnswers = @FormAnswers WHERE Id = @Id AND ZedId = @ZedId AND SchemeStatus = @Status;";

    /// <summary>2026-12-18: a draft's bank account and cancelled cheque (kept until the submission sends them again).</summary>
    public const string SaveBankSql =
        "UPDATE dbo.FinancialAssistance SET FormAnswers = @FormAnswers, AccountNo = @AccountNo, IfscCode = @IfscCode, " +
        "BranchAddress = @BranchAddress, BankName = @BankName WHERE Id = @Id AND ZedId = @ZedId AND SchemeStatus = 'Draft';";

    /// <summary>The documents of an application as FinancialAssistancePhotos rows (replaced as a whole), from a JSON list.</summary>
    private const string PhotosSql =
        "DELETE FROM dbo.FinancialAssistancePhotos WHERE FinancialAssistanceId = @Id AND CertificationType = @SchemeCode;\n" +
        "INSERT INTO dbo.FinancialAssistancePhotos (ZedId, PhotoId, Name, TimeStamp, Latitude, Longitude, PhotoType, CreatedDate, CertificationType, FinancialAssistanceId) " +
        "SELECT @ZedId, d.PhotoId, d.Name, d.TimeStamp, ' ', ' ', d.PhotoType, GETDATE(), @SchemeCode, @Id " +
        "FROM OPENJSON(@Documents) WITH (PhotoId varchar(50) '$.photoId', Name varchar(200) '$.name', TimeStamp varchar(50) '$.timeStamp', PhotoType varchar(50) '$.photoType') d;";

    /// <summary>Submits a draft: answers, the window's level / certificate / grade, the amounts, the bank account and the documents.</summary>
    public const string SubmitSql =
        "SET XACT_ABORT ON;\nBEGIN TRAN;\n" +
        "UPDATE dbo.FinancialAssistance SET FormAnswers = @FormAnswers, SchemeStatus = 'Submitted', VerificationStatus = 1, SubmittedOn = GETDATE(), " +
        "SchemeLevel = @SchemeLevel, SchemeCertNo = @SchemeCertNo, SharePercent = @SharePercent, MaxAmount = @MaxAmount, " +
        "ClaimAmount = @ClaimAmount, AmountPaid = @AmountPaid, EligibleAmount = @EligibleAmount, " +
        "AccountNo = @AccountNo, IfscCode = @IfscCode, BranchAddress = @BranchAddress, BankName = @BankName, CorrectionRound = 0, " +
        "RegistrationDatesConfirmedOn = CASE WHEN @DatesConfirmed = 1 THEN GETDATE() END " +
        "WHERE Id = @Id AND ZedId = @ZedId AND SchemeStatus = 'Draft';\n" +
        "DECLARE @Updated int = @@ROWCOUNT;\nIF @Updated = 1\nBEGIN\n" + PhotosSql + "\nEND\nCOMMIT;\nSELECT @Updated;";

    /// <summary>Answers a correction round: back to the assessor (Verifying), the corrected answers, account and documents.</summary>
    public const string CorrectionSql =
        "SET XACT_ABORT ON;\nBEGIN TRAN;\n" +
        "UPDATE dbo.FinancialAssistance SET FormAnswers = @FormAnswers, SchemeStatus = 'Verifying', VerificationStatus = 2, " +
        "ClaimAmount = @ClaimAmount, AmountPaid = @AmountPaid, EligibleAmount = ISNULL(@EligibleAmount, EligibleAmount), " +
        "AccountNo = @AccountNo, IfscCode = @IfscCode, BranchAddress = @BranchAddress, BankName = @BankName " +
        "WHERE Id = @Id AND ZedId = @ZedId AND SchemeStatus = 'Correction';\n" +
        "DECLARE @Updated int = @@ROWCOUNT;\nIF @Updated = 1\nBEGIN\n" + PhotosSql + "\nEND\nCOMMIT;\nSELECT @Updated;";

    /// <summary>The Financial Assistance field the legacy applications' invoice numbers (FinancialAssistance.InvoiceNo) are compared with.</summary>
    public const string LegacyInvoiceField = "invoice_no";

    // ----- outcomes -----

    /// <summary>Why a call is refused: the scheme (or the unit) is not there, or a sentence for the applicant.</summary>
    public readonly record struct Failure(string? Problem, bool Missing);

    /// <summary>A call's answer, or why it is refused (<see cref="Failure"/>).</summary>
    public readonly record struct Outcome<T>(T? Value, string? Problem, bool Missing) where T : class
    {
        public static implicit operator Outcome<T>(T value) => new(value, null, false);

        public static implicit operator Outcome<T>(Failure f) => new(null, f.Problem, f.Missing);
    }

    private static readonly Failure NotFound = new(null, true);

    private static Failure Fail(string problem) => new(problem, false);

    // ----- responses -----

    public sealed record GradeDto(decimal SharePercent, decimal MaxAmount);

    /// <summary>A dashboard tile of a scheme.</summary>
    /// <param name="State">locked, open, progress, onhold or availed.</param>
    /// <param name="Note">Why it is locked (a reason key: notEligible, notCertified, levelNotCovered, handholding).</param>
    /// <param name="CertificateLevel">2026-12-29: the level of the unit's current certificate, for the reasons that name it.</param>
    public sealed record SchemeTileDto(string Code, string Title, string? Highlight, string? Details, string Icon, string State, string? Note,
        string? Message, int? ApplicationId, string? Status, string? Level, GradeDto? Grade, string ActivationMode, IReadOnlyList<string> ActivationLevels,
        string? CertificateLevel = null);

    /// <param name="Direct">The card opens the direct scheme (no consultant's recommendation needed).</param>
    /// <param name="Scheme">The direct scheme's tile: while the card is direct, or (the card back on the recommendation) while the
    /// unit's application of the direct scheme is not final.</param>
    /// <param name="Legacy">A consultant-recommended Technology Upgradation application of the unit is in progress (the old page).</param>
    public sealed record TuDto(bool Direct, SchemeTileDto? Scheme, bool Legacy = false);

    /// <param name="Scheme">2026-11-20: the Financial Assistance scheme's tile (<see cref="SchemeTemplates.FaCode"/>), the card opens it.</param>
    /// <param name="Legacy">An application made before the framework is in progress: the card shows it and opens the old page.</param>
    public sealed record FaDto(SchemeTileDto? Scheme, bool Legacy);

    public sealed record DashboardDto(IReadOnlyList<SchemeTileDto> Schemes, TuDto Tu, FaDto Fa);

    /// <param name="Disclaimer">The scheme's own disclaimer (plain text), or null: the global Texts wording.</param>
    public sealed record SchemeDto(string Code, string Name, SchemeCard Card, SchemeBlocks Blocks, IReadOnlyList<FormSection> Sections,
        IReadOnlyList<DocumentRule> Rules, SchemeGrading Grading, string ActivationMode, IReadOnlyList<string> ActivationLevels, int CorrectionRounds, int CorrectionDays,
        string? Disclaimer = null, string? Instructions = null, string? Declaration = null);

    public sealed record WindowDto(string Level, string CertRef, string? OpenedOn, GradeDto? Grade);

    public sealed record CheckDto(string Path, string? Remarks);

    public sealed record AccountDto(string? AccountNo, string? IfscCode, string? BranchAddress, string? BankName);

    /// <param name="Checks">During a correction round: the answers and documents the assessor found not valid, with the remarks.</param>
    /// <param name="CorrectionOpen">A correction round is open and not past its date.</param>
    public sealed record ApplicationDto(int Id, string Status, string? Level, FormAnswers Answers, IReadOnlyList<CheckDto> Checks,
        decimal ClaimAmount, decimal EligibleAmount, decimal? ApprovedAmount, decimal? SharePercent, decimal? MaxAmount,
        int? CorrectionRound, string? CorrectionDueOn, bool CorrectionOpen, string? SubmittedOn, string? DecidedOn, string? Reason, string? HoldReason,
        AccountDto? Account, string? HoldKind = null);

    public sealed record HistoryDto(int Id, string? Date, string Status, string? Level, decimal? Amount, string? Reason);

    /// <param name="RegisteredOn">2026-12-29: the unit's registration day in ZED, when the form has dates that must be after it. Null: no such
    /// date, the day is unknown, or the claim in correction was submitted before the rule (its dates are then not limited by it).</param>
    public sealed record PageDto(SchemeDto Scheme, Dictionary<string, object?> Unit, WindowDto? Window, string State, string? Note, bool CanApply,
        string? Message, ApplicationDto? Application, IReadOnlyDictionary<string, IReadOnlyList<PickEntry>> Picks, IReadOnlyList<HistoryDto> History,
        string? CertificateLevel = null, string? RegisteredOn = null);

    public sealed record UploadDto(string FileName, bool IsPdf, string Url);

    // ----- requests -----

    public sealed record SectionRequest(Dictionary<string, string?>? Values);

    public sealed record ItemRequest(string? Pick, Dictionary<string, string?>? Values);

    /// <param name="DatesConfirmed">2026-12-29: the tick that the certificate and invoice dates are after the unit's registration in ZED
    /// (asked when <see cref="SchemeRules.AsksRegistration"/>). Null: sent by a ZED MSME app or a page older than the tick.</param>
    public sealed record SubmitRequest(SchemeAccount? Account, IReadOnlyList<string>? Cheque, bool UnitConfirmed, bool Declaration, bool? DatesConfirmed = null);

    /// <summary>The final submit without the date tick.</summary>
    public const string DatesNotConfirmed = "Please confirm that the certificate, testing and invoice/bill dates are after the registration of your unit in ZED.";

    /// <summary>The final submit of an app or page that does not know the date tick yet.</summary>
    public const string DatesTickMissing = "One more confirmation (the dates are after your registration in ZED) is now needed. " +
        "Please update the ZED MSME app to the latest version, or refresh this page on the website, and submit again. Your application is saved.";

    public sealed record CorrectionRequest(SchemeAccount? Account, IReadOnlyList<string>? Cheque);

    // ----- dashboard -----

    /// <summary>
    /// The schemes' tiles, the Financial Assistance card's scheme (2026-11-20) and the Technology Upgradation card's direct scheme,
    /// with the legacy applications in progress the two cards open instead.
    /// </summary>
    public async Task<Outcome<DashboardDto>> DashboardAsync(string zedId, CancellationToken ct)
    {
        var unit = await SchemeUnit.LoadAsync(db, zedId, ct);
        if (unit is null) return NotFound;
        var facts = await FactsAsync(db, zedId, unit.EligibleForBenefits, log, ct, unit.EligibleForFinancial, legacy: true);
        var all = await store.EnsureBuiltInAsync(ct);
        var tu = (await store.CardSettingsAsync(ct)).GetValueOrDefault(TuCard);
        var directCode = SchemeStore.DirectCodeOf(tu);
        var apps = await db.QuerySqlAsync<Row>(SchemeApplications.AllOfUnitSql, new { ZedId = SchemeApplications.Ansi(zedId, 50) }, ct);
        List<Row> AppsOf(string code) => apps.Where(a => SchemeStore.Same(a.SchemeCode, code)).ToList();

        // The two built-in schemes appear on their cards, never as tiles of their own.
        var tiles = all.Where(d => d.Active && !SchemeStore.Same(d.Code, SchemeTemplates.FaCode) && !SchemeStore.Same(d.Code, directCode))
            .OrderBy(d => d.OrderNo).Select(d => Tile(d, facts, AppsOf(d.Code))).ToList();

        var fa = all.FirstOrDefault(d => SchemeStore.Same(d.Code, SchemeTemplates.FaCode));
        var faApps = fa is null ? new List<Row>() : AppsOf(fa.Code);
        var faTile = fa is not null && (fa.Active || faApps.Count > 0) ? Tile(fa, facts, faApps, LegacyKind.FinancialAssistance, fa.Active) : null;
        var faLegacy = facts.LegacyFa.Any(c => c.InProgress) && faTile?.State is not (ApplicantState.Progress or ApplicantState.OnHold);

        var direct = tu?.Direct == true;
        var tuDef = all.FirstOrDefault(d => SchemeStore.Same(d.Code, directCode));
        var tuApps = tuDef is null ? new List<Row>() : AppsOf(tuDef.Code);
        // Card on the recommendation again: a direct application not final (a draft too) still shows, to be continued.
        var tuShown = tuDef is not null && (direct ? tuDef.Active || tuApps.Count > 0 : tuApps.Any(a => !SchemeApplications.Final.Contains(a.Status)));
        var tuTile = tuShown ? Tile(tuDef!, facts, tuApps, LegacyKind.TechnologyUpgradation, direct && tuDef!.Active) : null;
        var tuLegacy = facts.LegacyTu.Any(c => c.InProgress) && tuTile?.State is not (ApplicantState.Progress or ApplicantState.OnHold);

        return new DashboardDto(tiles, new TuDto(direct, tuTile, tuLegacy), new FaDto(faTile, faLegacy));
    }

    private static SchemeTileDto Tile(SchemeDefinition d, UnitFacts facts, IReadOnlyList<Row> apps, LegacyKind legacy = LegacyKind.None, bool offered = true)
    {
        var s = ApplicantState.Of(d, facts, apps, legacy, offered);
        var grade = s.Window?.Grade is { } g ? new GradeDto(g.SharePercent, g.MaxAmount) : null;
        return new SchemeTileDto(d.Code, d.Card.Title, d.Card.Highlight, d.Card.Details, d.Card.Icon, s.State, s.Note,
            s.State == ApplicantState.Locked ? ApplicantState.LockedMessage(s.Note, d.Activation, facts.Current) : null,
            s.Application?.Id, s.Application?.Status, s.Application?.SchemeLevel ?? s.Window?.Level, grade, d.Activation.Mode, d.Activation.Levels,
            LevelRegistry.Canonical(facts.Current?.Certification));
    }

    // ----- the page -----

    /// <summary>The scheme's form, the unit, the claim window, the application and its history.</summary>
    public async Task<Outcome<PageDto>> PageAsync(string zedId, string code, CancellationToken ct)
    {
        var (c, error) = await LoadAsync(zedId, code, ct);
        return c is null ? error!.Value : await PageOfAsync(c, ct);
    }

    /// <summary>Starts (or returns) the application of the open claim window.</summary>
    public async Task<Outcome<PageDto>> DraftAsync(string zedId, string code, CancellationToken ct)
    {
        await using (await SchemeLocks.EnterAsync(db, ct))
        {
            var (c, error) = await LoadAsync(zedId, code, ct);
            if (c is null) return error!.Value;
            var s = c.Standing;
            if (s.State != ApplicantState.Open || s.Window is not { } w) return Fail(Refusal(c));
            if (s.Draft is null)
            {
                var id = (await db.QuerySqlAsync<int>(SchemeApplications.InsertDraftSql, new
                {
                    ZedId = SchemeApplications.Ansi(zedId, 50), SchemeCode = SchemeApplications.Ansi(c.Def.Code, 40),
                    SchemeLevel = SchemeApplications.Ansi(w.Level, 50), SchemeCertNo = SchemeApplications.Ansi(w.CertRef, 100),
                    FormAnswers = new FormAnswers().Serialize(), SharePercent = w.Grade?.SharePercent, MaxAmount = w.Grade?.MaxAmount,
                }, ct)).FirstOrDefault();
                log.LogInformation("Scheme {Code}: draft {Id} started by {ZedId} for {Level}/{Cert}", c.Def.Code, id, zedId, w.Level, w.CertRef);
            }
            (c, error) = await LoadAsync(zedId, code, ct);
            return c is null ? error!.Value : await PageOfAsync(c, ct);
        }
    }

    /// <summary>A plain section's values, checked as a whole.</summary>
    public Task<Outcome<PageDto>> SaveSectionAsync(string zedId, string code, string section, SectionRequest req, CancellationToken ct) =>
        SaveItemAsync(zedId, code, section, 0, new ItemRequest(null, req.Values), repeating: false, ct);

    /// <summary>An "Add more" item (index = count: a new one).</summary>
    public Task<Outcome<PageDto>> SaveItemAsync(string zedId, string code, string section, int index, ItemRequest req, CancellationToken ct) =>
        SaveItemAsync(zedId, code, section, index, req, repeating: true, ct);

    private async Task<Outcome<PageDto>> SaveItemAsync(string zedId, string code, string sectionKey, int index, ItemRequest req, bool repeating, CancellationToken ct)
    {
        await using (await SchemeLocks.EnterAsync(db, ct))
        {
            var (c, error) = await LoadAsync(zedId, code, ct);
            if (c is null) return error!.Value;
            var s = c.Def.Form.Sections.FirstOrDefault(x => x.Key == sectionKey);
            if (s is null || s.Repeating != repeating) return NotFound;
            var (app, refusal) = Editable(c);
            if (app is null) return Fail(refusal!);
            var correction = app.Status == SchemeApplications.Correction;

            var answers = app.Answers;
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            if (index < 0 || index > items.Count || (correction && index >= items.Count)) return Fail("Invalid item.");
            if (repeating && index >= s.MaxItems) return Fail($"\"{s.Title}\": at most {s.MaxItems}.");

            var input = new FormItem { Pick = req.Pick, Values = req.Values ?? new() };
            if (correction)
            {
                // Only the answers the assessor found not valid change; the others stay as submitted.
                var notValid = NotValidPaths(app);
                var old = items[index];
                var values = new Dictionary<string, string?>(old.Values);
                foreach (var f in s.Fields)
                    if (notValid.Contains(SchemeApplications.PathOf(s.Key, index, f.Key)) && input.Values.TryGetValue(f.Key, out var v)) values[f.Key] = v;
                var pickAllowed = notValid.Contains(SchemeApplications.PathOf(s.Key, index, PickField));
                input = new FormItem { Pick = pickAllowed ? input.Pick : old.Pick, PickName = old.PickName, Values = values };
            }

            var picks = await PicksAsync(c, s, ct);
            var (item, problem) = ApplicantForm.Item(c.Def.Form, s, input, answers, index, ContextOf(c, app), picks);
            if (problem is not null) return Fail(problem);
            var list = new List<FormItem>(items);
            var before = index < list.Count ? list[index] : null;
            if (index == list.Count) list.Add(item!); else list[index] = item!;
            answers.Sections[s.Key] = list;
            ApplicantForm.Relink(c.Def.Form, answers, s.Key, before, item!);
            if (DuplicateProblem(c, app, answers, s.Key, index) is { } used) return Fail(used);
            await SaveAnswersAsync(c, app, answers, ct);
            (c, error) = await LoadAsync(zedId, code, ct);
            return c is null ? error!.Value : await PageOfAsync(c, ct);
        }
    }

    /// <summary>Removes an "Add more" item of the draft.</summary>
    public async Task<Outcome<PageDto>> RemoveItemAsync(string zedId, string code, string section, int index, CancellationToken ct)
    {
        await using (await SchemeLocks.EnterAsync(db, ct))
        {
            var (c, error) = await LoadAsync(zedId, code, ct);
            if (c is null) return error!.Value;
            var s = c.Def.Form.Sections.FirstOrDefault(x => x.Key == section && x.Repeating);
            if (s is null) return NotFound;
            var (app, refusal) = Editable(c);
            if (app is null) return Fail(refusal!);
            if (app.Status != SchemeApplications.Draft) return Fail("An item cannot be removed after submission.");
            var answers = app.Answers;
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            if (index < 0 || index >= items.Count) return Fail("Invalid item.");
            answers.Sections[s.Key] = items.Where((_, i) => i != index).ToList();
            await SaveAnswersAsync(c, app, answers, ct);
            (c, error) = await LoadAsync(zedId, code, ct);
            return c is null ? error!.Value : await PageOfAsync(c, ct);
        }
    }

    /// <summary>
    /// One document of a field (or the cancelled cheque: section "_bank", field "cheque"), PDF / JPEG / PNG up to 5 MB (a photo
    /// field: JPEG / PNG). The page then saves the item with the returned name. <paramref name="fileUrl"/> gives the address the
    /// caller serves the file at (scheme code, file name).
    /// </summary>
    public async Task<Outcome<UploadDto>> UploadAsync(string zedId, string code, string? section, int? item, string? field, IFormFile? file,
        Func<string, string, string> fileUrl, CancellationToken ct)
    {
        if (file is null || await SchemeUploads.KindAsync(file, ct) is not { } ext)
            return Fail("Please upload valid document (PDF / JPG / PNG, less than 5 MB).");
        var (c, error) = await LoadAsync(zedId, code, ct);
        if (c is null) return error!.Value;
        var (app, refusal) = Editable(c);
        if (app is null) return Fail(refusal!);

        var index = item ?? 0;
        string path;
        if (section == BankSection && field == ChequeField && c.Def.Form.Blocks.BankAccount)
        {
            path = ChequePath;
        }
        else
        {
            var s = c.Def.Form.Sections.FirstOrDefault(x => x.Key == section);
            var f = s?.Fields.FirstOrDefault(x => x.Key == field && IsDocument(x));
            if (s is null || f is null || index < 0 || index >= (s.Repeating ? s.MaxItems : 1)) return Fail("Invalid document.");
            if (f.Type == "photo" && ext == ".pdf") return Fail("Please upload a photo (JPG / PNG, less than 5 MB).");
            // 2026-12-09: the field's own size limit (Admin → Incentive Schemes → field → Size of each file).
            if (f.MaxFileMb is { } mb && file.Length > mb * 1024L * 1024L) return Fail($"Please upload a file of at most {mb} MB.");
            path = SchemeApplications.PathOf(s.Key, index, f.Key);
        }
        if (app.Status == SchemeApplications.Correction && !NotValidPaths(app).Contains(path))
            return Fail("Only the documents marked not valid can be uploaded again.");

        var root = SchemeUploads.StorageRoot(env, portal.Value);
        var name = await SchemeUploads.SaveAsync(root, zedId, Folder, file, ext, ct);
        if (name is null) return Fail("The document could not be saved. Please try again.");
        log.LogInformation("Scheme {Code} document {Name} ({Path}) uploaded by {ZedId}", c.Def.Code, name, path, zedId);
        return new UploadDto(name, SchemeUploads.IsPdf(name), fileUrl(c.Def.Code, name));
    }

    /// <summary>The full path of one of the unit's own scheme documents, or null.</summary>
    public string? DocumentPath(string zedId, string name) => SchemeUploads.Find(SchemeUploads.StorageRoot(env, portal.Value), zedId, Folder, name);

    /// <summary>
    /// 2026-12-18 (FA end-to-end check: the bank block's "Save &amp; next" kept the account only in the page, so it was asked again on
    /// every visit): the draft's bank account and cancelled cheque, checked as at the submission and kept until then.
    /// </summary>
    public async Task<Outcome<PageDto>> SaveBankAsync(string zedId, string code, CorrectionRequest req, CancellationToken ct)
    {
        await using (await SchemeLocks.EnterAsync(db, ct))
        {
            var (c, error) = await LoadAsync(zedId, code, ct);
            if (c is null) return error!.Value;
            if (!c.Def.Form.Blocks.BankAccount) return NotFound;
            var (app, refusal) = Editable(c);
            if (app is null) return Fail(refusal!);
            if (app.Status != SchemeApplications.Draft) return Fail("The account details can be changed here only before submission.");
            if (MsmeFinancialAssistanceController.AccountProblem(req.Account) is { } bad) return Fail(bad);
            if (ChequeProblem(req.Cheque, ContextOf(c, app)) is { } cheque) return Fail(cheque);
            var account = req.Account!;
            var answers = app.Answers;
            answers.Sections[BankSection] = [new FormItem { Values = new() { [ChequeField] = ListValue(req.Cheque!) }, Saved = true }];
            await db.ExecuteSqlAsync(SaveBankSql, new
            {
                app.Id, ZedId = SchemeApplications.Ansi(zedId, 50), FormAnswers = answers.Serialize(),
                AccountNo = SchemeApplications.Ansi(account.AccountNo?.Trim(), 50),
                IfscCode = SchemeApplications.Ansi(account.IfscCode?.Trim().ToUpperInvariant(), 50),
                BranchAddress = SchemeApplications.Ansi(SchemeInput.Text(account.BranchAddress, 500), 2000),
                BankName = SchemeApplications.Ansi(SchemeInput.Text(account.BankName, 200), 200),
            }, ct);
            (c, error) = await LoadAsync(zedId, code, ct);
            return c is null ? error!.Value : await PageOfAsync(c, ct);
        }
    }

    /// <summary>The whole form checked, the amounts computed, then the staff workflow.</summary>
    public async Task<Outcome<PageDto>> SubmitAsync(string zedId, string code, SubmitRequest req, CancellationToken ct)
    {
        int id;
        await using (await SchemeLocks.EnterAsync(db, ct))
        {
            var (c, error) = await LoadAsync(zedId, code, ct);
            if (c is null) return error!.Value;
            var app = c.Standing.Draft;
            if (c.Standing.State != ApplicantState.Open || c.Standing.Window is not { } w || app is null)
                return Fail(app is null && c.Standing.State == ApplicantState.Open ? "Please fill in the application first." : Refusal(c));
            var blocks = c.Def.Form.Blocks;
            if (blocks.UnitConfirm && !req.UnitConfirmed) return Fail("Please confirm the unit details.");

            var ctx = ContextOf(c, app);
            var answers = app.Answers;
            SchemeAccount? account = null;
            if (blocks.BankAccount)
            {
                if (MsmeFinancialAssistanceController.AccountProblem(req.Account) is { } bad) return Fail(bad);
                if (ChequeProblem(req.Cheque, ctx) is { } cheque) return Fail(cheque);
                account = req.Account;
                answers.Sections[BankSection] = [new FormItem { Values = new() { [ChequeField] = ListValue(req.Cheque!) }, Saved = true }];
            }
            if (blocks.Declaration && !req.Declaration) return Fail("Please accept the declaration.");
            var asksDates = SchemeRules.AsksRegistration(c.Def.Form);
            if (asksDates && req.DatesConfirmed != true) return Fail(req.DatesConfirmed is null ? DatesTickMissing : DatesNotConfirmed);

            var (clean, problem) = Check(c.Def.Form, answers, ctx);
            if (problem is not null) return Fail(problem);
            if (DuplicateProblem(c, app, clean!) is { } used) return Fail(used);
            // The state refuses a window without a grade (notGraded); checked again so a claim is never stored at Rs. 0.
            if (w.Grade is null) return Fail(ApplicantState.LockedMessage("notGraded", c.Def.Activation));
            var claim = clean!.Claim(c.Def.Form);
            var eligible = Eligible(claim, w.Grade);
            var updated = (await db.QuerySqlAsync<int>(SubmitSql, new
            {
                app.Id, ZedId = SchemeApplications.Ansi(zedId, 50), SchemeCode = SchemeApplications.Ansi(c.Def.Code, 40),
                FormAnswers = clean.Serialize(), SchemeLevel = SchemeApplications.Ansi(w.Level, 50), SchemeCertNo = SchemeApplications.Ansi(w.CertRef, 100),
                SharePercent = w.Grade?.SharePercent, MaxAmount = w.Grade?.MaxAmount, ClaimAmount = claim,
                AmountPaid = SchemeApplications.Ansi(Money(claim), 50), EligibleAmount = SchemeApplications.Ansi(Money(eligible), 50),
                AccountNo = SchemeApplications.Ansi(account?.AccountNo?.Trim(), 50),
                IfscCode = SchemeApplications.Ansi(account?.IfscCode?.Trim().ToUpperInvariant(), 50),
                BranchAddress = SchemeApplications.Ansi(account is null ? null : SchemeInput.Text(account.BranchAddress, 500), 2000),
                BankName = SchemeApplications.Ansi(account is null ? null : SchemeInput.Text(account.BankName, 200), 200),
                Documents = DocumentsJson(c, clean), DatesConfirmed = asksDates,
            }, ct)).FirstOrDefault();
            if (updated != 1) return Fail("The application could not be submitted. It may already have been submitted.");
            id = app.Id;
            log.LogInformation("Scheme {Code}: application {Id} submitted by {ZedId} for {Level}/{Cert}: claim {Claim}, eligible {Eligible}",
                c.Def.Code, id, zedId, w.Level, w.CertRef, claim, eligible);
        }

        if (services.GetService<ISchemeWorkflow>() is { } workflow)
        {
            try { await workflow.AfterSubmitAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Scheme workflow after the submission of {Id} failed", id); }
        }
        return await PageAsync(zedId, code, ct);
    }

    /// <summary>
    /// The corrected answers (saved by the section / item saves) go back to the assessor; the bank account and the cancelled cheque
    /// change here when they were found not valid. Refused after the round's date.
    /// </summary>
    public async Task<Outcome<PageDto>> CorrectionAsync(string zedId, string code, CorrectionRequest req, CancellationToken ct)
    {
        int id;
        await using (await SchemeLocks.EnterAsync(db, ct))
        {
            var (c, error) = await LoadAsync(zedId, code, ct);
            if (c is null) return error!.Value;
            var (app, refusal) = Editable(c);
            if (app is null) return Fail(refusal!);
            if (app.Status != SchemeApplications.Correction) return Fail("No correction is asked for this application.");

            var notValid = NotValidPaths(app);
            var ctx = ContextOf(c, app);
            var answers = app.Answers;
            var account = new SchemeAccount(app.AccountNo, app.AccountNo, app.IfscCode, app.BranchAddress, app.BankName);
            if (notValid.Contains(AccountPath) && req.Account is not null)
            {
                if (MsmeFinancialAssistanceController.AccountProblem(req.Account) is { } bad) return Fail(bad);
                account = req.Account;
            }
            if (notValid.Contains(ChequePath) && req.Cheque is not null)
            {
                if (ChequeProblem(req.Cheque, ctx) is { } cheque) return Fail(cheque);
                answers.Sections[BankSection] = [new FormItem { Values = new() { [ChequeField] = ListValue(req.Cheque) }, Saved = true }];
            }

            var (clean, problem) = Check(c.Def.Form, answers, ctx, correction: true);
            if (problem is not null) return Fail(problem);
            // 2026-12-29: a corrected certificate number can make a pair already claimed (its section's save does not look at the bills).
            if (DuplicateProblem(c, app, clean!, pairsOnly: true) is { } used) return Fail(used);
            // 2026-12-13 (code review): a corrected amount changes the stored claim and eligible amounts too, as at the submission
            // (the grade stored then); the dashboards, the mails and the page read them.
            var claim = clean!.Claim(c.Def.Form);
            var grade = app.SharePercent is { } share ? new SchemeGrade(app.SchemeLevel ?? "", share, app.MaxAmount ?? SchemeRules.AmountCeiling) : null;
            var updated = (await db.QuerySqlAsync<int>(CorrectionSql, new
            {
                app.Id, ZedId = SchemeApplications.Ansi(zedId, 50), SchemeCode = SchemeApplications.Ansi(c.Def.Code, 40), FormAnswers = clean.Serialize(),
                ClaimAmount = claim, AmountPaid = SchemeApplications.Ansi(Money(claim), 50),
                EligibleAmount = SchemeApplications.Ansi(grade is null ? null : Money(Eligible(claim, grade)), 50),
                AccountNo = SchemeApplications.Ansi(account.AccountNo?.Trim(), 50), IfscCode = SchemeApplications.Ansi(account.IfscCode?.Trim().ToUpperInvariant(), 50),
                BranchAddress = SchemeApplications.Ansi(account.BranchAddress?.Trim(), 2000), BankName = SchemeApplications.Ansi(account.BankName?.Trim(), 200),
                Documents = DocumentsJson(c, clean),
            }, ct)).FirstOrDefault();
            if (updated != 1) return Fail("The corrections could not be submitted. Please refresh the page.");
            id = app.Id;
            log.LogInformation("Scheme {Code}: corrections of {Id} (round {Round}) submitted by {ZedId}", c.Def.Code, id, app.CorrectionRound, zedId);
        }

        if (services.GetService<ISchemeWorkflow>() is { } workflow)
        {
            try { await workflow.AfterCorrectionAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Scheme workflow after the corrections of {Id} failed", id); }
        }
        return await PageAsync(zedId, code, ct);
    }

    // ----- helpers -----

    private sealed record Ctx(string ZedId, SchemeDefinition Def, SchemeUnit Unit, UnitFacts Facts, IReadOnlyList<Row> Apps, ApplicantState.Standing Standing,
        LegacyKind Legacy = LegacyKind.None);

    private async Task<(Ctx? Ctx, Failure? Error)> LoadAsync(string zedId, string code, CancellationToken ct)
    {
        var def = (await store.EnsureBuiltInAsync(ct)).FirstOrDefault(d => SchemeStore.Same(d.Code, code));
        if (def is null) return (null, NotFound);
        var unit = await SchemeUnit.LoadAsync(db, zedId, ct);
        if (unit is null) return (null, NotFound);
        var apps = await SchemeApplications.OfUnitAsync(db, zedId, def.Code, ct);
        // An inactive scheme, or the direct Technology Upgradation scheme while the card needs the recommendation, takes no new
        // application: it shows only the applications already made (a draft or one in progress continues).
        var tu = (await store.CardSettingsAsync(ct)).GetValueOrDefault(TuCard);
        var isDirect = SchemeStore.Same(def.Code, SchemeStore.DirectCodeOf(tu));
        var offered = def.Active && (!isDirect || tu?.Direct == true);
        if (apps.Count == 0 && !offered) return (null, NotFound);
        var legacy = SchemeStore.Same(def.Code, SchemeTemplates.FaCode) ? LegacyKind.FinancialAssistance
            : isDirect ? LegacyKind.TechnologyUpgradation : LegacyKind.None;
        var facts = await FactsAsync(db, zedId, unit.EligibleForBenefits, log, ct, unit.EligibleForFinancial, legacy: legacy != LegacyKind.None);
        return (new Ctx(zedId, def, unit, facts, apps, ApplicantState.Of(def, facts, apps, legacy, offered), legacy), null);
    }

    /// <summary>
    /// A unique value of the answers (of one item, or of all) already used in the unit's other applications, or a certificate and
    /// bill given twice in this one. In a correction round a pair the unit cannot change is not asked again.
    /// </summary>
    private static string? DuplicateProblem(Ctx c, Row app, FormAnswers answers, string? section = null, int? index = null, bool pairsOnly = false)
    {
        var form = c.Def.Form;
        var pairs = app.Status != SchemeApplications.Correction || PairMayChange(form, NotValidPaths(app));
        var mine = UniqueValues(form, answers, section, index).Where(u => u.With is null ? !pairsOnly : pairs).ToList();
        return UniqueProblem(mine, Taken(c, app)) ?? (pairs ? RepeatedPair(form, answers, section) : null);
    }

    /// <summary>
    /// The values of the scheme's unique fields already used: in the unit's other applications of the scheme that are not
    /// rejected, and (Financial Assistance) the certificate and invoice numbers of its applications made before the framework.
    /// A certificate and bill of a draft never submitted were not claimed, so they are not counted (2026-12-29).
    /// </summary>
    private static IEnumerable<TakenValue> Taken(Ctx c, Row app)
    {
        foreach (var other in c.Apps.Where(a => a.Id != app.Id && a.Status != SchemeApplications.Rejected))
            foreach (var u in UniqueValues(c.Def.Form, other.Answers).Where(u => u.With is null || other.Status != SchemeApplications.Draft))
                yield return new TakenValue(u.Field.Key, u.Value, $"your application no. {other.Id}", u.WithValue);
        if (c.Legacy == LegacyKind.FinancialAssistance)
            foreach (var l in c.Facts.LegacyFa.Where(l => !string.IsNullOrWhiteSpace(l.InvoiceNo)))
                yield return new TakenValue(LegacyInvoiceField, l.InvoiceNo!, $"your earlier Financial Assistance application no. {l.Id}", l.CertificateNo);
    }

    /// <summary>The application the applicant may change now (the draft of the open window, or one in an open correction round).</summary>
    private static (Row? App, string? Refusal) Editable(Ctx c)
    {
        var s = c.Standing;
        if (s.Application is { Status: SchemeApplications.Correction } corr)
        {
            if (corr.CorrectionDueOn is { } due && DateTime.Today > due.Date)
                return (null, $"The corrections were due by {due:dd-MM-yyyy}.");
            return (corr, null);
        }
        if (s.State == ApplicantState.Open && s.Draft is { } draft) return (draft, null);
        if (s.State == ApplicantState.Open) return (null, "Please start the application first.");
        return (null, s.State == ApplicantState.Progress || s.State == ApplicantState.OnHold
            ? "The application has been submitted and cannot be changed now."
            : Refusal(c));
    }

    private static string Refusal(Ctx c) => c.Standing.State switch
    {
        ApplicantState.Locked => ApplicantState.LockedMessage(c.Standing.Note, c.Def.Activation, c.Facts.Current),
        ApplicantState.Availed => "You have availed this scheme for your current certification.",
        ApplicantState.Progress or ApplicantState.OnHold => "An application for this scheme is already in progress.",
        _ => "You cannot apply for this scheme now.",
    };

    /// <summary>The paths the assessor found not valid (the latest check of each path is kept).</summary>
    private static HashSet<string> NotValidPaths(Row app) =>
        app.Checks.Where(kv => string.Equals(kv.Value.Status, "No", StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToHashSet();

    private Context ContextOf(Ctx c, Row app)
    {
        var opened = app.Status == SchemeApplications.Draft ? c.Standing.Window?.OpenedOn : ApplicantState.OpenedOn(app, c.Facts);
        var root = SchemeUploads.StorageRoot(env, portal.Value);
        var zedId = c.ZedId;
        return new Context(JoiningRewardSwitch.Today, opened is { } o ? DateOnly.FromDateTime(o) : null,
            name => SchemeUploads.Find(root, zedId, Folder, name) is not null, RegisteredOn(c, app));
    }

    /// <summary>
    /// The registration day the claim's dates must be after. 2026-12-29 (the user: a changed rule "will be applicable for the next
    /// registration"): none for a claim submitted without the confirmation, so an earlier claim's correction goes on as before.
    /// </summary>
    private static DateOnly? RegisteredOn(Ctx c, Row? app) =>
        app is { Status: not SchemeApplications.Draft, RegistrationDatesConfirmedOn: null } ? null
        : c.Facts.RegisteredOn is { } on ? DateOnly.FromDateTime(on) : null;

    private static string? ChequeProblem(IReadOnlyList<string>? cheque, Context ctx)
    {
        if (cheque is null || cheque.Count == 0) return "Please upload the cancelled cheque.";
        if (cheque.Count > MaxChequeFiles) return $"Up to {MaxChequeFiles} files can be uploaded for the cancelled cheque.";
        if (cheque.Distinct(StringComparer.OrdinalIgnoreCase).Count() != cheque.Count || cheque.Any(n => !SchemeUploads.IsGenerated(n) || !ctx.FileExists(n)))
            return "Please upload the cancelled cheque again.";
        return null;
    }

    private Task SaveAnswersAsync(Ctx c, Row app, FormAnswers answers, CancellationToken ct) =>
        db.ExecuteSqlAsync(SaveAnswersSql, new { FormAnswers = answers.Serialize(), app.Id, ZedId = SchemeApplications.Ansi(c.ZedId, 50), Status = SchemeApplications.Ansi(app.Status, 30) }, ct);

    private string DocumentsJson(Ctx c, FormAnswers answers)
    {
        var root = SchemeUploads.StorageRoot(env, portal.Value);
        var docs = ApplicantForm.Documents(c.Def.Form, answers).Select(d =>
        {
            var full = SchemeUploads.Find(root, c.ZedId, Folder, d.File);
            return new
            {
                photoId = d.File, name = d.Path, timeStamp = full is null ? " " : SchemeUploads.TimeStamp(full),
                photoType = d.Label.Length <= 50 ? d.Label : d.Label[..50],
            };
        });
        return System.Text.Json.JsonSerializer.Serialize(docs);
    }

    /// <summary>The entries an "Add more" section picks from: the unit's technologies, or the section's options.</summary>
    private async Task<IReadOnlyList<PickEntry>?> PicksAsync(Ctx c, FormSection s, CancellationToken ct)
    {
        if (s.Pick is not { } p) return null;
        if (p.Kind == SchemeRules.PickOptions) return p.Options.Select(o => new PickEntry(o, o, null)).ToList();
        var sector = SectorCode(c.Facts.TwoDigitActivity);
        try
        {
            return (await db.QuerySqlAsync<PickEntry>(TechnologiesSql, new
            {
                Filter = p.SectorFilter ? 1 : 0,
                Sector = SchemeApplications.Ansi(string.IsNullOrEmpty(sector) ? null : sector, 50),
            }, ct)).Where(e => !string.IsNullOrWhiteSpace(e.Code)).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Technologies not readable for {ZedId}", c.ZedId);
            return [];
        }
    }

    private async Task<PageDto> PageOfAsync(Ctx c, CancellationToken ct)
    {
        var d = c.Def;
        var s = c.Standing;
        var current = c.Apps.FirstOrDefault(a => !SchemeApplications.Final.Contains(a.Status)) ?? c.Apps.FirstOrDefault();
        var picks = new Dictionary<string, IReadOnlyList<PickEntry>>();
        foreach (var section in d.Form.Sections.Where(x => x.Pick is not null))
            picks[section.Key] = await PicksAsync(c, section, ct) ?? [];

        var w = s.Window;
        var window = w is null ? null : new WindowDto(w.Level, w.CertRef, Date(w.OpenedOn), w.Grade is { } g ? new GradeDto(g.SharePercent, g.MaxAmount) : null);
        var message = s.State switch
        {
            ApplicantState.Locked or ApplicantState.Availed => Refusal(c),
            ApplicantState.OnHold => "The application is on hold. " + ApplicantState.HoldMessage(ApplicantState.HoldKind(s.Application?.HoldReason, SchemeApplications.OnHold)),
            _ => null,
        };
        var history = c.Apps.Where(a => a.Id != current?.Id && a.Status != SchemeApplications.Draft)
            .Select(a => new HistoryDto(a.Id, Date(a.SubmittedOn ?? a.CreatedDate), a.Status, a.SchemeLevel, Amount(a), Reason(a))).ToList();
        var scheme = new SchemeDto(d.Code, d.Name, d.Card, d.Form.Blocks, d.Form.Sections, d.Form.Rules, d.Grading, d.Activation.Mode, d.Activation.Levels,
            d.Verification.CorrectionRounds, d.Verification.CorrectionDays, Text(d.Disclaimer), Text(d.Instructions), Text(d.Declaration));
        return new PageDto(scheme, c.Unit.Panel(), window, s.State, s.Note, s.State == ApplicantState.Open, message,
            current is null ? null : ToDto(c, current), picks, history, LevelRegistry.Canonical(c.Facts.Current?.Certification),
            SchemeRules.AsksRegistration(d.Form)
                ? RegisteredOn(c, current?.Status == SchemeApplications.Correction ? current : null)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null);
    }

    private static ApplicationDto ToDto(Ctx c, Row a)
    {
        var answers = a.Answers;
        var draft = a.Status == SchemeApplications.Draft;
        var grade = draft ? c.Standing.Window?.Grade : a.SharePercent is { } sp ? new SchemeGrade(a.SchemeLevel ?? "", sp, a.MaxAmount ?? SchemeRules.AmountCeiling) : null;
        var claim = draft ? answers.Claim(c.Def.Form) : a.ClaimAmount ?? answers.Claim(c.Def.Form);
        var eligible = draft || !decimal.TryParse(a.EligibleAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var e) ? Eligible(claim, grade) : e;
        var correction = a.Status == SchemeApplications.Correction;
        var checks = correction
            ? a.Checks.Where(kv => string.Equals(kv.Value.Status, "No", StringComparison.OrdinalIgnoreCase)).Select(kv => new CheckDto(kv.Key, kv.Value.Remarks)).ToList()
            : [];
        // The stored hold reason is the staff's ("Certificate X SUSPENDED (was Verifying)"): the applicant sees a sentence of its own.
        var hold = ApplicantState.HoldKind(a.HoldReason, a.Status);
        // The cancelled cheque is shown with the bank block, not as an answer.
        var account = a.AccountNo is null ? null : new AccountDto(a.AccountNo, a.IfscCode, a.BranchAddress, a.BankName);
        return new ApplicationDto(a.Id, a.Status, a.SchemeLevel, answers, checks, claim, eligible, a.ApprovedAmount, grade?.SharePercent, grade?.MaxAmount,
            a.CorrectionRound, Date(a.CorrectionDueOn), correction && (a.CorrectionDueOn is not { } due || DateTime.Today <= due.Date),
            Date(a.SubmittedOn), Date(a.DecidedOn), Reason(a), ApplicantState.HoldMessage(hold), account, hold);
    }

    /// <summary>What the history shows: the amount really paid once paid (2026-12-29), else the approved, eligible or claimed one.</summary>
    private static decimal? Amount(Row a) =>
        a.Status == SchemeApplications.Paid && a.ApproverAmount is > 0 ? a.ApproverAmount : a.ApprovedAmount ?? a.ApproverAmount ?? (decimal.TryParse(a.EligibleAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var e) ? e : a.ClaimAmount);

    private static string? Reason(Row a) => a.Status == SchemeApplications.Rejected
        ? (string.IsNullOrWhiteSpace(a.ReasonForRejection) ? a.ReasonForRejectionAgency : a.ReasonForRejection)?.Trim()
        : null;

    private static string? Date(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A scheme text for the page: null when empty (the page then shows the global Texts wording).</summary>
    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
