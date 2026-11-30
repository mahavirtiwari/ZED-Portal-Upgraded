using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Portal.Features.Remote;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-01: the remote page's Basic Info rows follow Admin → App Forms (the unit's Basic Information form).</summary>
public sealed class RemoteBasicFieldsTests
{
    private const string Basic = AppFormCatalogue.MsmeBasicInfo;
    private static readonly AppFormUnit Bronze = new("Bronze", "25");

    private static EffectiveAppForm Form(string key, PortalSystem system, AppFormUnit? unit, params AppFormFieldRow[] rows) =>
        EffectiveAppForm.Build(AppFormCatalogue.Find(system, key)!, system, rows, unit);

    private static AppFormFieldRow Row(string field, string? label = null, bool enabled = true, int? order = null, string? levels = null) =>
        new(Basic, field, false, label, null, null, null, enabled, order, null, null, "ADMIN1", null, levels);

    [Fact]
    public void Standard_form_lists_selfie_then_the_questions_in_the_catalogue_order_with_their_columns()
    {
        var fields = RemoteAssessmentController.BasicFieldsOf(Form(Basic, PortalSystem.Main, Bronze),
            Form(AppFormCatalogue.MsmeRemoteAssessment, PortalSystem.Main, Bronze), false, false, false);

        Assert.Equal(
            ["representativeSelfie", "siteExteriorPhotos", "auditsConducted", "productDetailsList", "domesticCustomers", "internationalCustomers",
             "rawMaterialImported", "rawMaterialsList", "monthlyManufacturingCapacityUnits", "monthlyManufacturingCapacityValue",
             "monthlyUtilizationUnits", "monthlyUtilizationValue", "outsourcedProcesses", "energySources"],
            fields.Select(f => f.Key));
        Assert.Equal("Representative Selfie", fields[0].Label);

        var units = fields.Single(f => f.Key == "monthlyManufacturingCapacityUnits");
        Assert.Equal(("ManufacturingCapacityUnits", "SaManufacturingCapacityUnits", true), (units.Da, units.Sa, units.Editable));
        Assert.Equal(["Metric Ton", "Litre", "Meter", "Number"], units.Options!);
        Assert.Equal(AppFieldTypes.Dropdown, units.Type);

        // The remote page cannot save SaRawMaterialImported (SP_ASSESSMENT_RA_UPDATE_BASIC_INFO has no branch for it).
        var imported = fields.Single(f => f.Key == "rawMaterialImported");
        Assert.Equal(("RawMaterialImported", "SaRawMaterialImported", false), (imported.Da, imported.Sa, imported.Editable));

        var international = fields.Single(f => f.Key == "internationalCustomers");
        Assert.Equal(("productDetailsList/exported", "Yes"), (international.WhenField, international.WhenEquals));
        Assert.Equal(["Name of Raw Material", "% of raw material imported", "Name of Country"],
            fields.Single(f => f.Key == "rawMaterialsList").Columns!.Select(c => c.Label));
        Assert.All(fields.Where(f => f.Editable), f => Assert.True(RemoteAssessmentController.BasicInfoColumns.ContainsKey(f.Sa!)));
        Assert.Equal(RemoteAssessmentController.BasicInfoColumns.Count, fields.Count(f => f.Editable));
    }

    [Fact]
    public void Admin_wording_order_switches_and_levels_are_followed()
    {
        var form = Form(Basic, PortalSystem.Main, Bronze,
            Row("outsourcedProcesses", label: "Processes outsourced", order: 15),
            Row("domesticCustomers", enabled: false),
            Row("energySources", levels: "Silver,Gold"),
            Row("siteExteriorPhotos", enabled: false),
            Row("productDetailsList", enabled: false));
        var remote = Form(AppFormCatalogue.MsmeRemoteAssessment, PortalSystem.Main, Bronze,
            new AppFormFieldRow(AppFormCatalogue.MsmeRemoteAssessment, "representativeSelfie", false, "Selfie with the owner", null, null, null, true, null, null, null, "ADMIN1", null));

        var fields = RemoteAssessmentController.BasicFieldsOf(form, remote, false, false, false);
        var keys = fields.Select(f => f.Key).ToList();
        Assert.Equal("Selfie with the owner", fields[0].Label);
        Assert.DoesNotContain("domesticCustomers", keys);     // turned off
        Assert.DoesNotContain("energySources", keys);         // Silver and Gold only
        Assert.DoesNotContain("siteExteriorPhotos", keys);    // off, and no photos
        Assert.DoesNotContain("productDetailsList", keys);    // off, and no products
        Assert.Equal("Processes outsourced", fields[1].Label); // moved first (order 15, before the audits at 30)

        // Photos and products stay while they have photos or products: the assessor's Valid / Not valid raises NCs on them.
        var withData = RemoteAssessmentController.BasicFieldsOf(form, remote, false, true, true).Select(f => f.Key).ToList();
        Assert.Contains("siteExteriorPhotos", withData);
        Assert.Contains("productDetailsList", withData);
    }

    [Fact]
    public void Selfie_row_follows_the_remote_form_and_surveillance_uses_the_assessor_selfie()
    {
        var off = Form(AppFormCatalogue.MsmeRemoteAssessment, PortalSystem.Main, Bronze,
            new AppFormFieldRow(AppFormCatalogue.MsmeRemoteAssessment, "representativeSelfie", false, null, null, null, null, false, null, null, null, "ADMIN1", null));
        Assert.NotEqual("representativeSelfie", RemoteAssessmentController.BasicFieldsOf(Form(Basic, PortalSystem.Main, Bronze), off, false, false, false)[0].Key);
        Assert.Equal("representativeSelfie", RemoteAssessmentController.BasicFieldsOf(Form(Basic, PortalSystem.Main, Bronze), off, true, false, false)[0].Key);

        var surveillance = RemoteAssessmentController.BasicFieldsOf(Form(Basic, PortalSystem.Surveillance, Bronze), null, false, false, false);
        Assert.Equal(("representativeSelfie", "Assessor Selfie"), (surveillance[0].Key, surveillance[0].Label));
        Assert.Single(surveillance, f => f.Type == AppFieldTypes.Photo && f.Key.Contains("Selfie", StringComparison.OrdinalIgnoreCase));
    }
}
