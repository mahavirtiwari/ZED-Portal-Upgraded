using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Core.Forms;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-30 (rule 47): the Admin's ESG checklist from the save to the stored answers, through the app's own calls on a real database.
/// ZED_TEST_SQL = a migrated ZEDCS database (e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE); skipped without it. Everything is in one
/// transaction, rolled back at the end.
/// </summary>
public sealed class EsgChecklistDbTests
{
    // The sectors as registration stores them: with and without spaces round the dash.
    private const string Metals = "ZEDMSME994701", Fabricated = "ZEDMSME994702", Audit = "ZEDMSME994703";

    private sealed class UndoException : Exception;

    [Fact]
    public async Task The_admins_changes_reach_the_units_they_are_for_and_the_answers_keep_the_question_asked()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await Assert.ThrowsAsync<UndoException>(() => new SqlExecutor(cs).InTransactionAsync<int>(async db =>
        {
            await RunAsync(db);
            throw new UndoException();
        }));
        Assert.Equal(0, (await new SqlExecutor(cs).QuerySqlAsync<int>("SELECT COUNT(*) FROM dbo.Msme WHERE ZedId LIKE 'ZEDMSME99470[1-3]';")).Single());
    }

    private static async Task RunAsync(ISqlExecutor db)
    {
        await db.ExecuteSqlAsync(
            "DELETE FROM dbo.V4EsgChecklist; " +
            "INSERT dbo.Msme (ZedId, Activity, TwoDigitActivity, IsSilverPaymentDone, IsGoldPaymentDone) VALUES " +
            "(@Metals, 'Manufacturing', '24 - Manufacture of basic metals', 1, 1), (@Fabricated, 'Manufacturing', '25-Manufacture of fabricated metal products', 1, 1), " +
            "(@Audit, NULL, '99 - Audit services', 1, 1); " +
            "INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount) SELECT z, c, 1, 0 FROM (VALUES (@Metals), (@Fabricated), (@Audit)) u (z) " +
            "CROSS JOIN (VALUES ('Silver'), ('Gold')) l (c);", new { Metals, Fabricated, Audit });

        using var host = new MobileTestHost();
        await using var real = host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ISqlExecutor>();
            s.AddSingleton(db);
            s.RemoveAll<IEsgChecklistStore>();
            s.AddSingleton<IEsgChecklistStore, SqlEsgChecklistStore>();
        }));
        var client = real.CreateClient();
        var store = real.Services.GetRequiredService<IEsgChecklistStore>();

        async Task AdminSavesAsync(Func<EsgQuestion, EsgQuestion> change)
        {
            var std = EsgChecklistFormat.Standard;
            var (d, error) = EsgChecklistRules.Check(new EsgChecklistDefinition([.. std.Sections.Select(s => s with { Questions = [.. s.Questions.Select(change)] })]), std);
            Assert.Null(error);
            await store.SaveAsync(EsgChecklistFormat.ToStore(d!), "ADMIN1");
        }

        async Task<Dictionary<string, (string Question, int Section)>> AskedAsync(string zedId, string level)
        {
            var e = JsonDocument.Parse(await (await client.GetAsync($"/Msme/GetEsgChecklist?zedId={zedId}&certificationType={level}")).Content.ReadAsStringAsync()).RootElement;
            return e.GetProperty("sections").EnumerateArray().SelectMany((s, i) => s.GetProperty("fields").EnumerateArray().Select(f => (f, i)))
                .ToDictionary(x => x.f.GetProperty("id").GetString()!, x => (x.f.GetProperty("question").GetString()!, x.i));
        }

        async Task<string?> SubmitAsync(string zedId, string level, Dictionary<string, (string Question, int Section)> asked, string? blank = null)
        {
            object[] Items(int section) => [.. asked.Where(a => a.Value.Section == section)
                .Select(a => (object)new { code = a.Key, question = a.Value.Question, answer = a.Key == blank ? "" : "Not Applicable" })];
            var body = JsonSerializer.Serialize(new { userName = zedId, certificationType = level, deviceInfo = new { deviceId = "d1" }, esgChecklist = Items(0), socialOhsChecklist = Items(1) });
            var r = await client.PostAsync("/Msme/SubmitEsgChecklist", new StringContent(body, Encoding.UTF8, "application/json"));
            return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("status").GetString();
        }

        Task<IReadOnlyList<string>> StoredAsync(string zedId, string level) => db.QuerySqlAsync<string>(
            "SELECT CONCAT(CheckListType, ' ', Code, ': ', Question) FROM dbo.EsgCheckList WHERE ZedId = @zedId AND Certification = @level ORDER BY Id;", new { zedId, level });

        // 1 edited (as long as the Admin page allows), 2 off, 4 Services only, 6 Gold only, 8 NIC 24 only, 10 Manufacturing only.
        var wording = "Edited: " + new string('q', EsgChecklistRules.MaxQuestionLength - 8);
        await AdminSavesAsync(q => q.Id switch
        {
            1 => q with { Question = wording },
            2 => q with { Disabled = true },
            4 => q with { Sectors = ["Services"] },
            6 => q with { Levels = ["Gold"] },
            8 => q with { NicSectors = ["24"] },
            10 => q with { Sectors = ["Manufacturing"] },
            _ => q,
        });
        static string Limited(IEnumerable<string> ids) => string.Join(",", ids.Where(i => i is "1" or "2" or "4" or "6" or "8" or "10"));
        var metals = await AskedAsync(Metals, "Silver");
        Assert.Equal("1,8,10", Limited(metals.Keys));
        Assert.Equal("1,6,8,10", Limited((await AskedAsync(Metals, "Gold")).Keys));
        Assert.Equal("1,10", Limited((await AskedAsync(Fabricated, "Silver")).Keys));
        Assert.Equal("1,4", Limited((await AskedAsync(Audit, "Silver")).Keys));
        Assert.Equal(wording, metals["1"].Question);

        // A question left blank: refused, nothing stored. All answered: stored with the wording asked, without the one switched off.
        Assert.Equal("0", await SubmitAsync(Metals, "Silver", metals, blank: "8"));
        Assert.Empty(await StoredAsync(Metals, "Silver"));
        Assert.Equal("1", await SubmitAsync(Metals, "Silver", metals));
        var stored = await StoredAsync(Metals, "Silver");
        Assert.Equal(metals.Count, stored.Count);
        Assert.Equal("ESG 1: " + wording, stored[0]);

        // The Admin changes it all again: the answers given keep the questions they were given to (the assessor's pages read these rows).
        await AdminSavesAsync(q => q.Id == 1 ? q with { Question = "Another wording" } : q with { Disabled = true });
        Assert.Equal(stored, await StoredAsync(Metals, "Silver"));
        var da = await db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS", new { ZedId = Metals, Certification = "Silver" });
        var shown = Enumerable.Range(0, 40).Select(i => da[i]).First(s => s.Any(r => r.ContainsKey("CheckListType")));
        Assert.Contains(shown, r => (string?)r["Question"] == wording);

        // Every question off: nothing is asked and the unit goes on.
        await AdminSavesAsync(q => q with { Disabled = true });
        var none = await AskedAsync(Audit, "Gold");
        Assert.Empty(none);
        Assert.Equal("1", await SubmitAsync(Audit, "Gold", none));
        Assert.Empty(await StoredAsync(Audit, "Gold"));
    }
}
