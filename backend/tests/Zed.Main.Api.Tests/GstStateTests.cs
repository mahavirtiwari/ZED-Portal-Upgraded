using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Portal.Features.Payments;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-23: a unit's GSTIN starts with the GST code of its state.</summary>
public sealed class GstStateTests
{
    [Theory]
    [InlineData("9", "09")]
    [InlineData("07", "07")]
    [InlineData("27", "27")]
    [InlineData("36", "36")]
    [InlineData("28", "37")] // Andhra Pradesh
    [InlineData("37", "38")] // Ladakh
    [InlineData("38", "26")] // Dadra and Nagar Haveli and Daman and Diu
    [InlineData("0", null)]
    [InlineData("99", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_code_follows_the_state(string? stateId, string? expected) => Assert.Equal(expected, GstState.CodeOf(stateId));

    [Fact]
    public void Every_state_has_a_code_of_its_own_that_a_GSTIN_may_start_with()
    {
        var codes = StateMaster.BuiltIn.Select(s => GstState.CodeOf(s.Code)!).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches(Certifications.Gstin(), c + "ABCDE1234F1Z5"));
    }

    [Theory]
    [InlineData("27ABCDE1234F1Z5", false)]
    [InlineData("09ABCDE1234F1Z5", true)]
    public async Task Protean_is_asked_only_about_a_GSTIN_of_the_units_state(string gstin, bool asked)
    {
        var sql = new FakeSql();
        sql.Queries[GstState.Sql] = _ => [Activator.CreateInstance(typeof(GstState).GetNestedType("Row", System.Reflection.BindingFlags.NonPublic)!, "9", "UTTAR PRADESH")!];
        sql.Procs["SP_MSME_VALIDATE_GSTIN_PROTEAN"] = _ => FakeSql.Sets([new { StatusCode = "1", StatusMessage = "GSTIN verified." }]);
        var protean = new FakeHttp { Respond = _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") } };
        var verifier = new ProteanGstinVerifier(new HttpClient(new FakeHttp.Handler(protean)), sql, new PortalSettings(sql, NullLogger<PortalSettings>.Instance),
            Options.Create(new ProteanGstinOptions { Url = "https://protean.example.test/gstin", UserId = "u", Password = "p" }), NullLogger<ProteanGstinVerifier>.Instance);

        var r = await verifier.VerifyAsync("ZEDM000001", "Silver", gstin, CancellationToken.None);

        Assert.Equal(asked, r.Valid);
        Assert.Equal(asked ? 1 : 0, protean.Requests.Count);
        if (!asked) Assert.Equal("The GSTIN of a unit in Uttar Pradesh starts with 09. Please check the first two digits.", r.Message);
    }
}
