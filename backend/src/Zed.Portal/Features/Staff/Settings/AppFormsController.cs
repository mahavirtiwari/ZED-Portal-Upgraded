using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// Admin → App Forms (new in V4): the mobile apps' Basic Information forms of this system (<see cref="AppFormCatalogue"/>).
/// A standard field can get another label, help text and position, be made required or optional, or be disabled; its key
/// and type stay. The Admin can add fields of their own (text, numbers, date, yes/no, choices), edit and disable them; they
/// are never deleted, so their answers stay. Saved per system's database (dbo.V4AppFormFields, migration 0017); the apps get
/// the result from the mobile host (Forms/Definition) and the submit endpoints check against it (docs/mobile/APP-FORMS.md).
/// </summary>
[Route("api/staff/settings/app-forms")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class AppFormsController(AppForms forms, PortalHost host, ISqlExecutor db, ILogger<AppFormsController> log) : StaffApiController
{
    /// <summary>2026-12-10 (zedv3 server log: "Certification levels not read" on the Consultancy portal, whose dbo.SectionTypes has no
    /// level columns): the levels are main's; the Surveillance portal keeps its own copy (0028).</summary>
    private bool MainLevels => host.System == PortalSystem.Consultancy;

    public const int MaxCustomFields = 50;
    public const int MaxLabel = 200;
    public const int MaxHelp = 500;
    private const string MigrationHint = " Please ask the administrator to apply the database migrations (0017 to 0270).";

    public sealed record FormItem(string Key, string Name, string App, int Fields, int CustomFields, int Disabled, DateTime? UpdatedOn)
    {
        /// <summary>2026-12-23 (migration 0270): the sections of a form whose sections the Admin may change (0: a form of one section).</summary>
        public int Sections { get; init; }
        public int SectionsOff { get; init; }
    }

    /// <summary>2026-12-23 (migration 0270): a section of the form (<see cref="AppSection"/>); <c>StandardLabel</c> null: added by the Admin.</summary>
    public sealed record SectionItem(string Key, string Label, string? Help = null, bool Enabled = true, bool Custom = false, int? Milestone = null, string? StandardLabel = null);

    public sealed record FieldItem(string Key, string Label, string? Help, string? Heading, string Type, bool Required, bool Enabled,
        bool Active, bool Custom, string Section, int Order, IReadOnlyList<string>? Options, string? OptionsSource, int? MaxItems,
        string? ShownWhen, string? StandardLabel, string? StandardHelp, bool? StandardRequired, bool Customised, string? UpdatedBy,
        DateTime? UpdatedOn, IReadOnlyList<FieldItem>? Columns, IReadOnlyList<string>? Levels = null, IReadOnlyList<string>? NicSectors = null,
        bool ValidationRequired = false)
    {
        /// <summary>2026-11-16: on a form whose answers an assessor checks, why this standard field has no "Validation required"
        /// switch (products and photos are checked on the desktop assessment already); null when it has one, or for own fields.</summary>
        public string? NoValidation { get; init; }
        /// <summary>2026-12-09: a standard photo field whose number of photos the Admin may change (1 to this); null = fixed.</summary>
        public int? MaxItemsLimit { get; init; }
        /// <summary>2026-12-09 (migration 0151): an own field's limits and condition (asked only when WhenField is WhenEquals).</summary>
        public int? MaxLength { get; init; }
        public decimal? Min { get; init; }
        public decimal? Max { get; init; }
        public string? WhenField { get; init; }
        public string? WhenEquals { get; init; }
        /// <summary>2026-12-23 (migration 0270): asked at this handholding milestone only (its own or its section's), and its use in the case study.</summary>
        public int? Milestone { get; init; }
        public string? CaseStudy { get; init; }
        public string? CaseStudyBetter { get; init; }
        public string? CaseStudyFigure { get; init; }
    }

    public sealed record LevelOption(string Code, string Name);

    /// <param name="Levels">The certification levels a field can be limited to (Administration → Certification Levels).</param>
    /// <param name="CanValidate">V4 (migration 0080): the Admin's own fields of this form can be "Validation required".</param>
    public sealed record FormDetails(FormItem Form, string Version, bool Numbered, IReadOnlyList<SectionItem> Sections,
        IReadOnlyList<string> CustomTypes, IReadOnlyList<FieldItem> Fields, IReadOnlyList<LevelOption>? Levels = null, bool CanValidate = false)
    {
        /// <summary>2026-12-23: the Admin may add, rename, move and switch off sections, and ask a field at one milestone only.</summary>
        public bool CanEditSections { get; init; }
        /// <summary>The case study's figures that can be shown behind a saving.</summary>
        public IReadOnlyList<string> CaseStudyFigures { get; init; } = [];
    }

    /// <summary>Add (no key) or save a field. A standard field takes only the label, help, required and enabled.</summary>
    /// <param name="Levels">V4: the level codes it is asked for; none = all levels.</param>
    /// <param name="NicSectors">V4: the NIC 2-digit sectors of the units it is asked of; none = all sectors.</param>
    /// <param name="ValidationRequired">V4: the assessor checks the answer (the Admin's own fields of a form the unit fills in).</param>
    /// <param name="Columns">2026-11-16: repeating entries ("Add more"): their columns, in order.</param>
    /// <param name="MaxItems">2026-11-16: repeating entries: most entries (empty: the default). 2026-12-09: a photo field's most
    /// photos (own, or a standard one whose number the Admin may change).</param>
    /// <param name="WhenField">2026-12-09: an own field asked only when this yes/no or choice field of the form is answered <paramref name="WhenEquals"/>.</param>
    /// <param name="MaxLength">2026-12-09: an own text field's most characters.</param>
    /// <param name="Min">2026-12-09: an own number field's smallest and largest answer.</param>
    /// <param name="Milestone">2026-12-23 (the handholding form): asked at this milestone only (1 or 3); null = both.</param>
    /// <param name="CaseStudy">2026-12-23: "saving", "compare" (with <paramref name="CaseStudyBetter"/>) or null; <paramref name="CaseStudyFigure"/>: the figure behind a saving.</param>
    public sealed record FieldRequest(string? Key, string? Label, string? Help, string? Type, bool Required, bool Enabled = true,
        string? Section = null, IReadOnlyList<string>? Options = null, IReadOnlyList<string>? Levels = null, IReadOnlyList<string>? NicSectors = null,
        bool ValidationRequired = false, IReadOnlyList<ColumnRequest>? Columns = null, int? MaxItems = null,
        string? WhenField = null, string? WhenEquals = null, int? MaxLength = null, decimal? Min = null, decimal? Max = null,
        int? Milestone = null, string? CaseStudy = null, string? CaseStudyBetter = null, string? CaseStudyFigure = null);

    /// <summary>2026-12-23: add (no key) or save a section. A standard one takes its name and note only.</summary>
    /// <param name="Milestone">Asked at this handholding milestone only (1 or 3); null = both.</param>
    /// <param name="After">A new section's place: the key of the section before it ("" = first, null = last).</param>
    public sealed record SectionRequest(string? Key, string? Label, string? Help, int? Milestone = null, string? After = null);

    /// <summary>A column of repeating entries: <paramref name="Key"/> an existing column's (relative) key, or none for a new one;
    /// <paramref name="MaxItems"/> a photo column's most photos.</summary>
    public sealed record ColumnRequest(string? Key, string? Label, string? Type, bool Required = false, IReadOnlyList<string>? Options = null,
        int? MaxItems = null, string? Help = null);

    public sealed record EnabledRequest(string? Key, bool Enabled);

    /// <summary>Every top-level field of the section, in the new order.</summary>
    public sealed record OrderRequest(string? Section, IReadOnlyList<string>? Keys);

    public sealed record KeyRequest(string? Key);

    public sealed record AddedResponse(string Message, string Key);

    [HttpGet]
    public async Task<IReadOnlyList<FormItem>> List(CancellationToken ct)
    {
        var result = new List<FormItem>();
        foreach (var spec in AppFormCatalogue.For(host.System))
            result.Add(Item((await forms.GetAsync(host.System, spec.Key, ct))!));
        return result;
    }

    [HttpGet("{form}")]
    public async Task<ActionResult<FormDetails>> Get(string form, CancellationToken ct)
    {
        if (await forms.GetAsync(host.System, form, ct) is not { } f) return NotFound();
        var levels = (await CertLevels.CertificationLevels.AllAsync(db, log, ct, MainLevels)).Select(l => new LevelOption(l.Code, l.Name)).ToList();
        return new FormDetails(Item(f), f.Version, f.Spec.Numbered,
            f.Sections.Select(x => new SectionItem(x.Key, x.Label, x.Help, x.Enabled, x.Custom, x.Milestone, x.StandardLabel)).ToList(), AppFieldTypes.Custom, f.Fields.Select(x => Field(f, x)).ToList(), levels,
            f.Spec.CanValidate(host.System))
        {
            CanEditSections = AppFormSections.Editable(f.Spec),
            CaseStudyFigures = AppFormSections.Editable(f.Spec)
                ? Documents.CaseStudySettings.Catalogue.SelectMany(g => g.Fields).Select(x => x.Key).Where(k => k != Documents.CaseStudySettings.EnergyMix).ToList() : [],
        };
    }

    [HttpPost("{form}/fields")]
    public async Task<ActionResult<AddedResponse>> Add(string form, FieldRequest req, CancellationToken ct)
    {
        if (await forms.GetAsync(host.System, form, ct) is not { } f) return NotFound();
        if (f.CustomFields.Count() >= MaxCustomFields) return this.Problem400($"A form can have at most {MaxCustomFields} fields of your own.");
        if (CustomError(f, req, out var section, out var options) is { } error) return this.Problem400(error);
        if (ValidationError(f, req) is { } invalid) return this.Problem400(invalid);
        var (levels, sectors, scopeError) = await ScopeAsync(req, ct);
        if (scopeError is not null) return this.Problem400(scopeError);

        if (RowsError(req, out var columns, out var maxRows) is { } rowsError) return this.Problem400(rowsError);
        if (ExtrasError(f, null, req, section, out var extras) is { } extrasError) return this.Problem400(extrasError);
        var key = NewKey(f, req.Label!);
        var order = f.Fields.Where(x => x.Section == section).Select(x => x.Order).DefaultIfEmpty(0).Max() + 10;
        var row = extras.Apply(new AppFormFieldRow(f.Spec.Key, key, true, req.Label!.Trim(), Clean(req.Help), req.Type!.Trim().ToLowerInvariant(), req.Required,
            req.Enabled, order, section, options is null ? null : AppFormRules.ToJsonArray(options), null, null, levels, sectors, Validated(req), maxRows));
        // 2026-12-13 (Admin audit follow-up): the field, its condition / limits and its columns in one transaction: a failure
        // leaves nothing (no live field without its limits, no "cf_..._2" on a retry).
        if (await WriteAsync(() => db.InTransactionAsync(async tx =>
            {
                var store = forms.Store.On(tx);
                await store.SaveFieldAsync(row, UserId, ct);
                if (columns is not null) await SaveColumnsAsync(store, f, null, key, section, columns, ct);
            }, ct), "add a field to", f) is { } failed)
            return failed;
        log.LogInformation("App form {Form}: field {Key} ({Type}) added by {UserId}", f.Spec.Key, key, row.Type, UserId);
        return new AddedResponse("Field added. The apps show it the next time they load the form.", key);
    }

    [HttpPut("{form}/fields")]
    public async Task<ActionResult<MessageResponse>> Save(string form, FieldRequest req, CancellationToken ct)
    {
        if (await forms.GetAsync(host.System, form, ct) is not { } f) return NotFound();
        if (f.Find(req.Key) is not { } field) return NotFound();
        var (levels, sectors, scopeError) = await ScopeAsync(req, ct);
        if (scopeError is not null) return this.Problem400(scopeError);

        var stored = f.KeyOf(req.Key)!;
        if (field.Custom && stored.Contains(AppFormCatalogue.ColumnSeparator))
        {
            // 2026-12-09: a column of the Admin's repeating entries, edited on its own: saved under {field}/{column}.
            if (ColumnError(req, out var columnType, out var columnOptions, out var photos) is { } columnError) return this.Problem400(columnError);
            var row = new AppFormFieldRow(f.Spec.Key, stored, true, req.Label!.Trim(), Clean(req.Help), columnType, req.Required, req.Enabled, field.Order,
                field.Section, columnOptions is null ? null : AppFormRules.ToJsonArray(columnOptions), null, null, null, null, null, photos);
            if (await WriteAsync(() => db.InTransactionAsync(tx => forms.Store.On(tx).SaveFieldAsync(row, UserId, ct), ct), "save a field of", f) is { } failed) return failed;
        }
        else if (field.Custom)
        {
            if (CustomError(f, req, out var section, out var options) is { } error) return this.Problem400(error);
            if (DependentsError(f, field, req.Type!.Trim().ToLowerInvariant(), options) is { } dependents) return this.Problem400(dependents);
            if (ValidationError(f, req) is { } invalid) return this.Problem400(invalid);
            if (RowsError(req, out var columns, out var maxRows) is { } rowsError) return this.Problem400(rowsError);
            // A field's type changes only between single answers: repeating entries keep their entries' shape.
            if ((field.Type == AppFieldTypes.Rows) != (req.Type!.Trim().ToLowerInvariant() == AppFieldTypes.Rows))
                return this.Problem400("A field's type cannot be changed to or from repeating entries: add a new field instead.");
            // Photo answers are photo ids: a field changes to or from a photo field only as a new field.
            if ((field.Type == AppFieldTypes.Photo) != (req.Type!.Trim().ToLowerInvariant() == AppFieldTypes.Photo))
                return this.Problem400("A field's type cannot be changed to or from a photo: add a new field instead.");
            if (ExtrasError(f, field, req, section, out var extras) is { } extrasError) return this.Problem400(extrasError);
            var row = extras.Apply(new AppFormFieldRow(f.Spec.Key, field.Key, true, req.Label!.Trim(), Clean(req.Help), req.Type!.Trim().ToLowerInvariant(),
                req.Required, req.Enabled, section == field.Section ? field.Order : f.Fields.Where(x => x.Section == section).Select(x => x.Order).DefaultIfEmpty(0).Max() + 10,
                section, options is null ? null : AppFormRules.ToJsonArray(options), null, null, levels, sectors, Validated(req), maxRows));
            // 2026-12-13 (Admin audit follow-up): the field with its condition / limits and columns in one transaction.
            if (await WriteAsync(() => db.InTransactionAsync(async tx =>
                {
                    var store = forms.Store.On(tx);
                    await store.SaveFieldAsync(row, UserId, ct);
                    if (columns is not null) await SaveColumnsAsync(store, f, field, field.Key, section, columns, ct);
                }, ct), "save a field of", f) is { } failed)
                return failed;
        }
        else
        {
            if (req.Type is { Length: > 0 } type && !string.Equals(type.Trim(), field.Type, StringComparison.OrdinalIgnoreCase))
                return this.Problem400("The type of a standard field cannot be changed.");
            if (LabelError(req.Label, req.Help) is { } error) return this.Problem400(error);
            if (ValidationError(f, req) is { } invalid) return this.Problem400(invalid);
            // 2026-11-16 (the user): a standard field with one answer can be "Validation required" too.
            if (req.ValidationRequired && AppFormStandardAnswers.WhyNot(f.Spec.Key, field) is { } whyNot) return this.Problem400(whyNot);
            int? photos = null;
            if (req.MaxItems is { } most && field.Standard?.MaxItemsLimit is { } limit)
            {
                if (most < 1 || most > limit) return this.Problem400($"{field.Label} takes 1 to {limit} photos.");
                photos = most;
            }
            var row = StandardRow(f, stored, field, req.Label!.Trim(), Clean(req.Help), req.Required, req.Enabled, levels, sectors,
                req.ValidationRequired && AppFormStandardAnswers.CanValidate(f.Spec.Key, field.Key), photos ?? (field.Standard?.MaxItemsLimit is null ? null : field.MaxItems));
            if (await WriteAsync(() => db.InTransactionAsync(tx => SaveStandardAsync(forms.Store.On(tx), row, ct), ct), "save a field of", f) is { } failed) return failed;
        }
        log.LogInformation("App form {Form}: field {Key} saved by {UserId} (required {Required}, enabled {Enabled}, validated {Validated})",
            f.Spec.Key, field.Key, UserId, req.Required, req.Enabled, req.ValidationRequired);
        return new MessageResponse(req.Enabled ? "Field saved." : "Field saved. It is not shown in the apps.");
    }

    [HttpPut("{form}/enabled")]
    public async Task<ActionResult<MessageResponse>> SetEnabled(string form, EnabledRequest req, CancellationToken ct)
    {
        if (await forms.GetAsync(host.System, form, ct) is not { } f) return NotFound();
        if (f.Find(req.Key) is not { } field) return NotFound();
        // 2026-12-09: everything the field has is kept (a photo's number, its condition and limits), under its stored key
        // ({field}/{column} for a column of the Admin's repeating entries).
        var stored = f.KeyOf(req.Key)!;
        var row = field.Custom
            ? new AppFormFieldRow(f.Spec.Key, stored, true, field.Label, field.Help, field.Type, field.Required, req.Enabled, field.Order, field.Section,
                field.Options is null ? null : AppFormRules.ToJsonArray(field.Options), null, null, AppFormUnit.Join(field.Levels), AppFormUnit.Join(field.NicSectors),
                field.ValidationRequired ? true : null, field.Type is AppFieldTypes.Rows or AppFieldTypes.Photo ? field.MaxItems : null,
                field.When?.Field, field.When?.EqualsValue, field.MaxLength, field.Min, field.Max,
                Stored(field.Milestone), field.CaseStudy, field.CaseStudyBetter, field.CaseStudyFigure)
            : StandardRow(f, stored, field, field.Label, field.Help, field.Required, req.Enabled,
                AppFormUnit.Join(field.Levels), AppFormUnit.Join(field.NicSectors), field.ValidationRequired,
                field.Standard?.MaxItemsLimit is null ? null : field.MaxItems);
        if (await WriteAsync(() => db.InTransactionAsync(tx => field.Custom ? forms.Store.On(tx).SaveFieldAsync(row, UserId, ct) : SaveStandardAsync(forms.Store.On(tx), row, ct), ct),
                "change", f) is { } failed)
            return failed;
        log.LogInformation("App form {Form}: field {Key} {State} by {UserId}", f.Spec.Key, field.Key, req.Enabled ? "enabled" : "disabled", UserId);
        return new MessageResponse(req.Enabled ? $"\"{field.Label}\" is shown in the apps." : $"\"{field.Label}\" is no longer shown in the apps.");
    }

    [HttpPut("{form}/order")]
    public async Task<ActionResult<MessageResponse>> Order(string form, OrderRequest req, CancellationToken ct)
    {
        if (await forms.GetAsync(host.System, form, ct) is not { } f) return NotFound();
        if (f.Sections.FirstOrDefault(s => string.Equals(s.Key, req.Section, StringComparison.OrdinalIgnoreCase)) is not { } section)
            return this.Problem400("Unknown section.");
        var current = f.Fields.Where(x => x.Section == section.Key).Select(x => x.Key).ToList();
        var keys = req.Keys ?? [];
        if (keys.Count != current.Count || keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Count ||
            !keys.All(k => current.Contains(k, StringComparer.OrdinalIgnoreCase)))
            return this.Problem400("The list of fields does not match the form. Please reload the page.");

        var order = keys.Select((k, i) => (current.First(c => string.Equals(c, k, StringComparison.OrdinalIgnoreCase)), (i + 1) * 10)).ToList();
        if (await WriteAsync(() => forms.Store.SaveOrderAsync(f.Spec.Key, order, UserId, ct), "reorder", f) is { } failed) return failed;
        log.LogInformation("App form {Form}: section {Section} reordered by {UserId}", f.Spec.Key, section.Key, UserId);
        return new MessageResponse("Order saved.");
    }

    [HttpPost("{form}/reset")]
    public async Task<ActionResult<MessageResponse>> Reset(string form, KeyRequest req, CancellationToken ct)
    {
        if (await forms.GetAsync(host.System, form, ct) is not { } f) return NotFound();
        if (f.Find(req.Key) is not { } field) return NotFound();
        if (field.Custom) return this.Problem400("A field you added cannot be reset. Disable it instead; its answers are kept.");
        if (await WriteAsync(() => forms.Store.ResetAsync(f.Spec.Key, f.KeyOf(req.Key)!, ct), "reset a field of", f) is { } failed) return failed;
        log.LogInformation("App form {Form}: field {Key} reset to the standard by {UserId}", f.Spec.Key, field.Key, UserId);
        return new MessageResponse("The standard field is shown again.");
    }

    // ---------- helpers ----------

    private static FormItem Item(EffectiveAppForm f) =>
        new(f.Spec.Key, f.Spec.Name, f.Spec.App, f.Fields.Count, f.CustomFields.Count(), f.Fields.Count(x => !x.Enabled), f.UpdatedOn)
        {
            Sections = AppFormSections.Editable(f.Spec) ? f.Sections.Count : 0,
            SectionsOff = f.Sections.Count(s => !s.Enabled),
        };

    private static string? Stored(int? milestone) => milestone is { } m ? m.ToString(CultureInfo.InvariantCulture) : null;

    private static FieldItem Field(EffectiveAppForm f, AppField x) =>
        new(x.Key, x.Label, x.Help, x.Heading, x.Type, x.Required, x.Enabled, x.Active, x.Custom, x.Section, x.Order, x.Options, x.OptionsSource,
            x.MaxItems, x.When is { } w ? $"{(f.Find(w.Field)?.Label ?? w.Field)} is {w.EqualsValue}" : null,
            x.Standard?.Label, x.Standard?.Help, x.Standard?.Required, x.Customised, x.UpdatedBy, x.UpdatedOn,
            x.Columns?.Select(c => Field(f, c with { Key = x.Key + AppFormCatalogue.ColumnSeparator + c.Key })).ToList(), x.Levels, x.NicSectors,
            x.ValidationRequired)
        {
            NoValidation = !x.Custom && x.Standard is not null && (f.Spec.Validated.Count > 0 || f.Spec.AgencyChecked.Count > 0)
                           && !x.Key.Contains(AppFormCatalogue.ColumnSeparator)
                ? AppFormStandardAnswers.WhyNot(f.Spec.Key, x) : null,
            MaxItemsLimit = x.Standard?.MaxItemsLimit,
            MaxLength = x.Custom ? x.MaxLength : null,
            Min = x.Custom ? x.Min : null,
            Max = x.Custom ? x.Max : null,
            WhenField = x.Custom ? x.When?.Field : null,
            WhenEquals = x.Custom ? x.When?.EqualsValue : null,
            Milestone = x.Milestone,
            CaseStudy = x.CaseStudy,
            CaseStudyBetter = x.CaseStudyBetter,
            CaseStudyFigure = x.CaseStudyFigure,
        };

    /// <summary>The row of a standard field: only what differs from the catalogue is stored.</summary>
    private static AppFormFieldRow StandardRow(EffectiveAppForm f, string key, AppField field, string label, string? help, bool required, bool enabled,
        string? levels = null, string? sectors = null, bool validationRequired = false, int? maxItems = null)
    {
        var s = field.Standard!;
        return new AppFormFieldRow(f.Spec.Key, key, false,
            label == s.Label ? null : label,
            help is null || help == s.Help ? null : help,
            null,
            required == s.Required ? null : required,
            enabled,
            field.Order == s.Order ? null : field.Order,
            null, null, null, null, levels, sectors, validationRequired ? true : null,
            s.MaxItemsLimit is null || maxItems == s.MaxItems ? null : maxItems);
    }

    /// <summary>The levels and NIC sectors chosen (stored comma-separated; none chosen = all), or what is wrong with them.</summary>
    private async Task<(string? Levels, string? Sectors, string? Error)> ScopeAsync(FieldRequest req, CancellationToken ct)
    {
        var levels = AppFormUnit.Join(req.Levels);
        if (levels is not null)
        {
            var known = (await CertLevels.CertificationLevels.AllAsync(db, log, ct, MainLevels)).Select(l => l.Code).ToList();
            if (AppFormUnit.Split(levels).FirstOrDefault(l => !known.Contains(l, StringComparer.OrdinalIgnoreCase)) is { } unknown)
                return (null, null, $"Unknown certification level {unknown}.");
            // Stored in the levels' own spelling (ZEDX, Bronze), as the apps send them.
            levels = AppFormUnit.Join(AppFormUnit.Split(levels).Select(l => known.First(k => string.Equals(k, l, StringComparison.OrdinalIgnoreCase))));
            if (levels.Length > 300) return (null, null, "Too many levels chosen.");
        }
        var sectors = AppFormUnit.Join(req.NicSectors);
        if (sectors is not null)
        {
            if (AppFormUnit.Split(sectors).FirstOrDefault(c => c.Length != 2 || !c.All(char.IsAsciiDigit)) is { } bad)
                return (null, null, $"{bad} is not a NIC 2-digit sector.");
            if (sectors.Length > 2000) return (null, null, "Too many NIC sectors chosen.");
        }
        return (levels, sectors, null);
    }

    /// <summary>A standard field with nothing changed has no row (the same as Reset).</summary>
    private Task SaveStandardAsync(IAppFormStore store, AppFormFieldRow row, CancellationToken ct) =>
        row is { Label: null, Help: null, Required: null, Enabled: true, SortOrder: null, Levels: null, NicSectors: null, ValidationRequired: null, MaxItems: null }
            ? store.ResetAsync(row.FormKey, row.FieldKey, ct)
            : store.SaveFieldAsync(row, UserId, ct);

    private static string? LabelError(string? label, string? help)
    {
        if (string.IsNullOrWhiteSpace(label)) return "Please enter the label.";
        if (label.Trim().Length > MaxLabel) return $"The label is too long ({MaxLabel} characters at most).";
        if (help is { } h && h.Trim().Length > MaxHelp) return $"The help text is too long ({MaxHelp} characters at most).";
        return null;
    }

    private static string? CustomError(EffectiveAppForm f, FieldRequest req, out string section, out List<string>? options)
    {
        section = f.Spec.Sections[0].Key;
        options = null;
        if (LabelError(req.Label, req.Help) is { } error) return error;
        var type = req.Type?.Trim().ToLowerInvariant();
        if (type is null || !AppFieldTypes.Custom.Contains(type)) return "Please choose the type of the field.";
        if (!string.IsNullOrWhiteSpace(req.Section))
        {
            var match = f.Sections.FirstOrDefault(s => string.Equals(s.Key, req.Section.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null) return "Unknown section.";
            section = match.Key;
        }
        if (!AppFieldTypes.IsChoice(type)) return null;

        options = [];
        foreach (var o in (req.Options ?? []).Select(o => o?.Trim() ?? "").Where(o => o.Length > 0))
        {
            if (o.Length > AppFormRules.MaxOptionLength) return $"The choice \"{o[..20]}...\" is too long ({AppFormRules.MaxOptionLength} characters at most).";
            if (options.Contains(o, StringComparer.OrdinalIgnoreCase)) return $"The choice \"{o}\" is listed twice.";
            options.Add(o);
        }
        if (options.Count == 0) return "Please add at least one choice.";
        if (options.Count > AppFormRules.MaxOptions) return $"A field can have at most {AppFormRules.MaxOptions} choices.";
        return null;
    }

    private sealed record ColumnSpec(string? Key, string Label, string? Help, string Type, bool Required, List<string>? Options, int? MaxItems);

    /// <summary>2026-11-16: the columns and most entries of repeating entries (null for the other types), or what is wrong.</summary>
    private static string? RowsError(FieldRequest req, out List<ColumnSpec>? columns, out int? maxRows)
    {
        columns = null;
        maxRows = null;
        if (req.Type?.Trim().ToLowerInvariant() != AppFieldTypes.Rows) return null;
        if (req.ValidationRequired) return "Repeating entries cannot be \"Validation required\".";
        if (req.MaxItems is { } max && (max < 1 || max > AppFieldTypes.MaxRows)) return $"The most entries must be between 1 and {AppFieldTypes.MaxRows}.";
        maxRows = req.MaxItems;
        var list = (req.Columns ?? []).ToList();
        if (list.Count == 0) return "Please add at least one column.";
        if (list.Count > AppFieldTypes.MaxColumns) return $"Repeating entries can have at most {AppFieldTypes.MaxColumns} columns.";
        columns = [];
        foreach (var c in list)
        {
            if (LabelError(c.Label, c.Help) is { } labelError) return "Column: " + labelError;
            var type = c.Type?.Trim().ToLowerInvariant();
            if (type is null || !AppFieldTypes.CustomColumn.Contains(type)) return $"Please choose the type of the column \"{c.Label!.Trim()}\".";
            if (columns.Any(x => string.Equals(x.Label, c.Label!.Trim(), StringComparison.OrdinalIgnoreCase))) return $"The column \"{c.Label!.Trim()}\" is listed twice.";
            List<string>? options = null;
            if (AppFieldTypes.IsChoice(type))
            {
                options = (c.Options ?? []).Select(o => o?.Trim() ?? "").Where(o => o.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (options.Count == 0) return $"Please add at least one choice to the column \"{c.Label!.Trim()}\".";
                if (options.Count > AppFormRules.MaxOptions || options.Any(o => o.Length > AppFormRules.MaxOptionLength))
                    return $"The choices of the column \"{c.Label!.Trim()}\" are too many or too long.";
            }
            int? photos = null;
            if (type == AppFieldTypes.Photo)
            {
                photos = c.MaxItems ?? AppFieldTypes.DefaultPhotos;
                if (photos < 1 || photos > AppFieldTypes.MaxPhotos) return $"A photo column takes 1 to {AppFieldTypes.MaxPhotos} photos.";
            }
            columns.Add(new ColumnSpec(c.Key?.Trim(), c.Label!.Trim(), Clean(c.Help), type, c.Required, options, photos));
        }
        return null;
    }

    /// <summary>The columns in order ({field}/{column}); an existing column keeps its key (its answers), a column left out is taken out.</summary>
    private async Task SaveColumnsAsync(IAppFormStore store, EffectiveAppForm f, AppField? field, string fieldKey, string section, List<ColumnSpec> columns, CancellationToken ct)
    {
        var existing = (field?.Columns ?? []).Select(c => c.Key).ToList();
        var used = new List<string>();
        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            var key = c.Key is { } k && existing.Contains(k, StringComparer.OrdinalIgnoreCase) && !used.Contains(k, StringComparer.OrdinalIgnoreCase)
                ? existing.First(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase))
                : ColumnKey(c.Label, existing.Concat(used));
            used.Add(key);
            await store.SaveFieldAsync(new AppFormFieldRow(f.Spec.Key, fieldKey + AppFormCatalogue.ColumnSeparator + key, true, c.Label, c.Help, c.Type,
                c.Required, true, (i + 1) * 10, section, c.Options is null ? null : AppFormRules.ToJsonArray(c.Options), null, null, null, null, null, c.MaxItems), UserId, ct);
        }
        foreach (var gone in existing.Where(k => !used.Contains(k, StringComparer.OrdinalIgnoreCase)))
            await store.DeleteCustomAsync(f.Spec.Key, fieldKey + AppFormCatalogue.ColumnSeparator + gone, ct);
    }

    /// <summary>c_ and the label in lower case (letters and digits), unique among the columns.</summary>
    private static string ColumnKey(string label, IEnumerable<string> taken)
    {
        var slug = new StringBuilder();
        foreach (var ch in label.Trim().ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(ch);
            else if (slug.Length > 0 && slug[^1] != '_') slug.Append('_');
            if (slug.Length >= 30) break;
        }
        var core = "c_" + (slug.ToString().Trim('_') is { Length: > 0 } s ? s : "column");
        var all = taken.ToList();
        var candidate = core;
        for (var n = 2; all.Contains(candidate, StringComparer.OrdinalIgnoreCase); n++) candidate = $"{core}_{n}";
        return candidate;
    }

    /// <summary>2026-12-09: an own field's photo number, condition and limits as stored.</summary>
    private sealed record Extras(int? Photos, string? WhenField, string? WhenEquals, int? MaxLength, decimal? Min, decimal? Max,
        string? Milestones = null, string? CaseStudy = null, string? CaseStudyBetter = null, string? CaseStudyFigure = null)
    {
        public AppFormFieldRow Apply(AppFormFieldRow row) => row with
        {
            MaxItems = row.Type == AppFieldTypes.Photo ? Photos : row.MaxItems,
            WhenField = WhenField, WhenEquals = WhenEquals, MaxLength = MaxLength, MinValue = Min, MaxValue = Max,
            Milestones = Milestones, CaseStudy = CaseStudy, CaseStudyBetter = CaseStudyBetter, CaseStudyFigure = CaseStudyFigure,
        };
    }

    /// <summary>
    /// 2026-12-09 (the user: "There are some question linked with Yes and no ... keep the provision for the same in App form"):
    /// an own field (<paramref name="field"/>, null when new) asked only when a yes/no or choice field of the form has an answer;
    /// a photo field's number of photos; a text field's most characters; a number field's smallest and largest answer.
    /// </summary>
    private static string? ExtrasError(EffectiveAppForm f, AppField? field, FieldRequest req, string section, out Extras extras)
    {
        extras = new Extras(null, null, null, null, null, null);
        var type = req.Type!.Trim().ToLowerInvariant();
        int? photos = null;
        if (type == AppFieldTypes.Photo)
        {
            // 2026-12-21 (the user): an own photo field can be "Validation required" too: the assessor sees its photos and marks them
            // Valid or Not valid; Not valid raises an NC the unit answers with new photos (Msme/SubmitNcFormFieldPhotos).
            photos = req.MaxItems ?? AppFieldTypes.DefaultPhotos;
            if (photos < 1 || photos > AppFieldTypes.MaxPhotos) return $"A photo field takes 1 to {AppFieldTypes.MaxPhotos} photos.";
        }
        int? maxLength = null;
        if (type == AppFieldTypes.Text && req.MaxLength is { } length)
        {
            if (length < 1 || length > AppFormRules.MaxTextLength) return $"The most characters must be between 1 and {AppFormRules.MaxTextLength}.";
            maxLength = length;
        }
        decimal? min = null, max = null;
        if (type is AppFieldTypes.Number or AppFieldTypes.Decimal)
        {
            min = req.Min;
            max = req.Max;
            if (type == AppFieldTypes.Number && (min is { } a && a != decimal.Truncate(a) || max is { } b && b != decimal.Truncate(b)))
                return "A whole number's smallest and largest answer must be whole numbers.";
            // 2026-12-13 (Admin audit follow-up): stored as decimal(19,6) (13 digits before the point): a larger limit is refused here,
            // not by the database after the field was saved.
            if (min is { } m1 && Math.Abs(m1) >= MaxLimit || max is { } m2 && Math.Abs(m2) >= MaxLimit) return LimitMessage;
            if (min is { } lo && max is { } hi && lo > hi) return "The smallest answer must not be more than the largest.";
        }
        string? whenField = null, whenEquals = null;
        if (!string.IsNullOrWhiteSpace(req.WhenField))
        {
            var target = f.Find(req.WhenField.Trim());
            if (target is null || req.WhenField.Contains(AppFormCatalogue.ColumnSeparator)) return "The question it depends on is not in this form.";
            if (field is not null && string.Equals(target.Key, field.Key, StringComparison.OrdinalIgnoreCase)) return "A field cannot depend on itself.";
            if (!AppFieldTypes.Conditional.Contains(target.Type)) return $"\"{target.Label}\" is not a Yes / No or choice question.";
            var choices = target.Type == AppFieldTypes.YesNo ? ["Yes", "No"] : target.Options ?? [];
            var answer = choices.FirstOrDefault(o => string.Equals(o.Trim(), req.WhenEquals?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (answer is null) return $"Please choose the answer of \"{target.Label}\" it is asked for.";
            // No loop: the question it depends on must not itself depend (directly or further up) on this field.
            for (var (up, depth) = (target.When, 0); up is not null && depth < 10; depth++)
            {
                if (field is not null && string.Equals(up.Field.Split(AppFormCatalogue.ColumnSeparator)[0], field.Key, StringComparison.OrdinalIgnoreCase))
                    return $"\"{target.Label}\" is itself asked only for an answer of this field.";
                up = f.Find(up.Field.Split(AppFormCatalogue.ColumnSeparator)[0])?.When;
            }
            whenField = target.Key;
            whenEquals = answer.Trim();
        }
        if (CaseStudyError(f, req, type, section, out var milestone) is { } caseStudyError) return caseStudyError;
        var saving = req.CaseStudy == AppFormCaseStudy.Saving;
        extras = new Extras(photos, whenField, whenEquals, maxLength, min, max, Stored(milestone), string.IsNullOrEmpty(req.CaseStudy) ? null : req.CaseStudy,
            req.CaseStudy == AppFormCaseStudy.Compare ? req.CaseStudyBetter : null, saving && !string.IsNullOrEmpty(req.CaseStudyFigure) ? req.CaseStudyFigure : null);
        return null;
    }

    /// <summary>
    /// 2026-12-23 (approved design app-forms-sections-design.html): the milestone a field is asked at (its section's, when that has one)
    /// and what the case study does with it.
    /// </summary>
    private static string? CaseStudyError(EffectiveAppForm f, FieldRequest req, string type, string section, out int? milestone)
    {
        milestone = req.Milestone;
        if (!AppFormSections.Editable(f.Spec))
            return req.Milestone is null && string.IsNullOrEmpty(req.CaseStudy) ? null : "Only the handholding form has milestones and a case study.";
        if (req.Milestone is not (null or 1 or 3)) return "Please choose the milestones it is asked at.";
        if (f.Sections.First(s => s.Key == section) is { Milestone: { } only } home)
        {
            if (req.Milestone is { } other && other != only) return $"The section \"{home.Label}\" is asked at Milestone {only} only.";
            milestone = only;
        }
        if (string.IsNullOrEmpty(req.CaseStudy)) return null;
        if (req.CaseStudy is not (AppFormCaseStudy.Saving or AppFormCaseStudy.Compare)) return "Please choose what the case study shows.";
        if (type is not (AppFieldTypes.Number or AppFieldTypes.Decimal)) return "Only a number can be shown in the case study.";
        if (req.CaseStudy == AppFormCaseStudy.Saving)
        {
            if (milestone == 1) return "A saving is asked at Milestone 3: choose Milestone 3 only, or both milestones.";
            return !string.IsNullOrEmpty(req.CaseStudyFigure) && (req.CaseStudyFigure == Documents.CaseStudySettings.EnergyMix || Documents.CaseStudySettings.Field(req.CaseStudyFigure) is null)
                ? "Unknown figure." : null;
        }
        if (milestone is not null) return "Before and after needs a field asked at both milestones.";
        return req.CaseStudyBetter is AppFormCaseStudy.Lower or AppFormCaseStudy.Higher ? null : "Please choose if lower or higher is better.";
    }

    // ---------- 2026-12-23 (migration 0270): sections ----------

    /// <summary>The user: "I want to disable the highlighted section. … I want to add new section also."</summary>
    [HttpPost("{form}/sections")]
    public async Task<ActionResult<AddedResponse>> AddSection(string form, SectionRequest req, CancellationToken ct)
    {
        if (await SectionsForm(form, ct) is not { } f) return NotFound();
        if (SectionError(f, null, req) is { } error) return this.Problem400(error);
        if (f.Sections.Count(s => s.Custom) >= MaxCustomSections) return this.Problem400($"A form can have at most {MaxCustomSections} sections of your own.");
        var order = f.Sections.Select(s => s.Key).ToList();
        var at = order.Count;
        if (req.After is { } after)
        {
            at = after.Length == 0 ? 0 : order.FindIndex(k => string.Equals(k, after, StringComparison.OrdinalIgnoreCase)) + 1;
            if (after.Length > 0 && at == 0) return this.Problem400("Unknown section.");
        }
        var key = NewSectionKey(f, req.Label!);
        order.Insert(at, key);
        var row = new AppFormFieldRow(f.Spec.Key, AppFormSections.Prefix + key, true, req.Label!.Trim(), Clean(req.Help), AppFormSections.Type, null, true,
            (at + 1) * 10, null, null, null, null, Milestones: Stored(req.Milestone));
        if (await WriteAsync(() => db.InTransactionAsync(async tx =>
            {
                var store = forms.Store.On(tx);
                await store.SaveFieldAsync(row, UserId, ct);
                await store.SaveOrderAsync(f.Spec.Key, SectionOrder(order), UserId, ct);
            }, ct), "add a section to", f) is { } failed)
            return failed;
        log.LogInformation("App form {Form}: section {Key} added by {UserId}", f.Spec.Key, key, UserId);
        return new AddedResponse("Section added. It is asked once it has fields.", key);
    }

    [HttpPut("{form}/sections")]
    public async Task<ActionResult<MessageResponse>> SaveSection(string form, SectionRequest req, CancellationToken ct)
    {
        if (await SectionsForm(form, ct) is not { } f || SectionOf(f, req.Key) is not { } section) return NotFound();
        if (SectionError(f, section, req) is { } error) return this.Problem400(error);
        if (!section.Custom && req.Milestone is not null) return this.Problem400("A standard section is asked at Milestones 1 and 3.");
        // The fields of a section asked at one milestone are asked there too; back at both, a saving stays at Milestone 3.
        var moved = new List<AppFormFieldRow>();
        if (section.Custom && req.Milestone != section.Milestone)
        {
            var own = f.CustomFields.Where(x => x.Section == section.Key).ToList();
            if (req.Milestone is not null && own.FirstOrDefault(x => x.CaseStudy == AppFormCaseStudy.Compare) is { } compared)
                return this.Problem400($"\"{compared.Label}\" is shown before and after in the case study, so its section must be asked at both milestones.");
            if (req.Milestone == 1 && own.FirstOrDefault(x => x.CaseStudy == AppFormCaseStudy.Saving) is { } saving)
                return this.Problem400($"\"{saving.Label}\" is a saving, which is asked at Milestone 3.");
            var rows = await forms.Store.FieldsAsync(f.Spec.Key, ct);
            moved = rows.Where(x => x.Custom && !AppFormSections.IsRow(x) && own.Any(o => string.Equals(o.Key, x.FieldKey, StringComparison.OrdinalIgnoreCase)))
                .Select(x => x with { Milestones = Stored(req.Milestone ?? (x.CaseStudy == AppFormCaseStudy.Saving ? 3 : null)) }).ToList();
        }
        var label = req.Label!.Trim();
        var row = SectionRow(f, section, label, Clean(req.Help), section.Enabled) with { Milestones = section.Custom ? Stored(req.Milestone) : null };
        if (await WriteAsync(() => db.InTransactionAsync(async tx =>
            {
                var store = forms.Store.On(tx);
                await SaveSectionAsync(store, row, ct);
                foreach (var x in moved) await store.SaveFieldAsync(x, UserId, ct);
            }, ct), "save a section of", f) is { } failed)
            return failed;
        log.LogInformation("App form {Form}: section {Key} saved by {UserId}", f.Spec.Key, section.Key, UserId);
        return new MessageResponse("Section saved.");
    }

    [HttpPut("{form}/sections/enabled")]
    public async Task<ActionResult<MessageResponse>> SetSectionEnabled(string form, EnabledRequest req, CancellationToken ct)
    {
        if (await SectionsForm(form, ct) is not { } f || SectionOf(f, req.Key) is not { } section) return NotFound();
        if (!req.Enabled && f.Sections.All(s => !s.Enabled || s.Key == section.Key || !f.Fields.Any(x => x.Section == s.Key && x.Enabled) || s.Milestone is not null))
            return this.Problem400("At least one section asked at both milestones must stay on.");
        var row = SectionRow(f, section, section.Label, section.Help, req.Enabled);
        if (await WriteAsync(() => db.InTransactionAsync(tx => SaveSectionAsync(forms.Store.On(tx), row, ct), ct), "change a section of", f) is { } failed) return failed;
        log.LogInformation("App form {Form}: section {Key} {State} by {UserId}", f.Spec.Key, section.Key, req.Enabled ? "switched on" : "switched off", UserId);
        return new MessageResponse(req.Enabled ? $"\"{section.Label}\" is on. New cases are asked its fields."
            : $"\"{section.Label}\" is off. New cases are not asked its fields.");
    }

    /// <summary>Every section, in the new order.</summary>
    [HttpPut("{form}/sections/order")]
    public async Task<ActionResult<MessageResponse>> OrderSections(string form, OrderRequest req, CancellationToken ct)
    {
        if (await SectionsForm(form, ct) is not { } f) return NotFound();
        var keys = req.Keys ?? [];
        if (keys.Count != f.Sections.Count || keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Count || !keys.All(k => SectionOf(f, k) is not null))
            return this.Problem400("The list of sections does not match the form. Please reload the page.");
        if (await WriteAsync(() => forms.Store.SaveOrderAsync(f.Spec.Key, SectionOrder(keys.Select(k => SectionOf(f, k)!.Key)), UserId, ct), "reorder the sections of", f) is { } failed)
            return failed;
        log.LogInformation("App form {Form}: sections reordered by {UserId}", f.Spec.Key, UserId);
        return new MessageResponse("Order saved.");
    }

    /// <summary>An added section, while no case has an answer to one of its fields; its fields go with it.</summary>
    [HttpPost("{form}/sections/delete")]
    public async Task<ActionResult<MessageResponse>> DeleteSection(string form, KeyRequest req, CancellationToken ct)
    {
        if (await SectionsForm(form, ct) is not { } f || SectionOf(f, req.Key) is not { } section) return NotFound();
        if (!section.Custom) return this.Problem400("A standard section cannot be deleted. Switch it off instead.");
        var own = f.CustomFields.Where(x => x.Section == section.Key).ToList();
        if (await forms.Store.HasAnswersAsync(f.Spec.Key, own.Select(x => x.Key).ToList(), ct))
            return this.Problem400($"\"{section.Label}\" has answers, so it cannot be deleted. Switch it off instead; its answers are kept.");
        if (f.CustomFields.FirstOrDefault(x => x.Section != section.Key && x.When is { } w && own.Any(o => string.Equals(o.Key, w.Field, StringComparison.OrdinalIgnoreCase))) is { } depends)
            return this.Problem400($"\"{depends.Label}\" is asked only for an answer of this section. Change or remove its condition first.");
        if (await WriteAsync(() => db.InTransactionAsync(async tx =>
            {
                var store = forms.Store.On(tx);
                foreach (var x in own)
                {
                    foreach (var c in x.Columns ?? []) await store.DeleteCustomAsync(f.Spec.Key, x.Key + AppFormCatalogue.ColumnSeparator + c.Key, ct);
                    await store.DeleteCustomAsync(f.Spec.Key, x.Key, ct);
                }
                await store.DeleteCustomAsync(f.Spec.Key, AppFormSections.Prefix + section.Key, ct);
            }, ct), "delete a section of", f) is { } failed)
            return failed;
        log.LogInformation("App form {Form}: section {Key} and its {Count} fields deleted by {UserId}", f.Spec.Key, section.Key, own.Count, UserId);
        return new MessageResponse($"\"{section.Label}\" is deleted.");
    }

    public const int MaxCustomSections = 20;

    private async Task<EffectiveAppForm?> SectionsForm(string form, CancellationToken ct) =>
        await forms.GetAsync(host.System, form, ct) is { } f && AppFormSections.Editable(f.Spec) ? f : null;

    private static AppSection? SectionOf(EffectiveAppForm f, string? key) => f.Sections.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

    private static List<(string, int)> SectionOrder(IEnumerable<string> keys) => keys.Select((k, i) => (AppFormSections.Prefix + k, (i + 1) * 10)).ToList();

    private static string? SectionError(EffectiveAppForm f, AppSection? section, SectionRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Label)) return "Please enter the name of the section.";
        if (LabelError(req.Label, req.Help) is { } error) return error;
        if (req.Milestone is not (null or 1 or 3)) return "Please choose the milestones it is asked at.";
        return f.Sections.Any(s => s.Key != section?.Key && string.Equals(s.Label.Trim(), req.Label.Trim(), StringComparison.OrdinalIgnoreCase))
            ? "Another section already has this name." : null;
    }

    /// <summary>The section's row; a standard one keeps only what differs from the catalogue.</summary>
    private static AppFormFieldRow SectionRow(EffectiveAppForm f, AppSection s, string label, string? help, bool enabled) =>
        new(f.Spec.Key, AppFormSections.Prefix + s.Key, s.Custom, label == s.StandardLabel ? null : label, help, s.Custom ? AppFormSections.Type : null, null, enabled,
            s.Custom || s.Order != (f.Spec.Sections.ToList().FindIndex(x => x.Key == s.Key) + 1) * 10 ? s.Order : null, null, null, null, null, Milestones: Stored(s.Milestone));

    private Task SaveSectionAsync(IAppFormStore store, AppFormFieldRow row, CancellationToken ct) =>
        row is { Custom: false, Label: null, Help: null, Enabled: true, SortOrder: null }
            ? store.ResetAsync(row.FormKey, row.FieldKey, ct) : store.SaveFieldAsync(row, UserId, ct);

    /// <summary>sec_ and the name in lower case, unique in the form (the column Section holds 50 characters).</summary>
    private static string NewSectionKey(EffectiveAppForm f, string label)
    {
        var slug = Slug(label);
        var key = "sec_" + (slug.Length > 0 ? slug : "section");
        var candidate = key;
        for (var n = 2; SectionOf(f, candidate) is not null; n++) candidate = $"{key}_{n}";
        return candidate;
    }

    /// <summary>2026-12-13 (Admin audit follow-up): the limits' column is decimal(19,6): under 10^13 either way.</summary>
    public const decimal MaxLimit = 10_000_000_000_000m;

    public const string LimitMessage = "The smallest and largest answer must be between -9,999,999,999,999 and 9,999,999,999,999.";

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): a Yes / No or choice field whose answer another field depends on (WhenField / WhenEquals)
    /// keeps that answer: otherwise the other field would never be asked while the page shows it as "Shown".
    /// </summary>
    private static string? DependentsError(EffectiveAppForm f, AppField field, string type, IReadOnlyList<string>? options)
    {
        IReadOnlyList<string>? answers = type == AppFieldTypes.YesNo ? ["Yes", "No"] : AppFieldTypes.Conditional.Contains(type) ? options ?? [] : null;
        foreach (var d in f.CustomFields)
        {
            if (d.When is not { } w || string.Equals(d.Key, field.Key, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(w.Field.Split(AppFormCatalogue.ColumnSeparator)[0], field.Key, StringComparison.OrdinalIgnoreCase))
                continue;
            if (answers is null || !answers.Any(a => string.Equals(a.Trim(), w.EqualsValue.Trim(), StringComparison.OrdinalIgnoreCase)))
                return $"\"{d.Label}\" is asked only when this field is \"{w.EqualsValue}\". Keep that answer, or change or remove the condition of \"{d.Label}\" first.";
        }
        return null;
    }

    /// <summary>2026-12-09: a column of the Admin's repeating entries edited on its own (any own type but repeating entries).</summary>
    private static string? ColumnError(FieldRequest req, out string type, out List<string>? options, out int? photos)
    {
        type = req.Type?.Trim().ToLowerInvariant() ?? "";
        options = null;
        photos = null;
        if (LabelError(req.Label, req.Help) is { } error) return error;
        if (!AppFieldTypes.CustomColumn.Contains(type)) return "Please choose the type of the column.";
        if (AppFieldTypes.IsChoice(type))
        {
            options = (req.Options ?? []).Select(o => o?.Trim() ?? "").Where(o => o.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (options.Count == 0) return "Please add at least one choice.";
            if (options.Count > AppFormRules.MaxOptions || options.Any(o => o.Length > AppFormRules.MaxOptionLength)) return "The choices are too many or too long.";
        }
        if (type == AppFieldTypes.Photo)
        {
            photos = req.MaxItems ?? AppFieldTypes.DefaultPhotos;
            if (photos < 1 || photos > AppFieldTypes.MaxPhotos) return $"A photo column takes 1 to {AppFieldTypes.MaxPhotos} photos.";
        }
        return null;
    }

    /// <summary>Stored as 1, or null (not validated).</summary>
    private static bool? Validated(FieldRequest req) => req.ValidationRequired ? true : null;

    private string? ValidationError(EffectiveAppForm f, FieldRequest req) =>
        req.ValidationRequired && !f.Spec.CanValidate(host.System)
            ? "The answers to this form are not checked by an assessor, so its fields cannot be \"Validation required\"."
            : null;

    private static string? Clean(string? help) => string.IsNullOrWhiteSpace(help) ? null : help.Trim();

    /// <summary>cf_ and the label in lower case (letters and digits), unique in the form; it never changes afterwards.</summary>
    private static string NewKey(EffectiveAppForm f, string label)
    {
        var core = Slug(label);
        var key = "cf_" + (core.Length > 0 ? core : "field");
        var candidate = key;
        for (var n = 2; f.Find(candidate) is not null || f.CustomFields.Any(c => string.Equals(c.Key, candidate, StringComparison.OrdinalIgnoreCase)); n++)
            candidate = $"{key}_{n}";
        return candidate;
    }

    /// <summary>The label's letters and digits in lower case, up to 30 characters.</summary>
    private static string Slug(string label)
    {
        var slug = new StringBuilder();
        foreach (var ch in label.Trim().ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(ch);
            else if (slug.Length > 0 && slug[^1] != '_') slug.Append('_');
            if (slug.Length >= 30) break;
        }
        return slug.ToString().Trim('_');
    }

    private async Task<ActionResult?> WriteAsync(Func<Task> write, string what, EffectiveAppForm f)
    {
        try
        {
            await write();
            return null;
        }
        catch (SqlException ex)
        {
            var missing = ex.Errors is { Count: > 0 } && ex.Number is 207 or 208;
            log.LogError(ex, "Could not {What} the app form {Form}", what, f.Spec.Key);
            // 2026-12-13 (Admin audit follow-up): the writes are one transaction, so nothing was saved; the migration hint only when
            // the table or a column is missing (it was shown for any error, e.g. a limit too large, while the field was live).
            return this.Problem400(missing
                ? "The form could not be saved." + MigrationHint
                : "The form could not be saved, and nothing was changed. Please check the values and try again.");
        }
    }
}
