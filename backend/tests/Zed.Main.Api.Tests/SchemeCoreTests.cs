using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Incentives.Applicant;
using static Zed.Portal.Features.Incentives.Applicant.ApplicantForm;
using static Zed.Portal.Features.Incentives.SchemeEligibility;

namespace Zed.Main.Api.Tests;

/// <summary>2026-11-20 (approved design): the incentive schemes' core rules (definitions, claim window, grading, amounts).</summary>
public sealed class SchemeCoreTests
{
    private static readonly string[] Levels = ["Bronze", "Silver", "Gold", "ZEDX"];

    [Fact]
    public void The_two_templates_are_valid_definitions()
    {
        Assert.Null(SchemeRules.Problem(SchemeTemplates.FinancialAssistance(), Levels));
        Assert.Null(SchemeRules.Problem(SchemeTemplates.TechnologyUpgradation(), Levels));
        // Round trip through the stored JSON.
        var tu = SchemeRules.Parse(SchemeRules.Serialize(SchemeTemplates.TechnologyUpgradation()))!;
        Assert.Equal(SchemeTemplates.DirectTuCode, tu.Code);
        Assert.True(tu.Form.Sections[0].Repeating);
        Assert.Equal(SchemeRules.PickTechnologies, tu.Form.Sections[0].Pick!.Kind);
    }

    [Fact]
    public void Bad_definitions_are_refused_with_the_reason()
    {
        var tu = SchemeTemplates.TechnologyUpgradation();
        Assert.Contains("code", SchemeRules.Problem(tu with { Code = "tu direct" }, Levels));
        Assert.Contains("level", SchemeRules.Problem(tu with { Activation = new() { Mode = SchemeRules.Levels, Levels = [] } }, Levels));
        Assert.Contains("Unknown level", SchemeRules.Problem(tu with { Activation = new() { Mode = SchemeRules.Levels, Levels = ["Platinum"] } }, Levels));
        Assert.Contains("0–100", SchemeRules.Problem(tu with { Grading = new() { Mode = SchemeRules.BySize, Rows = [new("Micro", 120, 1000)] } }, Levels));
        var noClaim = tu with { Form = tu.Form with { Sections = [tu.Form.Sections[0] with { Fields = tu.Form.Sections[0].Fields.Select(f => f with { IsClaim = false }).ToList() }] } };
        Assert.Equal("Mark one amount field as the claim.", SchemeRules.Problem(noClaim, Levels));
        var badDate = tu with { Form = tu.Form with { Sections = [tu.Form.Sections[0] with { Fields = [.. tu.Form.Sections[0].Fields, new FormField { Key = "x", Label = "X", Type = "date", DateMin = "yesterday" }] }] } };
        Assert.Contains("earliest date", SchemeRules.Problem(badDate, Levels));
        // 2026-12-09: each file's size limit (documents and photos, 1-5 MB) and a document rule within one section.
        var fa = SchemeTemplates.FinancialAssistance();
        SchemeDefinition WithField(Func<FormField, FormField> change) => fa with
        {
            Form = fa.Form with { Sections = fa.Form.Sections.Select(s => s with { Fields = s.Fields.Select(change).ToList() }).ToList() },
        };
        Assert.Null(SchemeRules.Problem(WithField(f => f.Key == "invoice_copy" ? f with { MaxFileMb = 2 } : f), Levels));
        Assert.Contains("each file 1–5 MB", SchemeRules.Problem(WithField(f => f.Key == "invoice_copy" ? f with { MaxFileMb = 6 } : f), Levels));
        Assert.Contains("each file 1–5 MB", SchemeRules.Problem(WithField(f => f.Key == "invoice_no" ? f with { MaxFileMb = 2 } : f), Levels));
        var otherSection = fa.Form.Sections.SelectMany(s => s.Fields.Where(f => f.Type == "document").Select(f => (s.Key, f.Key))).First(x => x.Item1 != "expenditure").Item2;
        var mixed = fa with { Form = fa.Form with { Rules = [new("AtLeast", 2, ["invoice_copy", otherSection], null)] } };
        Assert.Equal("A document rule's documents must all be in the same section.", SchemeRules.Problem(mixed, Levels));
    }

    private static UnitFacts Unit(params Certificate[] certs) =>
        new("ZEDM000005", "Micro", "24", true, new DateTime(2026, 1, 1), certs, [], null);

    [Fact]
    public void The_built_in_financial_assistance_scheme_is_valid() =>
        Assert.Null(SchemeRules.Problem(SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode), Levels));

    private static Certificate Cert(string level, string no, int rank, DateTime? on = null) => new(level, no, on ?? new DateTime(2026, 11, 14), null, rank);

    [Fact]
    public void The_window_is_the_highest_active_level_the_scheme_covers()
    {
        var activation = new SchemeActivation { Mode = SchemeRules.Levels, Levels = ["Bronze", "Silver"] };
        var grading = new SchemeGrading { Mode = SchemeRules.ByLevel, Rows = [new("Bronze", 75, 50000), new("Silver", 60, 50000)] };

        var w = Window(activation, grading, Unit(Cert("Bronze", "B-1", 1)), out var locked);
        Assert.Equal(("Bronze", "B-1", 75m), (w!.Level, w.CertRef, w.Grade!.SharePercent));
        Assert.Null(locked);

        // An upgrade closes the lower level's window and opens the higher one.
        w = Window(activation, grading, Unit(Cert("Bronze", "B-1", 1), Cert("Silver", "S-1", 2)), out _);
        Assert.Equal(("Silver", "S-1"), (w!.Level, w.CertRef));

        // A level the scheme does not cover (here Gold) closes it.
        Assert.Null(Window(activation, grading, Unit(Cert("Bronze", "B-1", 1), Cert("Gold", "G-1", 3)), out locked));
        Assert.Equal("levelNotCovered", locked);

        Assert.Null(Window(activation, grading, Unit(), out locked));
        Assert.Equal("notCertified", locked);
        Assert.Null(Window(activation, grading, Unit(Cert("Bronze", "B-1", 1)) with { Benefits = false }, out locked));
        Assert.Equal("notEligible", locked);
    }

    [Fact]
    public void Registration_and_handholding_windows_and_size_grading()
    {
        var bySize = new SchemeGrading { Mode = SchemeRules.BySize, Rows = [new("Micro", 80, 300000), new("Small", 60, 300000)] };
        var w = Window(new SchemeActivation { Mode = SchemeRules.Registration }, bySize, Unit(), out _);
        Assert.Equal((SchemeRules.Registration, "ZEDM000005", 80m), (w!.Level, w.CertRef, w.Grade!.SharePercent));

        Assert.Null(Window(new SchemeActivation { Mode = SchemeRules.Handholding }, bySize, Unit(), out var locked));
        Assert.Equal("handholding", locked);
        var withHh = Unit() with { Handholding = new HandholdingRow("77", new DateTime(2026, 10, 1)) };
        w = Window(new SchemeActivation { Mode = SchemeRules.Handholding }, bySize, withHh, out _);
        Assert.Equal((SchemeRules.Handholding, "77"), (w!.Level, w.CertRef));
    }

    [Fact]
    public void The_size_additional_share_adds_to_the_level_share_up_to_100_and_keeps_the_level_maximum()
    {
        // 2026-11-24 (the user: "Micro 80 + 10").
        var grading = new SchemeGrading
        {
            Mode = SchemeRules.ByLevel, Rows = [new("Bronze", 80, 50000), new("Silver", 95, 100000)],
            SizeAdditional = [new("Micro", 10), new("Small", 5), new("Medium", 0)],
        };
        var micro = Unit(Cert("Bronze", "B-1", 1)) with { Size = "Micro" };
        Assert.Equal((90m, 50000m), (Grade(grading, "Bronze", micro)!.SharePercent, Grade(grading, "Bronze", micro)!.MaxAmount));
        Assert.Equal(85m, Grade(grading, "Bronze", micro with { Size = "Small" })!.SharePercent);
        Assert.Equal(80m, Grade(grading, "Bronze", micro with { Size = "Medium" })!.SharePercent);
        Assert.Equal(80m, Grade(grading, "Bronze", micro with { Size = null })!.SharePercent);
        Assert.Equal(100m, Grade(grading, "Silver", micro)!.SharePercent); // 95 + 10, at most 100
        Assert.Equal(45000m, Eligible(50000, Grade(grading, "Bronze", micro)));
        Assert.Equal(50000m, Eligible(80000, Grade(grading, "Bronze", micro))); // the level's maximum

        var fa = SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode);
        Assert.Null(SchemeRules.Problem(fa with { Grading = fa.Grading with { SizeAdditional = [new("Micro", 10)] } }, Levels));
        Assert.Contains("unknown enterprise size", SchemeRules.Problem(fa with { Grading = fa.Grading with { SizeAdditional = [new("Tiny", 10)] } }, Levels));
        Assert.Contains("0–100", SchemeRules.Problem(fa with { Grading = fa.Grading with { SizeAdditional = [new("Micro", 120)] } }, Levels));
        Assert.Contains("listed twice", SchemeRules.Problem(fa with { Grading = fa.Grading with { SizeAdditional = [new("Micro", 1), new("Micro", 2)] } }, Levels));
    }

    // 2026-12-29 (the user's rule 5): the share is what the Admin set; an additional share only for a special category the Admin entered one for.
    private static readonly SchemeGrading Flat75 = new()
    {
        Mode = SchemeRules.BySize, Rows = [new("Micro", 75, 300000), new("Small", 75, 300000), new("Medium", 75, 300000)],
    };

    [Fact]
    public void A_flat_75_percent_is_75_for_every_size_and_special_category()
    {
        foreach (var size in SchemeRules.Sizes)
            foreach (var category in SchemeRules.Categories.Keys.Append(0))
                Assert.Equal((75m, 300000m), Pair(Grade(Flat75, "Gold", Unit() with { Size = size, Categories = [category] })));
        // Blank and 0 are the same: nothing added.
        var zero = Flat75 with { CategoryAdditional = [new(2, 0)] };
        Assert.Equal(75m, Grade(zero, "Gold", Unit() with { Categories = [2] })!.SharePercent);
        Assert.Equal("75% of the cost (max. Rs. 3,00,000/-)", CardAmounts.FromGrading(zero));
    }

    [Fact]
    public void The_special_category_extra_goes_to_that_category_only_the_highest_one_counts_and_100_and_the_maximum_hold()
    {
        var on = Flat75 with { CategoryAdditional = [new(2, 10), new(1, 5), new(8, 40)] };
        decimal Of(params int[] categories) => Grade(on, "Gold", Unit() with { Categories = categories })!.SharePercent;
        Assert.Equal((75m, 85m, 75m), (Of(), Of(2), Of(3)));
        Assert.Equal(85m, Of(1, 2));                       // the highest one, not 75 + 5 + 10
        Assert.Equal(100m, Of(2, 8));                      // 75 + 40, at most 100
        var woman = Grade(on, "Gold", Unit() with { Categories = [2] });
        Assert.Equal((85000m, 300000m), (Eligible(100000, woman), Eligible(1000000, woman))); // the maximum stays
        Assert.Equal("Up to 100% of the cost (max. Rs. 3,00,000/-)", CardAmounts.FromGrading(on));

        // By level (Financial Assistance and the other schemes) it adds to the size's extra.
        var byLevel = new SchemeGrading
        {
            Mode = SchemeRules.ByLevel, Rows = [new("Bronze", 75, 50000)], SizeAdditional = [new("Micro", 5)],
            CategoryAdditional = [new(3, 10)],
        };
        Assert.Equal((90m, 50000m), Pair(Grade(byLevel, "Bronze", Unit() with { Categories = [3] })));
        Assert.Equal(85m, Grade(byLevel, "Bronze", Unit() with { Size = "Small", Categories = [3] })!.SharePercent);
        Assert.Equal("Up to 80% of the cost (max. Rs. 50,000/-)", CardAmounts.FromGrading(byLevel with { CategoryAdditional = [] }));
    }

    [Fact]
    public void The_special_category_extra_is_checked_and_stored()
    {
        var tu = SchemeTemplates.TechnologyUpgradation();
        Assert.Empty(tu.Grading.CategoryAdditional);
        SchemeDefinition With(params CategoryShare[] rows) => tu with { Grading = tu.Grading with { CategoryAdditional = rows } };
        Assert.Null(SchemeRules.Problem(With(new(2, 10), new(8, 7.5m)), Levels));
        Assert.Contains("unknown special category 9", SchemeRules.Problem(With(new CategoryShare(9, 10)), Levels));
        Assert.Contains("unknown special category 0", SchemeRules.Problem(With(new CategoryShare(0, 10)), Levels));
        Assert.Contains("Woman-owned MSME: the additional share is 0–100", SchemeRules.Problem(With(new CategoryShare(2, 101)), Levels));
        Assert.Contains("2 decimals", SchemeRules.Problem(With(new CategoryShare(2, 1.234m)), Levels));
        Assert.Contains("listed twice", SchemeRules.Problem(With(new(2, 1), new(2, 2)), Levels));
        var back = SchemeRules.Parse(SchemeRules.Serialize(With(new CategoryShare(2, 10))))!.Grading;
        Assert.Equal((2, 10m), (back.CategoryAdditional[0].Category, back.CategoryAdditional[0].AdditionalPercent));
        Assert.Equal(Zed.Portal.Features.Staff.Fees.SubsidySwitchController.Categories.Keys.Order(), SchemeRules.Categories.Keys.Order());
    }

    private static (decimal, decimal) Pair(SchemeGrade? g) => (g!.SharePercent, g.MaxAmount);

    [Theory]
    [InlineData(300000.75, 80, 300000, 240000)]   // whole rupees, then the share
    [InlineData(500000, 80, 300000, 300000)]      // capped
    [InlineData(0, 80, 300000, 0)]
    public void The_eligible_amount_is_the_share_of_the_claim_up_to_the_cap(decimal claim, decimal share, decimal cap, decimal expected) =>
        Assert.Equal(expected, Eligible(claim, new SchemeGrade("Micro", share, cap)));

    [Fact]
    public void The_claim_adds_the_claim_amounts_of_the_saved_items()
    {
        var form = SchemeTemplates.TechnologyUpgradation().Form;
        var answers = new FormAnswers
        {
            Sections = new()
            {
                ["technologies"] =
                [
                    new FormItem { Pick = "T1", Saved = true, Values = new() { ["amount_paid"] = "240000" } },
                    new FormItem { Pick = "T2", Saved = true, Values = new() { ["amount_paid"] = "60000.50" } },
                    new FormItem { Pick = "T3", Saved = false, Values = new() { ["amount_paid"] = "99999" } },
                ],
            },
        };
        Assert.Equal(300000.50m, answers.Claim(form));
        // Through the stored JSON.
        Assert.Equal(300000.50m, FormAnswers.Parse(answers.Serialize()).Claim(form));
    }

    [Fact]
    public void Card_settings_become_an_activation()
    {
        Assert.Equal(SchemeRules.Registration, FromCardSetting(["Registration"], ["Bronze"]).Mode);
        var a = FromCardSetting([], ["Bronze", "Silver", "Gold"]);
        Assert.Equal(["Bronze", "Silver", "Gold"], a.Levels);
    }

    [Fact]
    public void The_status_maps_to_the_legacy_verification_status()
    {
        Assert.Equal(1, SchemeApplications.VerificationStatus(SchemeApplications.Submitted));
        Assert.Equal(3, SchemeApplications.VerificationStatus(SchemeApplications.Qc));
        Assert.Equal(4, SchemeApplications.VerificationStatus(SchemeApplications.Approved));
        Assert.Equal(5, SchemeApplications.VerificationStatus(SchemeApplications.Rejected));
        Assert.Equal(SchemeApplications.Paid, SchemeApplications.StatusOf(new SchemeApplications.Row { SchemeStatus = SchemeApplications.Approved, VerificationStatus = 6 }));
    }

    [Fact]
    public void Onsite_statuses_and_check_stages()
    {
        // Phase 2 (2026-11-20): the onsite stage is "under verification" for the legacy pages.
        foreach (var s in new[] { SchemeApplications.OnsiteAllot, SchemeApplications.OnsiteWithAgency, SchemeApplications.OnsiteWithAssessor, SchemeApplications.OnsiteVisit })
            Assert.Equal(2, SchemeApplications.VerificationStatus(s));

        var desk = new FormField { Key = "a", Label = "A", Type = "text", AssessorChecks = true };
        var onsite = desk with { CheckStage = SchemeRules.StageOnsite };
        var both = desk with { CheckStage = SchemeRules.StageBoth };
        Assert.Equal(SchemeRules.StageDesktop, SchemeRules.StageOf(desk));
        // Desktop + Onsite: each stage checks its own fields; "both" is checked twice.
        Assert.True(SchemeRules.DesktopChecks(desk, SchemeRules.DesktopOnsite));
        Assert.False(SchemeRules.OnsiteChecks(desk, SchemeRules.DesktopOnsite));
        Assert.False(SchemeRules.DesktopChecks(onsite, SchemeRules.DesktopOnsite));
        Assert.True(SchemeRules.OnsiteChecks(onsite, SchemeRules.DesktopOnsite));
        Assert.True(SchemeRules.DesktopChecks(both, SchemeRules.DesktopOnsite) && SchemeRules.OnsiteChecks(both, SchemeRules.DesktopOnsite));
        // A Desktop-only scheme checks everything at the desktop, nothing onsite.
        Assert.True(SchemeRules.DesktopChecks(onsite, SchemeRules.Desktop));
        Assert.False(SchemeRules.OnsiteChecks(both, SchemeRules.Desktop));
        Assert.False(SchemeRules.OnsiteChecks(onsite with { AssessorChecks = false }, SchemeRules.DesktopOnsite));
    }

    [Fact]
    public void Onsite_places_and_photo_items_follow_the_saved_items()
    {
        var tu = SchemeTemplates.TechnologyUpgradation();
        var section = tu.Form.Sections[0];
        var first = section.Fields.First(f => f.Type is "text" or "amount");
        var def = tu with
        {
            Verification = tu.Verification with { Flow = SchemeRules.DesktopOnsite },
            Form = tu.Form with { Sections = [section with { Fields = section.Fields.Select(f => f.Key == first.Key ? f with { AssessorChecks = true, CheckStage = SchemeRules.StageOnsite } : f with { CheckStage = null }).ToList() }] },
        };
        Assert.Null(SchemeRules.Problem(def, Levels));
        var answers = new FormAnswers
        {
            Sections = new()
            {
                [section.Key] =
                [
                    new FormItem { Pick = "T1", PickName = "Solar", Saved = true, Values = new() { [first.Key] = "x" } },
                    new FormItem { Pick = "T2", Saved = false, Values = new() { [first.Key] = "y" } },
                ],
            },
        };
        var places = SchemeApplications.OnsitePlacesOf(def, answers);
        Assert.Equal([SchemeApplications.PathOf(section.Key, 0, first.Key)], places.Select(p => p.Path));
        Assert.Equal("onsite:" + places[0].Path, SchemeApplications.OnsiteKey(places[0].Path));
        var items = SchemeApplications.OnsiteItemsOf(def, answers);
        Assert.Single(items);
        Assert.EndsWith("1 – Solar", items[0].Title);
        Assert.Equal($"onsite/{section.Key}/0", SchemeApplications.OnsitePhotoName(section.Key, 0));
        // A Desktop-only scheme has nothing to check onsite.
        Assert.Empty(SchemeApplications.OnsitePlacesOf(def with { Verification = def.Verification with { Flow = SchemeRules.Desktop } }, answers));
    }

    // ----- 2026-11-20: the legacy validations carried over, the grading coverage, the claim window's edge cases -----

    [Fact]
    public void The_templates_carry_the_legacy_validations()
    {
        var fa = SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode);
        Assert.Null(SchemeRules.Problem(fa, Levels));
        var category = fa.Form.Sections[0].Fields.Single(f => f.Key == "category");
        Assert.Equal(["Quality", "Product", "Testing"], category.Options);
        // 3 files per document (MsmeFinancialAssistanceController.MaxDocumentsPerType), in both templates.
        var docs = fa.Form.Sections.Concat(SchemeTemplates.TechnologyUpgradation().Form.Sections).SelectMany(s => s.Fields).Where(f => f.Type == "document").ToList();
        Assert.NotEmpty(docs);
        Assert.All(docs, d => Assert.Equal(3, d.MaxFiles));
        Assert.Equal(Zed.Portal.Features.Msme.Schemes.MsmeFinancialAssistanceController.MaxDocumentsPerType, SchemeRules.MaxFilesPerField);
        // The CA certificate stays optional: two invoice copies satisfy the "at least 2" rule.
        Assert.False(fa.Form.Sections[1].Fields.Single(f => f.Key == "ca_certificate").Required);
        Assert.Equal(["ca_certificate", "invoice_copy"], fa.Form.Rules.Single().Fields);
        // The invoice number cannot be claimed twice for the same certificate number (2026-12-29); amounts start above 0.
        var invoice = fa.Form.Sections[1].Fields.Single(f => f.Key == "invoice_no");
        Assert.Equal((true, "certificate.certificate_no"), (invoice.Unique, invoice.UniqueWith));
        Assert.Equal(0.01m, fa.Form.Sections[1].Fields.Single(f => f.Key == "amount_paid").Min);
        // Each template has its own applicant texts.
        Assert.Contains("Financial Assistance", fa.Disclaimer);
        Assert.Contains("technolog", SchemeTemplates.TechnologyUpgradation().Disclaimer);
        Assert.NotNull(fa.Declaration);
        Assert.Equal(SchemeTemplates.Version, fa.TemplateVersion);
    }

    [Fact]
    public void Grading_must_cover_every_activation_level_or_size()
    {
        // The template grades ZED-X too (2026-12-18); without its row a ZED-X activation is refused.
        var template = SchemeTemplates.FinancialAssistance();
        Assert.Null(SchemeRules.Problem(template, Levels));
        var fa = template with { Grading = template.Grading with { Rows = [.. template.Grading.Rows.Where(r => r.Key != "ZEDX")] } };
        var withZedX = fa with { Activation = new() { Mode = SchemeRules.Levels, Levels = ["Bronze", "Silver", "Gold", "ZEDX"] } };
        Assert.Contains("ZED-X", SchemeRules.Problem(withZedX, Levels));
        Assert.Null(SchemeRules.Problem(withZedX with { Grading = withZedX.Grading with { Rows = [.. withZedX.Grading.Rows, new("All", 50, 10000)] } }, Levels));

        var tu = SchemeTemplates.TechnologyUpgradation();
        Assert.Contains("Medium", SchemeRules.Problem(tu with { Grading = tu.Grading with { Rows = [new("Micro", 80, 300000), new("Small", 60, 300000)] } }, Levels));
        var registration = fa with { Activation = new() { Mode = SchemeRules.Registration } };
        Assert.Contains("Registration", SchemeRules.Problem(registration, Levels));
        Assert.Null(SchemeRules.Problem(registration with { Grading = new() { Mode = SchemeRules.ByLevel, Rows = [new("Registration", 50, 1000)] } }, Levels));

        // The Financial Assistance card's levels: a level without a row gets a copy of the first row.
        var (grading, added) = SchemeTemplates.GradingFor(fa.Grading, ["Bronze", "ZEDX"]);
        Assert.Equal(["ZEDX"], added);
        Assert.Equal(new SchemeGrade("ZEDX", 75, 50000), grading.Rows[^1]);
    }

    [Fact]
    public void A_unique_field_is_a_text_number_amount_or_date_and_its_values_cannot_repeat()
    {
        var fa = SchemeTemplates.FinancialAssistance();
        var s = fa.Form.Sections[1];
        var badUnique = fa with { Form = fa.Form with { Sections = [fa.Form.Sections[0], s with { Fields = s.Fields.Select(f => f.Key == "payment_mode" ? f with { Unique = true } : f).ToList() }] } };
        Assert.Contains("can be unique", SchemeRules.Problem(badUnique, Levels));

        var answers = new FormAnswers { Sections = new() { ["expenditure"] = [new FormItem { Values = new() { ["invoice_no"] = " INV-7 " } }] } };
        // The Admin's own tick (no second field): the value alone.
        fa = fa with { Form = fa.Form with { Sections = [fa.Form.Sections[0], s with { Fields = s.Fields.Select(f => f with { UniqueWith = null }).ToList() }] } };
        var mine = Zed.Portal.Features.Incentives.Applicant.ApplicantForm.UniqueValues(fa.Form, answers).ToList();
        Assert.Equal("INV-7", Assert.Single(mine).Value);
        var problem = Zed.Portal.Features.Incentives.Applicant.ApplicantForm.UniqueProblem(mine,
            [new("invoice_no", "inv-7", "your application no. 12")]);
        Assert.Contains("application no. 12", problem);
        Assert.Null(Zed.Portal.Features.Incentives.Applicant.ApplicantForm.UniqueProblem(mine, [new("certificate_no", "INV-7", "x")]));
    }

    // ----- 2026-12-29 (old-versus-new rule 12): refused only when the certificate number and the bill number are both the same -----

    private static FormAnswers Claim(string[][] certificates, params string?[][] bills) => new()
    {
        Sections = new()
        {
            ["certificate"] = certificates.Select(c => new FormItem { Saved = true, Values = new() { ["certificate_name"] = c[0], ["certificate_no"] = c[1] } }).ToList(),
            ["expenditure"] = bills.Select(b => new FormItem { Saved = true, Values = new() { ["certificate_name_copy"] = b[0], ["invoice_no"] = b[1] } }).ToList(),
        },
    };

    private static SchemeForm SeveralCertificates()
    {
        var form = SchemeTemplates.FinancialAssistance().Form;
        return form with { Sections = form.Sections.Select(s => s with { Repeating = true, MinItems = 1, MaxItems = 5 }).ToList() };
    }

    [Fact]
    public void A_bill_is_refused_only_with_the_certificate_number_it_was_claimed_for()
    {
        var form = SchemeTemplates.FinancialAssistance().Form;
        string? Problem(string cert, string bill, params TakenValue[] taken) =>
            ApplicantForm.UniqueProblem(ApplicantForm.UniqueValues(form, Claim([["ISO", cert]], ["ISO", bill])), taken);
        TakenValue used = new("invoice_no", "INV-7", "your application no. 12", "QMS-1");

        // Any case, outer spaces ignored; the message names both numbers and the application.
        Assert.Equal("\"Certificate Number\" qms-1 and \"Invoice/Bill No.\" inv-7 were already used together in your application no. 12. The same two cannot be claimed twice.",
            Problem(" qms-1 ", " inv-7", used));
        Assert.Null(Problem("QMS-2", "INV-7", used));   // the same bill for another certificate
        Assert.Null(Problem("QMS-1", "INV-8", used));   // another bill for the same certificate
        Assert.Null(Problem("QMS-1", "INV-7", used with { WithValue = null }));   // an earlier claim without a certificate number

        // A form that no longer has the certificate number: the bill alone, as the plain tick.
        var without = form with { Sections = [form.Sections[0] with { Fields = form.Sections[0].Fields.Where(f => f.Key != "certificate_no").ToList() }, form.Sections[1]] };
        Assert.Contains("already used in your application no. 12",
            ApplicantForm.UniqueProblem(ApplicantForm.UniqueValues(without, Claim([["ISO", "QMS-9"]], ["ISO", "INV-7"])), [used]));
    }

    [Fact]
    public void In_one_claim_each_bill_is_compared_with_the_certificate_it_was_entered_for()
    {
        var form = SeveralCertificates();
        string[][] two = [["ISO 9001", "QMS-1"], ["ISO 14001", "EMS-1"]];
        Assert.Equal([("INV-1", "QMS-1"), ("INV-1", "EMS-1")],
            ApplicantForm.UniqueValues(form, Claim(two, ["ISO 9001", "INV-1"], ["ISO 14001", "INV-1"])).Select(u => (u.Value, u.WithValue!)));

        // One bill for two certificates, and several bills for one certificate.
        Assert.Null(ApplicantForm.RepeatedPair(form, Claim(two, ["ISO 9001", "INV-1"], ["ISO 14001", "INV-1"], ["ISO 9001", "INV-2"])));
        Assert.Contains("are given twice in this application", ApplicantForm.RepeatedPair(form, Claim(two, ["ISO 9001", "INV-1"], ["ISO 9001", " inv-1 "])));
        // The certificate entered twice with the same number.
        Assert.Contains("QMS-1", ApplicantForm.RepeatedPair(form, Claim([["ISO 9001", "QMS-1"], ["ISO", "qms-1"]], ["ISO 9001", "INV-1"], ["ISO", "INV-1"])));
        // Two certificates of the same name: the bill does not tell which one it is for, so one bill for each is accepted, a third is not.
        string[][] namesakes = [["ISO 9001", "QMS-1"], ["ISO 9001", "QMS-2"]];
        Assert.Null(ApplicantForm.RepeatedPair(form, Claim(namesakes, ["ISO 9001", "INV-1"], ["ISO 9001", "INV-1"])));
        Assert.NotNull(ApplicantForm.RepeatedPair(form, Claim(namesakes, ["ISO 9001", "INV-1"], ["ISO 9001", "INV-1"], ["ISO 9001", "INV-1"])));
    }

    [Fact]
    public void Version_4_brings_the_pair_and_keeps_what_the_admin_changed_since()
    {
        var fa = SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode);
        // Stored at version 3: the bill alone; the Admin lowered the files, took the whole-number mark off and emptied the disclaimer.
        var v3 = fa with
        {
            TemplateVersion = 3, Disclaimer = null,
            Form = fa.Form with { Sections = fa.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f with { UniqueWith = null, WholeNumber = false, MaxFiles = f.Type == "document" ? 1 : f.MaxFiles }).ToList() }).ToList() },
        };
        var up = SchemeTemplates.Upgrade(v3);
        var fields = up.Form.Sections.SelectMany(s => s.Fields).ToList();
        Assert.Equal((SchemeTemplates.Version, true, "certificate.certificate_no"), (up.TemplateVersion, fields.Single(f => f.Key == "invoice_no").Unique, fields.Single(f => f.Key == "invoice_no").UniqueWith));
        Assert.All(fields.Where(f => f.Type == "document"), f => Assert.Equal(1, f.MaxFiles));
        Assert.False(fields.Single(f => f.Key == "validity").WholeNumber);
        Assert.Null(up.Disclaimer);
        // A tick the Admin removed stays removed; the stored form keeps the pair through its JSON.
        var off = SchemeTemplates.Upgrade(v3 with { Form = v3.Form with { Sections = v3.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f with { Unique = false }).ToList() }).ToList() } });
        Assert.Empty(ApplicantForm.UniqueValues(off.Form, Claim([["ISO", "QMS-1"]], ["ISO", "INV-7"])));
        Assert.Equal("certificate.certificate_no", SchemeRules.Parse(SchemeRules.Serialize(up))!.Form.Sections[1].Fields.Single(f => f.Key == "invoice_no").UniqueWith);
    }

    [Fact]
    public void Version_6_marks_the_copy_of_the_certificate_and_leaves_the_admins_dates()
    {
        // 2026-12-30 (rule 50). Stored at version 5, the Admin took the registration limit off the invoice's date since.
        var fa = SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode);
        var v5 = fa with
        {
            TemplateVersion = 5,
            Form = fa.Form with { Sections = fa.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f.Key == "invoice_date" ? f with { DateMin = null } : f with { IsCertificate = false }).ToList() }).ToList() },
        };
        var up = SchemeTemplates.Upgrade(v5);
        var fields = up.Form.Sections.SelectMany(s => s.Fields).ToList();
        Assert.Equal((SchemeTemplates.Version, "certificate_copy", (string?)null),
            (up.TemplateVersion, Assert.Single(fields, f => f.IsCertificate).Key, fields.Single(f => f.Key == "invoice_date").DateMin));
        Assert.Null(SchemeRules.Problem(up, Levels));
        // The Admin takes the mark off at this version: it stays off. Only a document or photo can have it.
        var off = v5 with { TemplateVersion = SchemeTemplates.Version };
        Assert.Same(off, SchemeTemplates.Upgrade(off));
        var wrong = up with { Form = up.Form with { Sections = up.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f with { IsCertificate = f.Key == "certificate_no" }).ToList() }).ToList() } };
        Assert.Contains("only a document or photo can be the certificate", SchemeRules.Problem(wrong, Levels));
    }

    [Fact]
    public void Version_5_dates_the_certificate_and_the_invoice_from_the_registration()
    {
        // 2026-12-29 (old-versus-new rule 19). Stored at version 4: both dates from 1990 and the earlier disclaimer sentence.
        var fa = SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode);
        string? Min(SchemeDefinition d, string key) => d.Form.Sections.SelectMany(s => s.Fields).Single(f => f.Key == key).DateMin;
        SchemeDefinition V4(string certificate, string invoice) => fa with
        {
            TemplateVersion = 4,
            Form = fa.Form with { Sections = fa.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f.Key == "issued_on" ? f with { DateMin = certificate } : f.Key == "invoice_date" ? f with { DateMin = invoice } : f).ToList() }).ToList() },
        };
        var up = SchemeTemplates.Upgrade(V4("date:1990-01-01", "date:1990-01-01"));
        Assert.Equal((SchemeTemplates.Version, SchemeRules.FromRegistration, SchemeRules.FromRegistration), (up.TemplateVersion, Min(up, "issued_on"), Min(up, "invoice_date")));
        Assert.True(SchemeRules.HasRegistrationDate(up.Form));
        Assert.Null(SchemeRules.Problem(up, Levels));
        Assert.Contains("must be on or after the date of the unit's registration in ZED", up.Disclaimer);
        // The Admin's own stricter limit stays; Technology Upgradation keeps the certification date.
        var own = SchemeTemplates.Upgrade(V4("certified", "date:1990-01-01"));
        Assert.Equal(("certified", SchemeRules.FromRegistration), (Min(own, "issued_on"), Min(own, "invoice_date")));
        Assert.False(SchemeRules.HasRegistrationDate(SchemeTemplates.TechnologyUpgradation().Form));
        // Only the earliest date can be the registration.
        Assert.NotNull(SchemeRules.Problem(fa with { Form = fa.Form with { Sections = [fa.Form.Sections[0] with { Fields = fa.Form.Sections[0].Fields.Select(f => f.Key == "issued_on" ? f with { DateMax = SchemeRules.FromRegistration } : f).ToList() }, .. fa.Form.Sections.Skip(1)] } }, Levels));
    }

    [Fact]
    public void Version_6_checks_a_technology_at_both_and_the_earlier_applications_as_before()
    {
        // 2026-12-30 (old-versus-new rule 64). Stored at version 5: checked at the desktop, one field set to Onsite by the Admin.
        var tu = SchemeTemplates.TechnologyUpgradation();
        Assert.True(tu.Form.Blocks.BankAtVisit);
        Assert.All(tu.Form.Sections.SelectMany(s => s.Fields).Where(f => f.AssessorChecks), f => Assert.Equal(SchemeRules.StageBoth, SchemeRules.StageOf(f)));
        var v5 = tu with
        {
            TemplateVersion = 5, Verification = tu.Verification with { Flow = SchemeRules.DesktopOnsite },
            Form = tu.Form with
            {
                Blocks = tu.Form.Blocks with { BankAtVisit = false },
                Sections = tu.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f with { CheckStage = f.Key == "model" ? SchemeRules.StageOnsite : null }).ToList() }).ToList(),
            },
        };
        var up = SchemeRules.Parse(SchemeRules.Serialize(SchemeTemplates.Upgrade(v5)))!;
        Assert.Null(SchemeRules.Problem(up, Levels));
        var fields = up.Form.Sections.SelectMany(s => s.Fields).ToDictionary(f => f.Key);
        Assert.Equal((SchemeRules.StageBoth, SchemeRules.StageOnsite, SchemeRules.StageDesktop),
            (SchemeRules.StageOf(fields["manufacturer"]), SchemeRules.StageOf(fields["model"]), SchemeRules.StageOf(fields["supplier"])));
        Assert.Equal(["technologies.model"], up.Verification.OnsiteFieldsBefore!);

        var answers = new FormAnswers
        {
            Sections = new()
            {
                ["technologies"] = [new FormItem { Pick = "T1", PickName = "CNC", Saved = true, Values = new() { ["manufacturer"] = "Alpha", ["model"] = "VX", ["amount_paid"] = "1000" } }],
                ["_bank"] = [new FormItem { Values = new() { ["cheque"] = "[\"20261101101010123abcdef03.pdf\"]" } }],
            },
        };
        Assert.Equal(["technologies/0/model"], SchemeApplications.OnsitePlacesOf(up, answers).Select(p => p.Path));
        var now = SchemeApplications.OnsitePlacesOf(up, answers, newVisit: true).Select(p => p.Path).ToList();
        Assert.Contains("technologies/0/manufacturer", now);
        Assert.DoesNotContain("technologies/0/amount_paid", now); // the verifier writes the verified amount instead
        Assert.Equal(["_bank/0/account", "_bank/0/cheque"], now.TakeLast(2));

        // What the Admin sets after the upgrade stays; Financial Assistance is not changed.
        var own = up with { Form = up.Form with { Blocks = up.Form.Blocks with { BankAtVisit = false } } };
        Assert.DoesNotContain("_bank/0/account", SchemeApplications.OnsitePlacesOf(own, answers, newVisit: true).Select(p => p.Path));
        var fa = SchemeTemplates.Upgrade(SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode) with { TemplateVersion = 5 });
        Assert.Equal((false, null), (fa.Form.Blocks.BankAtVisit, fa.Verification.OnsiteFieldsBefore));
    }

    [Fact]
    public void An_application_submitted_from_now_on_has_the_new_visit()
    {
        Assert.Contains($"VisitVersion = {SchemeVisit.Version} ", SchemeApplicantService.SubmitSql);
        Assert.DoesNotContain("VisitVersion", SchemeApplicantService.CorrectionSql);
    }

    [Fact]
    public void The_scheme_texts_are_limited_and_stored()
    {
        var tu = SchemeTemplates.TechnologyUpgradation();
        Assert.Contains("disclaimer", SchemeRules.Problem(tu with { Disclaimer = new string('x', SchemeRules.MaxSchemeTextLength + 1) }, Levels));
        var back = SchemeRules.Parse(SchemeRules.Serialize(tu with { Instructions = "Line 1\nLine 2" }))!;
        Assert.Equal("Line 1\nLine 2", back.Instructions);
    }

    [Fact]
    public void A_unit_blocked_for_financial_assistance_has_no_window()
    {
        var activation = new SchemeActivation { Mode = SchemeRules.Levels, Levels = ["Bronze"] };
        Assert.Null(Window(activation, null, Unit(Cert("Bronze", "B-1", 1)) with { Financial = false }, out var locked));
        Assert.Equal("financialBlocked", locked);
        Assert.Null(Window(new SchemeActivation { Mode = SchemeRules.Registration }, null, Unit() with { Financial = false }, out locked));
        Assert.Equal("financialBlocked", locked);
    }

    [Fact]
    public void A_suspended_highest_certificate_closes_the_window_even_with_a_lower_one_active()
    {
        var activation = new SchemeActivation { Mode = SchemeRules.Levels, Levels = ["Bronze", "Silver"] };
        var unit = Unit(Cert("Bronze", "B-1", 1)) with
        {
            AllCertified = [new("Bronze", "B-1", new DateTime(2026, 1, 1), "ACTIVE"), new("Silver", "S-1", new DateTime(2026, 6, 1), "SUSPENDED")],
        };
        Assert.Null(Window(activation, null, unit, out var locked));
        Assert.Equal("certificateSuspended", locked);
        // Withdrawn and expired alike; a suspended lower certificate does not close the higher one's window.
        Assert.Null(Window(activation, null, unit with { AllCertified = [unit.AllCertified[0], unit.AllCertified[1] with { Phase = "WITHDRAWN" }] }, out locked));
        Assert.Equal("certificateWithdrawn", locked);
        Assert.Null(Window(activation, null, unit with { AllCertified = [unit.AllCertified[0], unit.AllCertified[1] with { Phase = "EXPIRED" }] }, out locked));
        Assert.Equal("certificateExpired", locked);
        var silver = Unit(Cert("Silver", "S-1", 2)) with { AllCertified = [new("Bronze", "B-1", null, "SUSPENDED"), new("Silver", "S-1", null, "ACTIVE")] };
        Assert.Equal("Silver", Window(activation, null, silver, out _)!.Level);
    }

    /// <summary>
    /// 2026-12-29 (the user: "If it is suspended or withdrawn, he cannot take any benefits of the scheme ... whatever benefit in the
    /// system"; row 6: expired alike): every activation, also while the jobs have cleared the two flags.
    /// </summary>
    [Theory]
    [InlineData("SUSPENDED", "certificateSuspended")]
    [InlineData("WITHDRAWN", "certificateWithdrawn")]
    [InlineData("EXPIRED", "certificateExpired")]
    public void An_inactive_current_certificate_closes_every_kind_of_scheme(string status, string note)
    {
        // A lower certificate, UPGRADED by the higher one, does not help.
        var unit = Unit() with
        {
            AllCertified = [new("Bronze", "B-1", new DateTime(2026, 1, 1), "UPGRADED"), new("Silver", "S-1", new DateTime(2026, 6, 1), status)],
            Handholding = new HandholdingRow("77", new DateTime(2026, 5, 1)),
        };
        foreach (var facts in new[] { unit, unit with { Benefits = false, Financial = false } })
            foreach (var activation in new SchemeActivation[] { new() { Mode = SchemeRules.Levels, Levels = ["Bronze", "Silver"] }, new() { Mode = SchemeRules.Registration }, new() { Mode = SchemeRules.Handholding } })
            {
                Assert.Null(Window(activation, null, facts, out var locked));
                Assert.Equal(note, locked);
            }
        // Never certified: a registration scheme stays open.
        Assert.NotNull(Window(new SchemeActivation { Mode = SchemeRules.Registration }, null, Unit(), out _));
        // With an active certificate a cleared flag is the ZED team's own block.
        Assert.Null(Window(new SchemeActivation { Mode = SchemeRules.Registration }, null,
            Unit(Cert("Silver", "S-1", 2)) with { AllCertified = [new("Silver", "S-1", null, "ACTIVE")], Benefits = false }, out var blocked));
        Assert.Equal("notEligible", blocked);
    }

    /// <summary>2026-12-29 (row 6: "in case of renewal, all the benefits will also be applicable after getting the certificate renewed").</summary>
    [Fact]
    public void A_renewed_certificate_opens_every_scheme_again()
    {
        var levels = new SchemeActivation { Mode = SchemeRules.Levels, Levels = ["Silver"] };
        // Certified again: the unit's record is the renewed certificate, the old one is kept aside (Archived).
        var renewed = Unit(Cert("Silver", "S-2", 2, new DateTime(2026, 12, 1))) with
        {
            AllCertified = [new("Bronze", "B-1", new DateTime(2023, 1, 1), "UPGRADED"), new("Silver", "S-2", new DateTime(2026, 12, 1), "ACTIVE")],
            Archived = [new("Silver", "S-1", new DateTime(2023, 6, 1), "EXPIRED")],
            Handholding = new HandholdingRow("77", new DateTime(2024, 5, 1)),
        };
        var window = Window(levels, null, renewed, out var locked);
        Assert.Equal(("Silver", "S-2", null), (window!.Level, window.CertRef, locked));
        Assert.NotNull(Window(new SchemeActivation { Mode = SchemeRules.Registration }, null, renewed, out _));
        Assert.NotNull(Window(new SchemeActivation { Mode = SchemeRules.Handholding }, null, renewed, out _));
        // A claim made on the earlier certificate does not count for the renewed one.
        Assert.False(LegacyCounts(new LegacyClaim(1, "Silver", new DateTime(2024, 1, 1), Paid: true), window, renewed));
    }

    [Fact]
    public void A_legacy_claim_counts_for_the_certificate_it_was_made_for()
    {
        var window = new ClaimWindow("Bronze", "B-2", new DateTime(2026, 6, 1), null);
        var unit = Unit(Cert("Bronze", "B-2", 1, new DateTime(2026, 6, 1)));
        // Made after the certificate: its claim. Another level: not.
        Assert.True(LegacyCounts(new LegacyClaim(1, "Bronze", new DateTime(2026, 7, 1), Paid: true), window, unit));
        Assert.False(LegacyCounts(new LegacyClaim(1, "Silver", new DateTime(2026, 7, 1), Paid: true), window, unit));
        // Made before it: the claim of the first certificate (e.g. TU after the handholding) ...
        var before = new LegacyClaim(1, "Bronze", new DateTime(2026, 3, 1), Paid: true);
        Assert.True(LegacyCounts(before, window, unit));
        // ... but after a re-certification it belonged to the earlier certificate: the new one opens a new claim.
        var recertified = unit with { Archived = [new("Bronze", "B-1", new DateTime(2023, 1, 1), "EXPIRED")] };
        Assert.False(LegacyCounts(before, window, recertified));
        Assert.True(LegacyCounts(new LegacyClaim(1, "Bronze", new DateTime(2026, 7, 1), Paid: true), window, recertified));
        Assert.False(LegacyCounts(before, new ClaimWindow(SchemeRules.Registration, "Z", null, null), unit));
        Assert.Equal("ZEDMSME000001[_]R[_]%", ArchivedPattern("ZEDMSME000001"));
    }

    [Fact]
    public void A_stored_built_in_scheme_is_upgraded_keeping_the_admins_changes()
    {
        // Version 1 as stored before: System/Quality, one file per document, no unique mark, amounts from 1, no texts.
        var v2 = SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode);
        FormField V1(FormField f) => f with
        {
            Options = f.Key == "category" ? ["System/Quality", "Product", "Testing", "Calibration"] : f.Options,
            MaxFiles = f.Type == "document" ? 1 : f.MaxFiles, Unique = false, Min = f.Type == "amount" ? 1 : f.Min,
            Label = f.Key == "agency" ? "Certifying body" : f.Label,
        };
        var v1 = v2 with
        {
            TemplateVersion = 0, Name = "FA (Admin)", Disclaimer = null, Instructions = "Our own instructions", Declaration = null,
            Grading = new() { Mode = SchemeRules.ByLevel, Rows = [new("All", 60, 40000)] },
            Form = v2.Form with
            {
                Sections = v2.Form.Sections.Select(s => s with { Fields = s.Fields.Select(V1).ToList() }).ToList(),
                Rules = [new("AtLeast", 2, ["ca_certificate", "invoice_copy"], "Please upload the invoice copy and the CA certificate of expenditure (at least 2 files).")],
            },
        };
        var up = SchemeTemplates.Upgrade(v1);
        Assert.Equal(SchemeTemplates.Version, up.TemplateVersion);
        var fields = up.Form.Sections.SelectMany(s => s.Fields).ToList();
        Assert.Equal(["Quality", "Product", "Testing", "Calibration"], fields.Single(f => f.Key == "category").Options);
        Assert.All(fields.Where(f => f.Type == "document"), f => Assert.Equal(3, f.MaxFiles));
        Assert.True(fields.Single(f => f.Key == "invoice_no").Unique);
        Assert.Equal("certificate.certificate_no", fields.Single(f => f.Key == "invoice_no").UniqueWith);
        Assert.Equal(0.01m, fields.Single(f => f.Key == "amount_paid").Min);
        Assert.DoesNotContain("(at least 2 files).", up.Form.Rules[0].Message);
        // Kept: the Admin's name, label, grading and instructions; filled: the missing texts.
        Assert.Equal(("FA (Admin)", "Certifying body", 60m, "Our own instructions"),
            (up.Name, fields.Single(f => f.Key == "agency").Label, up.Grading.Rows[0].SharePercent, up.Instructions));
        Assert.Equal(SchemeTemplates.FaDisclaimer, up.Disclaimer);
        // Already up to date, or not a built-in scheme: unchanged.
        Assert.Same(up, SchemeTemplates.Upgrade(up));
        var other = v1 with { Code = "STATE_FA" };
        Assert.Same(other, SchemeTemplates.Upgrade(other));
    }

    [Fact]
    public void Onsite_settings_are_validated()
    {
        var tu = SchemeTemplates.TechnologyUpgradation();
        Assert.Contains("Onsite photos", SchemeRules.Problem(tu with { Verification = tu.Verification with { OnsitePhotosMin = 4, OnsitePhotosMax = 2 } }, Levels));
        Assert.Contains("Onsite photos", SchemeRules.Problem(tu with { Verification = tu.Verification with { OnsitePhotosMax = 9 } }, Levels));
        var s = tu.Form.Sections[0];
        var bad = tu with { Form = tu.Form with { Sections = [s with { Fields = [.. s.Fields, new FormField { Key = "z", Label = "Z", Type = "text", CheckStage = "site" }] }] } };
        Assert.Contains("desktop, onsite or both", SchemeRules.Problem(bad, Levels));
    }

    [Fact]
    public void A_correction_does_not_ask_for_fields_the_admin_added_after_the_submission()
    {
        // Admin review (2026-12-18): a required field added later blocked the correction, and the sweep then rejected the case.
        var form = new SchemeForm
        {
            Sections =
            [
                new() { Key = "a", Title = "A", Fields = [new FormField { Key = "name", Label = "Name", Type = "text", MaxLength = 50 },
                    new FormField { Key = "added", Label = "Added later", Type = "text", MaxLength = 50 }] },
                new() { Key = "b", Title = "B", Fields = [new FormField { Key = "x", Label = "X", Type = "text", MaxLength = 50 }] },
            ],
        };
        var stored = new FormAnswers { Sections = new() { ["a"] = [new FormItem { Saved = true, Values = new() { ["name"] = "Acme" } }] } };
        var ctx = new Zed.Portal.Features.Incentives.Applicant.ApplicantForm.Context(DateOnly.FromDateTime(DateTime.Today), null, _ => true);
        var check = Zed.Portal.Features.Incentives.Applicant.ApplicantForm.Check;
        Assert.NotNull(check(form, stored, ctx, false).Problem);
        var (answers, problem) = check(form, stored, ctx, true);
        Assert.Null(problem);
        Assert.Equal("Acme", answers!.Sections["a"][0].Values["name"]);
        // An answer the unit gave is still checked.
        stored.Sections["a"][0].Values["added"] = "";
        Assert.NotNull(check(form, stored, ctx, true).Problem);
    }

    [Fact]
    public void Whole_number_fields_take_whole_numbers_only()
    {
        // 2026-11-20 (as the legacy FA form): "Validity (years)" takes whole numbers 1–100.
        var fa = SchemeTemplates.FinancialAssistance();
        var validity = fa.Form.Sections.SelectMany(s => s.Fields).Single(f => f.Key == "validity");
        Assert.True(validity.WholeNumber);
        var ctx = new Zed.Portal.Features.Incentives.Applicant.ApplicantForm.Context(DateOnly.FromDateTime(DateTime.Today), null, _ => true);
        Assert.Equal(("3", (string?)null), Zed.Portal.Features.Incentives.Applicant.ApplicantForm.Field(validity, "3", ctx));
        Assert.Contains("whole number", Zed.Portal.Features.Incentives.Applicant.ApplicantForm.Field(validity, "2.5", ctx).Problem);
        Assert.Contains("between 1 and 100", Zed.Portal.Features.Incentives.Applicant.ApplicantForm.Field(validity, "101", ctx).Problem);
        // Only a number field can be whole-number, with whole bounds.
        var s0 = fa.Form.Sections[0];
        Assert.Contains("only a number field", SchemeRules.Problem(fa with { Form = fa.Form with { Sections = [s0 with { Fields = [.. s0.Fields, new FormField { Key = "w", Label = "W", Type = "amount", WholeNumber = true }] }, .. fa.Form.Sections.Skip(1)] } }, Levels));
        // A stored FA scheme of an older template version gets the mark.
        var old = fa with { Code = SchemeTemplates.FaCode, TemplateVersion = 2, Form = fa.Form with { Sections = fa.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f with { WholeNumber = false }).ToList() }).ToList() } };
        Assert.True(SchemeTemplates.Upgrade(old).Form.Sections.SelectMany(s => s.Fields).Single(f => f.Key == "validity").WholeNumber);
    }

    [Fact]
    public void An_expenditure_copies_the_certificate_it_chose_and_follows_its_rename()
    {
        // 2026-12-16 (FA flow review, up to 5 certificates): the expenditure picks its certificate; the app (no choice) keeps the first.
        var fa = SchemeTemplates.FinancialAssistance();
        var exp = fa.Form.Sections.Single(s => s.Key == "expenditure");
        FormItem Cert(string name, string agency) => new() { Saved = true, Values = new() { ["certificate_name"] = name, ["agency"] = agency } };
        var answers = new FormAnswers { Sections = new() { ["certificate"] = [Cert("ISO 9001", "BV"), Cert("BIS", "BIS India")] } };
        FormItem Exp(string? link) => new() { Values = new() { ["certificate_name_copy"] = link } };
        var A = Zed.Portal.Features.Incentives.Applicant.ApplicantForm.SourceItem;
        Assert.Equal("BIS India", A(fa.Form, exp, "certificate", Exp("bis"), answers)!.Values["agency"]);
        Assert.Equal("BV", A(fa.Form, exp, "certificate", Exp(null), answers)!.Values["agency"]);
        Assert.Null(A(fa.Form, exp, "certificate", Exp("Removed one"), answers));

        // Renaming the chosen certificate carries the new name and agency to its expenditures, not to the others.
        answers.Sections["expenditure"] = [
            new() { Saved = true, Values = new() { ["certificate_name_copy"] = "BIS", ["supplier_copy"] = "BIS India" } },
            new() { Saved = true, Values = new() { ["certificate_name_copy"] = "ISO 9001", ["supplier_copy"] = "BV" } }];
        var renamed = Cert("BIS IS 2062", "Bureau of Indian Standards");
        Zed.Portal.Features.Incentives.Applicant.ApplicantForm.Relink(fa.Form, answers, "certificate", answers.Sections["certificate"][1], renamed);
        Assert.Equal(["BIS IS 2062", "ISO 9001"], answers.Sections["expenditure"].Select(i => i.Values["certificate_name_copy"]));
        Assert.Equal("Bureau of Indian Standards", answers.Sections["expenditure"][0].Values["supplier_copy"]);
    }

    [Fact]
    public void Scheme_rows_respect_the_incentives_table_rules()
    {
        // 2026-11-21 (production: no scheme could be added): migration 0026's CK_Incentives_DisplayOn allows only NULL, 'Dashboard'
        // or 'Card'. The insert must leave DisplayOn NULL (a scheme row is known by DashboardCard 'SCHEME' and its SchemeCode).
        var migration = File.ReadAllText(Path.Combine(RepoRoot(), "database", "migrations", "0026_incentive_dashboard.sql"));
        Assert.Contains("DisplayOn IN ('Dashboard', 'Card')", migration);
        Assert.EndsWith("@Active, @OrderNo, NULL);", SchemeStore.InsertSql);
        Assert.DoesNotContain("'Scheme'", SchemeStore.InsertSql);
        // The MSME dashboard's built-in cards leave the scheme rows out.
        Assert.Contains("NOT IN ('KAWACH', 'SCHEME')", Zed.Portal.Features.Msme.MsmeDashboardController.BuiltInCardsSql);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "database", "migrations"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
