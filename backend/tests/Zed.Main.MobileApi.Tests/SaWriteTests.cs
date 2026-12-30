using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers;

namespace Zed.Main.MobileApi.Tests;

public sealed class SaWriteTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Lead = "ZEDAS0001";
    private const string Co = "ZEDAS0002";
    private const string Other = "ZEDAS0099";
    private readonly AssessorTestHost _t = new();
    private readonly Dictionary<string, object?> _flags = new()
    {
        ["SaStatus"] = 1, ["OpenMeetingSubmitted"] = true, ["AllParametersSyncedByLead"] = true, ["AllParametersSyncedByCo"] = true,
        ["FinalSubmissionDone"] = false, ["ClosingMeetingSubmitted"] = false, ["LeadAssessor"] = true,
    };

    public SaWriteTests()
    {
        _t.Sql.Allot(Zed, "Silver", Lead, Co);
        _t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(_flags)]);
        // The team's site tour: every standard section has its minimum of photos (the closing meeting checks it).
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => _tour;
        // The parameters the tests save as the co-assessor are allotted to the co-assessor (SAController.ParameterOwnerSql).
        _t.Fake.Queries[SAController.ParameterOwnerSql] = _ => [_parameterOwner];
    }

    private string _parameterOwner = Co;

    private IReadOnlyList<object> _tour = FullTour();

    /// <summary>The minimum of photos of each standard section, named as SA/SubmitSiteTour stores them.</summary>
    internal static IReadOnlyList<object> FullTour() => SiteTourSections.Defaults
        .SelectMany((s, i) => Enumerable.Range(1, s.Min).Select(n => (object)new { PhotoId = $"{s.Id}-{n}", Name = $"{i + 1}. {s.Title} - photo {n}" }))
        .ToList();

    public void Dispose() => _t.Dispose();

    private static object Photo(string photoId, string? name = "p", string? data = null, bool isPdf = false) =>
        new
        {
            photoId, name, photo = data ?? (isPdf ? AssessorTestHost.PdfBase64 : AssessorTestHost.JpegBase64), timeStamp = "t", latitude = "1", longitude = "2",
            comment = "c-" + photoId, isPdf,
        };

    private static void AssertFail(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(message, e.GetProperty("errorMessage").GetString());
    }

    private static void AssertOk(JsonElement e) => Assert.Equal("1", e.GetProperty("status").GetString());

    /// <summary>2026-12-13 (code review): a write naming no assessor has no app token to match, so it is refused as a lapsed sign-in.</summary>
    private void AssertNoAssessorRefused(JsonElement e, string proc)
    {
        AssertFail(e, AppTokens.ExpiredMessage);
        Assert.Empty(_t.CallsTo(proc));
        Assert.Empty(_t.AllFiles());
    }

    private void AssertNotAllotted(JsonElement e, string proc)
    {
        AssertFail(e, "Site Assessment data not yet allocated for the ZEDID: " + Zed);
        Assert.Empty(_t.CallsTo(proc));
        Assert.Empty(_t.AllFiles());
    }

    // ---------------------------------------------------------------- 2026-11-16: answers the agency sent back

    [Fact]
    public async Task The_site_assessor_lists_and_corrects_the_answers_the_agency_sent_back()
    {
        const string Form = global::Zed.Core.Forms.AppFormCatalogue.AssessorBasicInfo;
        var status = 15;
        var rows = new List<global::Zed.Core.Forms.AppFormCheckRow>
        {
            new() { FormKey = Form, FieldKey = "cf_machines", Value = "12", ValidStatus = "No", ValidStage = "AG", ValidRound = 0, ValidRemarks = "Count again" },
            new() { FormKey = Form, FieldKey = "cf_shifts", Value = "2", ValidStatus = "Yes", ValidStage = "AG", ValidRound = 0 },
        };
        _t.Fake.Queries[global::Zed.Core.Forms.SqlAppFormStore.FieldsSql] = args => FakeSql.Arg(args, "FormKey") == Form
            ? [new global::Zed.Core.Forms.AppFormFieldRow(Form, "cf_machines", true, "Machines on the floor", null, "number", true, true, 100, "basic", null, "ADMIN1", null, null, null, true)]
            : [];
        _t.Fake.Queries[global::Zed.Core.Forms.AppFormChecks.RowsSql] = _ => rows.ToList();
        _t.Fake.Queries[global::Zed.Main.MobileApi.Controllers.SAController.ReviewStatusSql] = _ => [new { CertificationStatus = (int?)status }];

        var list = await _t.Json("/SA/FormCorrections", new { saId = Lead, zedId = Zed, certificationType = "Silver" });
        AssertOk(list);
        var item = Assert.Single(list.GetProperty("corrections").EnumerateArray());
        Assert.Equal(("cf_machines", "Machines on the floor", "Count again"),
            (item.GetProperty("key").GetString(), item.GetProperty("label").GetString(), item.GetProperty("remarks").GetString()));

        AssertFail(await _t.Json("/SA/SubmitFormCorrection", new { saId = Lead, zedId = Zed, certificationType = "Silver", form = Form, key = "cf_machines", value = "many" }),
            "Machines on the floor: please enter a whole number.");
        AssertOk(await _t.Json("/SA/SubmitFormCorrection", new { saId = Co, zedId = Zed, certificationType = "Silver", form = Form, key = "cf_machines", value = 14 }));
        var corrected = _t.CallsTo(global::Zed.Core.Forms.AppFormChecks.CorrectSql).Single().Args;
        Assert.Equal(("14", "cf_machines", Co), (FakeSql.Arg(corrected, "Value"), FakeSql.Arg(corrected, "FieldKey"), FakeSql.Arg(corrected, "By")));

        // The home page: every unit of the assessor under the agency's review.
        _t.Fake.Queries[global::Zed.Main.MobileApi.Controllers.SAController.InReviewSql] = args =>
            FakeSql.Arg(args, "SaId") == Lead ? [new { ZedId = Zed, Certification = "Silver" }] : [];
        var all = await _t.Json("/SA/FormCorrections", new { saId = Lead });
        var one = Assert.Single(all.GetProperty("corrections").EnumerateArray());
        Assert.Equal((Zed, "Silver"), (one.GetProperty("zedId").GetString(), one.GetProperty("certificationType").GetString()));

        // Not allotted, or the agency's review is not open: refused.
        AssertFail(await _t.Json("/SA/FormCorrections", new { saId = Other, zedId = Zed, certificationType = "Silver" }), "Site Assessment data not yet allocated for the ZEDID: " + Zed);
        status = 16;
        AssertFail(await _t.Json("/SA/SubmitFormCorrection", new { saId = Lead, zedId = Zed, certificationType = "Silver", form = Form, key = "cf_machines", value = 15 }),
            "The agency's review of this site assessment is not open.");
        Assert.Empty((await _t.Json("/SA/FormCorrections", new { saId = Lead, zedId = Zed, certificationType = "Silver" })).GetProperty("corrections").EnumerateArray());
    }

    /// <summary>2026-12-21: a photo field the agency sent back is corrected with new photos (checked, stored with the assessor's photos).</summary>
    [Fact]
    public async Task The_site_assessor_corrects_a_photo_field_with_new_photos()
    {
        const string Form = global::Zed.Core.Forms.AppFormCatalogue.AssessorBasicInfo;
        var rows = new List<global::Zed.Core.Forms.AppFormCheckRow>
        {
            new() { FormKey = Form, FieldKey = "cf_board", Value = "[\"b1\"]", ValidStatus = "No", ValidStage = "AG", ValidRound = 0, ValidRemarks = "Board not visible" },
        };
        _t.Fake.Queries[global::Zed.Core.Forms.SqlAppFormStore.FieldsSql] = args => FakeSql.Arg(args, "FormKey") == Form
            ? [new global::Zed.Core.Forms.AppFormFieldRow(Form, "cf_board", true, "Name board", null, "photo", true, true, 100, "basic", null, "ADMIN1", null, null, null, true, 1)]
            : [];
        _t.Fake.Queries[global::Zed.Core.Forms.AppFormChecks.RowsSql] = _ => rows.ToList();
        _t.Fake.Queries[global::Zed.Main.MobileApi.Controllers.SAController.ReviewStatusSql] = _ => [new { CertificationStatus = (int?)15 }];

        var item = Assert.Single((await _t.Json("/SA/FormCorrections", new { saId = Lead, zedId = Zed, certificationType = "Silver" })).GetProperty("corrections").EnumerateArray());
        Assert.Equal(("photo", 1), (item.GetProperty("type").GetString(), item.GetProperty("maxItems").GetInt32()));

        MultipartFormDataContent Form2(params byte[][] files)
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent(Lead), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
                { new StringContent(Form), "form" }, { new StringContent("cf_board"), "key" },
            };
            foreach (var f in files) form.Add(new ByteArrayContent(f), "files", "p.jpg");
            return form;
        }
        async Task<JsonElement> Send(MultipartFormDataContent c) => JsonDocument.Parse(await (await _t.Client.PostAsync("/SA/SubmitFormCorrectionPhotos", c)).Content.ReadAsStringAsync()).RootElement;

        AssertFail(await Send(Form2("<html>"u8.ToArray())), "Name board: a photo is not a JPEG or PNG image.");
        AssertFail(await Send(Form2(AssessorTestHost.Jpeg, AssessorTestHost.Jpeg)), "Name board: one photo at most.");
        Assert.Empty(_t.AllFiles());
        // The typed path: an id whose photo was never sent is refused.
        AssertFail(await _t.Json("/SA/SubmitFormCorrection", new { saId = Lead, zedId = Zed, certificationType = "Silver", form = Form, key = "cf_board", value = new[] { "nope" } }),
            "Name board: the photo was not received. Please take the photo again and send it.");
        Assert.Empty(_t.CallsTo(global::Zed.Core.Forms.AppFormChecks.CorrectSql));

        var ok = await Send(Form2(AssessorTestHost.Jpeg));
        AssertOk(ok);
        var id = Assert.Single(ok.GetProperty("photoIds").EnumerateArray()).GetString()!;
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BasicInfo", id + ".jpg")));
        var corrected = _t.CallsTo(global::Zed.Core.Forms.AppFormChecks.CorrectSql).Single().Args;
        Assert.Equal(($"[\"{id}\"]", "cf_board", Lead), (FakeSql.Arg(corrected, "Value"), FakeSql.Arg(corrected, "FieldKey"), FakeSql.Arg(corrected, "By")));
    }

    // ---------------------------------------------------------------- SubmitAllocation

    [Fact]
    public async Task Allocation_by_the_lead_passes_the_assignees()
    {
        var e = await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new object[]
            {
                new { parameterId = "1", parameterCode = "1", assigneeId = Co },
                new { parameterId = "2", parameterCode = "2", assigneeId = Lead },
                new { parameterId = "3", parameterCode = "3", assigneeId = "" },
            },
        });
        AssertOk(e);
        var args = _t.LastArgs("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR");
        Assert.Equal(Zed, AssessorTestHost.Arg(args, "ZedId"));
        var rows = AssessorTestHost.Tvp(args, "AllotList")!;
        Assert.Equal(2, rows.Rows.Count);
        Assert.Equal(["0", "1", "1", Co], rows.Rows[0].ItemArray.Select(x => x?.ToString()));
    }

    [Fact]
    public async Task Allocation_by_the_co_assessor_or_another_assessor_is_refused()
    {
        foreach (var sa in new[] { Co, Other })
        {
            var e = await _t.Json("/SA/SubmitAllocation", new
            {
                saId = sa, zedId = Zed, certificationType = "Silver",
                allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Co } },
            });
            AssertNotAllotted(e, "SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR");
        }
    }

    [Fact]
    public async Task Allocation_to_an_assessor_not_on_the_unit_is_refused()
    {
        var e = await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Other } },
        });
        AssertNotAllotted(e, "SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR");
    }

    // ---------------------------------------------------------------- 2026-12-17: parameters exempted from the site assessment

    private void Exempt(int sectionId, string code) =>
        _t.Fake.Queries[SAController.ExemptedParametersSql] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Level") == "Silver"
            ? [new { SectionId = sectionId, SectionCode = code }]
            : [];

    [Fact]
    public async Task An_exempted_parameter_is_left_out_of_the_allocation()
    {
        Exempt(2, "2");
        var e = await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new object[]
            {
                new { parameterId = "1", parameterCode = "1", assigneeId = Co },
                new { parameterId = "2", parameterCode = "2", assigneeId = Lead },
            },
        });
        AssertOk(e);
        var rows = AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"), "AllotList")!;
        Assert.Equal(["1"], rows.Rows.Cast<System.Data.DataRow>().Select(r => r[1]?.ToString()));
    }

    [Fact]
    public async Task Answers_to_an_exempted_parameter_are_refused()
    {
        Exempt(1, "A1");
        var e = await _t.Json("/SA/SubmitParameter", new
        {
            saId = Co, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new { parameterId = "1", parameterCode = "A1", requirements = new object[] { new { id = 21, code = "R1", conformance = "True" } } },
        });
        AssertFail(e, string.Format(System.Globalization.CultureInfo.InvariantCulture, SAController.ExemptedParameter, "A1"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    [Fact]
    public async Task The_exempted_parameters_and_the_address_read_on_a_real_database()
    {
        // ZED_TEST_SQL = a connection string of a migrated database (e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE); skipped without it.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        foreach (var unit in await db.QuerySqlAsync<string>("SELECT TOP (10) ZedId FROM dbo.MsmeCertifications WHERE CHARINDEX('_', ZedId) = 0 ORDER BY Id DESC;"))
        {
            await db.QuerySqlAsync<SAController.ExemptedRow>(SAController.ExemptedParametersSql, new { ZedId = unit, Level = "Silver" });
            var address = await db.QuerySqlAsync<SAController.AddressRow>(SAController.UnitAddressSql, new { ZedId = unit });
            Assert.True(address.Count() <= 1);
        }
    }

    [Fact]
    public void Exempted_parameters_match_by_id_and_code_or_by_code()
    {
        IReadOnlyList<SAController.ExemptedRow> list = [new() { SectionId = 7, SectionCode = "A1" }];
        Assert.True(SAController.IsExempted(list, "7", "A1"));
        Assert.True(SAController.IsExempted(list, "7", null));
        Assert.True(SAController.IsExempted(list, "", "a1 "));
        Assert.False(SAController.IsExempted(list, "8", "A1"));
        Assert.False(SAController.IsExempted(list, "7", "A2"));
        Assert.False(SAController.IsExempted([], "7", "A1"));
    }

    // ---------------------------------------------------------------- 2026-12-02: re-allocation before the opening meeting

    private object[] _sections = [new { SectionId = 1, SectionCode = "1", AssessorId = Lead, Answered = 0 }, new { SectionId = 2, SectionCode = "2", AssessorId = Co, Answered = 0 }];

    private void Allocated()
    {
        _t.Fake.Queries[SAController.CertificationStatusSql] = _ => [9];
        _t.Fake.Queries[SAController.AllocationStateSql] = _ => _sections;
        _t.Fake.Queries[SAController.ReallocateSql] = _ => [1];
    }

    private Task<JsonElement> Reallocate(string section1To) => _t.Json("/SA/SubmitAllocation", new
    {
        saId = Lead, zedId = Zed, certificationType = "Silver",
        allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = section1To }, new { parameterId = "2", parameterCode = "2", assigneeId = Co } },
    });

    [Fact]
    public async Task The_lead_re_allocates_before_the_opening_meeting()
    {
        Allocated();
        _flags["OpenMeetingSubmitted"] = false;
        AssertOk(await Reallocate(Co));
        Assert.Empty(_t.CallsTo("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"));
        var args = _t.LastArgs(SAController.ReallocateSql);
        Assert.Equal(Zed, AssessorTestHost.Arg(args, "ZedId"));
        Assert.Equal("Silver", AssessorTestHost.Arg(args, "Level"));
        var list = JsonDocument.Parse(AssessorTestHost.Arg(args, "List")!).RootElement;
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal(1, list[0].GetProperty("SectionId").GetInt32());
        Assert.Equal(Co, list[0].GetProperty("AssessorId").GetString());
    }

    [Fact]
    public async Task Re_allocation_is_refused_after_the_opening_meeting()
    {
        Allocated();
        _flags["OpenMeetingSubmitted"] = true;
        AssertFail(await Reallocate(Co), SAController.ReallocateAfterMeeting);
        Assert.Empty(_t.CallsTo(SAController.ReallocateSql));
        Assert.Empty(_t.CallsTo("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"));
    }

    [Fact]
    public async Task Re_allocation_is_refused_when_an_answered_parameter_would_move()
    {
        Allocated();
        _flags["OpenMeetingSubmitted"] = false;
        _sections = [new { SectionId = 1, SectionCode = "1", AssessorId = Lead, Answered = 2 }, new { SectionId = 2, SectionCode = "2", AssessorId = Co, Answered = 1 }];
        AssertFail(await Reallocate(Co), SAController.ReallocateAnswered);
        Assert.Empty(_t.CallsTo(SAController.ReallocateSql));
        // Answered parameters that stay with their assessor do not stop it.
        AssertOk(await Reallocate(Lead));
        Assert.Single(_t.CallsTo(SAController.ReallocateSql));
    }

    [Fact]
    public void The_sites_answers_count_as_answered_not_the_desktops()
    {
        // 2026-12-25: on a Desktop + Onsite case the desktop's Conformance is always there, so no parameter could be moved.
        Assert.Contains("ISNULL(R.SaConformance, '')", SAController.AllocationStateSql);
        Assert.DoesNotContain("R.Conformance", SAController.AllocationStateSql);
    }

    [Fact]
    public async Task The_allocation_queries_read_on_a_real_database()
    {
        // ZED_TEST_SQL = a connection string of a migrated database (e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE); skipped without it.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        var args = new { ZedId = "NOBODY", Level = "Silver" };
        Assert.Empty(await db.QuerySqlAsync<int?>(SAController.CertificationStatusSql, args));
        Assert.Empty(await db.QuerySqlAsync<SAController.AllocationStateRow>(SAController.AllocationStateSql, args));
        Assert.Equal(0, Assert.Single(await db.QuerySqlAsync<int>(SAController.ReallocateSql, new { ZedId = "NOBODY", Level = "Silver", List = "[]" })));
    }

    /// <summary>
    /// Rule 65: on a real database the lead's allocation moves as often as needed while the unit is allocated (status 9), each time
    /// noted in the history, and no more once the status went on. Everything is rolled back.
    /// </summary>
    [Fact]
    public async Task The_lead_re_allocates_again_and_again_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await conn.OpenAsync();
        if (conn.Database.EndsWith("ZEDCS_V2_LIVE", StringComparison.Ordinal) is false) return;
        await using var tx = conn.BeginTransaction();
        var key = new { ZedId = "ZEDMREALLOT65", Level = "Silver" };
        await Dapper.SqlMapper.ExecuteAsync(conn, "INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, SiteAssessorId, CreatedDate) VALUES (@ZedId, @Level, 9, 'LEAD1', GETDATE());" +
            "INSERT dbo.MsmeSections (ZedId, SectionType, SectionId, SectionCode, SectionName, NcCount, AssessorId) VALUES (@ZedId, @Level, 1, '1', 'One', 0, 'LEAD1'), (@ZedId, @Level, 2, '2', 'Two', 0, 'LEAD1');", key, tx);
        async Task<int> Move(string to) => await Dapper.SqlMapper.QuerySingleAsync<int>(conn, SAController.ReallocateSql,
            new { key.ZedId, key.Level, List = $$"""[{"SectionId":1,"SectionCode":"1","AssessorId":"{{to}}"}]""" }, tx);
        async Task<string> Now() => string.Join(",", await Dapper.SqlMapper.QueryAsync<string>(conn, "SELECT AssessorId FROM dbo.MsmeSections WHERE ZedId = @ZedId AND SectionType = @Level ORDER BY SectionId;", key, tx));
        foreach (var to in new[] { "CO1", "LEAD1", "CO1" })
        {
            Assert.Equal(1, await Move(to));
            Assert.Equal(to + ",LEAD1", await Now());
        }
        Assert.Equal(3, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, "SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @ZedId AND CertificationType = @Level AND Descrip LIKE 'Sections re-allocated%';", key, tx));
        // An answer given at the site holds its parameter; the desktop's answer does not.
        await Dapper.SqlMapper.ExecuteAsync(conn, "INSERT dbo.MsmeRequirements (ZedId, SectionType, SectionCode, RequirementCode, NcCount, Conformance, SaConformance) VALUES (@ZedId, @Level, '1', '1.1', 0, 'Yes', 'Yes'), (@ZedId, @Level, '2', '2.1', 0, 'Yes', NULL);", key, tx);
        Assert.Equal([(1, 1), (2, 0)], (await Dapper.SqlMapper.QueryAsync<SAController.AllocationStateRow>(conn, SAController.AllocationStateSql, key, tx)).OrderBy(r => r.SectionId).Select(r => (r.SectionId, r.Answered)));
        await Dapper.SqlMapper.ExecuteAsync(conn, "UPDATE dbo.MsmeCertifications SET CertificationStatus = 10 WHERE ZedId = @ZedId AND Certification = @Level;", key, tx);
        Assert.Equal(0, await Move("LEAD1"));
        Assert.Equal("CO1,LEAD1", await Now());
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Allocation_with_no_assignee_fails_as_before()
    {
        var e = await _t.Json("/SA/SubmitAllocation", new { saId = Lead, zedId = Zed, certificationType = "Silver", allocatedParameters = Array.Empty<object>() });
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Empty(_t.CallsTo("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"));
    }

    // ---------------------------------------------------------------- SubmitSelfie

    [Fact]
    public async Task Selfie_is_stored_in_the_old_folder_and_recorded()
    {
        var e = await _t.Json("/SA/SubmitSelfie", new { saId = Co, zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1", "Selfie") });
        AssertOk(e);
        Assert.Equal(new[] { "status", "errorMessage", "refId", "token" }, e.EnumerateObject().Select(p => p.Name));
        Assert.Equal(AssessorTestHost.Jpeg, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", Co + ".jpg")));
        var args = _t.LastArgs("SP_APP_SA_SAVE_PHOTOS");
        Assert.Equal("Selfie", AssessorTestHost.Arg(args, "PhotoType"));
        Assert.Equal(Co, AssessorTestHost.Arg(args, "AssessorId"));
        Assert.Equal("s1", AssessorTestHost.Tvp(args, "PhotoList")!.Rows[0]["PhotoId"]);
    }

    [Fact]
    public async Task Selfie_for_another_assessors_unit_is_refused()
    {
        var e = await _t.Json("/SA/SubmitSelfie", new { saId = Other, zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1") });
        AssertNotAllotted(e, "SP_APP_SA_SAVE_PHOTOS");
        // Same assessor, but a certification it is not allotted to.
        e = await _t.Json("/SA/SubmitSelfie", new { saId = Lead, zedId = Zed, certificationType = "Gold", selfieImage = Photo("s1") });
        AssertNotAllotted(e, "SP_APP_SA_SAVE_PHOTOS");
    }

    [Fact]
    public async Task Selfie_gets_the_old_status_messages()
    {
        _flags["OpenMeetingSubmitted"] = false;
        AssertFail(await _t.Json("/SA/SubmitSelfie", new { saId = Lead, zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1") }),
            "MSME SA Open Meeting not Submitted for the ZEDID: " + Zed);
        _flags["ClosingMeetingSubmitted"] = true;
        AssertFail(await _t.Json("/SA/SubmitSelfie", new { saId = Lead, zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1") }),
            "MSME SA Closing Meeting Submitted, hence SA is deemed completed for the ZEDID: " + Zed);
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task Selfie_refuses_path_traversal_in_every_path_value()
    {
        // A unit id with path characters can only get past the allotment check if such a row exists.
        _t.Sql.Allot("..\\..\\x", "Silver", Lead);
        _t.Sql.Allot(Zed, "..\\Silver", Lead);
        var requests = new object[]
        {
            new { saId = "..\\..\\evil", zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1") },
            new { saId = Lead, zedId = "..\\..\\x", certificationType = "Silver", selfieImage = Photo("s1") },
            new { saId = Lead, zedId = Zed, certificationType = "..\\Silver", selfieImage = Photo("s1") },
        };
        _t.Sql.Allot(Zed, "Silver", "..\\..\\evil");
        foreach (var r in requests)
        {
            var e = await _t.Json("/SA/SubmitSelfie", r);
            Assert.Equal("0", e.GetProperty("status").GetString());
        }
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task Enforce_mode_refuses_a_write_from_an_unknown_device()
    {
        _t.Settings["Mobile:DeviceBinding"] = "Enforce";
        await _t.Devices.RememberAsync(MobileApps.SiteAssessor, Lead, new DeviceInfo { deviceId = "sa-phone" }, null);
        var refused = await _t.Json("/SA/SubmitSelfie", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1"), deviceInfo = new { deviceId = "attacker" },
        });
        Assert.Contains("not registered", refused.GetProperty("errorMessage").GetString());
        Assert.Empty(_t.AllFiles());
        var ok = await _t.Json("/SA/SubmitSelfie", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1"), deviceInfo = new { deviceId = "sa-phone" },
        });
        AssertOk(ok);
    }

    // ---------------------------------------------------------------- SubmitSiteTour

    [Fact]
    public async Task Site_tour_photos_are_stored_and_named_from_the_comment()
    {
        var e = await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "silver", siteTourPhotos = new[] { Photo("t1"), Photo("t2", data: "") }, siteTour = Array.Empty<object>(),
        });
        AssertOk(e);
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "silver", "SiteTour", "t1.jpg")));
        var rows = AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "PhotoList")!;
        Assert.Equal(1, rows.Rows.Count);
        Assert.Equal("c-t1", rows.Rows[0]["Name"]);
        Assert.Equal("SiteTour", AssessorTestHost.Arg(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "PhotoType"));
    }

    [Fact]
    public async Task Site_tour_refuses_other_units_and_path_traversal()
    {
        AssertNotAllotted(await _t.Json("/SA/SubmitSiteTour", new { saId = Other, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { Photo("t1") } }),
            "SP_APP_SA_SAVE_PHOTOS");
        var e = await _t.Json("/SA/SubmitSiteTour", new { saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { Photo("..\\..\\..\\evil") }, siteTour = Array.Empty<object>() });
        AssertFail(e, "Invalid Data.");
        Assert.Empty(_t.AllFiles());
    }

    /// <summary>A site tour photo or evidence with its own name and remark (2026-12-03: at most 100 characters, EvidenceNames).</summary>
    private static object Named(string photoId, string name, string comment) => new
    {
        photoId, name, photo = AssessorTestHost.JpegBase64, timeStamp = "t", latitude = "1", longitude = "2", comment, isPdf = false,
    };

    [Fact]
    public async Task Site_tour_refuses_a_remark_over_100_characters_before_anything_is_stored()
    {
        AssertFail(await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { Named("t1", "p", new string('r', 101)) }, siteTour = Array.Empty<object>(),
        }), EvidenceNames.TooLong);
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));

        // 100 characters (spaces around trimmed) are taken.
        AssertOk(await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { Named("t2", "p", "  " + new string('r', 100) + " ") }, siteTour = Array.Empty<object>(),
        }));
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    // ---------------------------------------------------------------- SubmitParameter / SubmitOfiComments

    /// <summary>2026-12-13 (code review): the co-assessor saves only its own parameters, and nothing after its final submit.</summary>
    [Fact]
    public async Task A_co_assessor_cannot_save_the_leads_parameter_or_save_after_its_final_submit()
    {
        object Request(string saId) => new
        {
            saId, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new { parameterId = "1", parameterCode = "A1", requirements = new object[] { new { id = 21, code = "R1", conformance = "True" } } },
        };
        _parameterOwner = Lead;
        AssertFail(await _t.Json("/SA/SubmitParameter", Request(Co)), SAController.NotYourParameter);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
        // The lead saves any parameter of the unit (it re-allots them).
        AssertOk(await _t.Json("/SA/SubmitParameter", Request(Lead)));

        _parameterOwner = Co;
        _flags["FinalSubmissionDone"] = true;
        AssertFail(await _t.Json("/SA/SubmitParameter", Request(Co)), "MSME SA Final Submit done for the ZEDID: " + Zed);
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    /// <summary>2026-12-25: a phone with an older level's or application's data sent its answers; the procedure saved none and the app took "1".</summary>
    [Fact]
    public async Task Answers_of_another_assessment_of_the_unit_are_refused()
    {
        object Request() => new
        {
            saId = Co, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new
            {
                parameterId = "1", parameterCode = "A1",
                requirements = new object[] { new { id = 21, code = "R1", conformance = "True" }, new { id = 900, code = "R2", conformance = "True" } },
            },
        };
        _t.Fake.Queries[SAController.OtherRequirementsSql] = args =>
            JsonSerializer.Deserialize<long[]>(FakeSql.Arg(args, "Ids")!)!.Where(id => id >= 900).Cast<object?>();
        AssertFail(await _t.Json("/SA/SubmitParameter", Request()), SAController.OtherAssessmentAnswers);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
        var args = _t.LastArgs(SAController.OtherRequirementsSql);
        Assert.Equal((Zed, "Silver", "A1"), (FakeSql.Arg(args, "ZedId"), FakeSql.Arg(args, "Level"), FakeSql.Arg(args, "Code")));
        // The case's own rows are saved as before.
        _t.Fake.Queries[SAController.OtherRequirementsSql] = _ => [];
        AssertOk(await _t.Json("/SA/SubmitParameter", Request()));
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    [Fact]
    public async Task The_parameter_queries_run_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        Assert.Equal([1L, 2L], (await db.QuerySqlAsync<long>(SAController.OtherRequirementsSql, new { ZedId = "NOBODY", Level = "Silver", Code = "1", Ids = "[1,2]" })).Order());
        Assert.Equal(0, await db.ExecuteSqlAsync(SAController.RemoveRequirementPhotosSql, new { ZedId = "NOBODY", Level = "Silver", Ids = "[1,2]" }));
    }

    /// <summary>2026-12-25: a synced Yes changed to No at every checkpoint kept the Yes's photos; any other answer without photos keeps them.</summary>
    [Fact]
    public async Task Changing_a_synced_answer_to_No_removes_its_photos()
    {
        string? before = "Yes";
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 501L, OptionCode = "1", OptionName = "Has a quality policy", SaAnswer = before }];
        object Request(string answer, object[]? addedEvidences) => new
        {
            saId = Co, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new
            {
                parameterId = "1", parameterCode = "A1",
                requirements = new object[]
                {
                    new { id = 21, code = "R1", conformance = answer, comments = "", addedEvidences,
                          checkpointAnswers = new object[] { new { id = 501, answer, remarks = "Seen at the site" } } },
                },
            },
        };
        AssertOk(await _t.Json("/SA/SubmitParameter", Request("No", [])));
        Assert.Equal("[21]", FakeSql.Arg(_t.LastArgs(SAController.RemoveRequirementPhotosSql), "Ids"));

        // Still Yes (its photos may be on the server only), an app that sends no list, or a No as before: nothing is removed.
        _t.Fake.Calls.Clear();
        AssertOk(await _t.Json("/SA/SubmitParameter", Request("Yes", [])));
        AssertOk(await _t.Json("/SA/SubmitParameter", Request("No", null)));
        before = "No";
        AssertOk(await _t.Json("/SA/SubmitParameter", Request("No", [])));
        before = null;
        AssertOk(await _t.Json("/SA/SubmitParameter", Request("No", [])));
        Assert.Empty(_t.CallsTo(SAController.RemoveRequirementPhotosSql));
    }

    [Fact]
    public async Task Parameter_passes_requirements_and_linked_evidence_ids()
    {
        var e = await _t.Json("/SA/SubmitParameter", new
        {
            saId = Co, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new
            {
                parameterId = "1", parameterCode = "A1",
                requirements = new object[]
                {
                    new { id = 21, code = "R1", conformance = "True", comments = "fine", addedEvidences = new[] { Photo("e1"), Photo("") } },
                    new { id = 22, code = "R2", conformance = "False" },
                },
            },
        });
        AssertOk(e);
        var args = _t.LastArgs("SP_APP_SA_SAVE_PARAMETER");
        Assert.Equal("A1", AssessorTestHost.Arg(args, "ParameterCode"));
        Assert.Equal("Parameters", AssessorTestHost.Arg(args, "PhotoType"));
        var reqs = AssessorTestHost.Tvp(args, "RequirementsList")!;
        Assert.Equal(["21", "R1", "True", "fine"], reqs.Rows[0].ItemArray.Select(x => x?.ToString()));
        Assert.Equal("", reqs.Rows[1]["AssessorRemarks"]);
        var photos = AssessorTestHost.Tvp(args, "PhotoList")!;
        Assert.Equal(1, photos.Rows.Count);
        Assert.Equal("21", photos.Rows[0]["PhotoType"]);
    }

    /// <summary>Requirement 21's checkpoints: 501 with a mandatory evidence (uploaded, verified), 502 with actions needed.</summary>
    private void Checkpoints(string verified = "Yes")
    {
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 21L, Id = 501L, OptionCode = "1", OptionName = "Has a quality policy", ActionsNeeded = (string?)null, DaAnswer = "Yes" },
               new { RequirementRowId = 21L, Id = 502L, OptionCode = "2", OptionName = "Policy is displayed", ActionsNeeded = "Display it in the local language\nTrain supervisors", DaAnswer = "Partial" }]
            : [];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 31L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = verified }];
    }

    private static object CheckpointParameter(object? checkpointAnswers) => new
    {
        saId = Co, zedId = Zed, certificationType = "Silver",
        allottedParameterObj = new
        {
            parameterId = "1", parameterCode = "A1",
            requirements = new object[] { new { id = 21, code = "R1", conformance = "True", comments = "", checkpointAnswers } },
        },
    };

    [Fact]
    public async Task A_requirement_with_checkpoints_takes_its_conformance_from_the_checkpoint_answers()
    {
        Checkpoints();
        AssertOk(await _t.Json("/SA/SubmitParameter", CheckpointParameter(new object[]
        {
            new { id = 501, answer = "Yes" },
            new { id = 502, answer = "Partial", actions = new[] { "Display it in the local language" } },
        })));
        // The app said Yes; the checkpoints say No (a Partial is not conforming), with the summary as remarks.
        var reqs = AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PARAMETER"), "RequirementsList")!;
        Assert.Equal("No", reqs.Rows[0]["Conformance"]);
        Assert.Equal("2. Partial: Display it in the local language.", reqs.Rows[0]["AssessorRemarks"]);
        // The answers are saved after the parameter (the site columns of MsmeOptions).
        var save = _t.Fake.Calls.Last(c => c.Name.Contains("UPDATE dbo.MsmeOptions SET SaAnswer", StringComparison.Ordinal));
        static string? Value(object? args, string name) =>
            (args as Dapper.DynamicParameters)!.Get<object?>(name) switch { Dapper.DbString s => s.Value, var v => v?.ToString() };
        Assert.Equal("Partial", Value(save.Args, "Answer1"));
        Assert.Equal("Display it in the local language", Value(save.Args, "Actions1"));
    }

    /// <summary>
    /// 2026-12-04 (migration 0133): the app's own answers are kept (SaAppAnswer, SaAppConformance), the reference the onsite review
    /// on the web is checked against (an app Partial / No cannot be made Yes there).
    /// </summary>
    [Fact]
    public async Task The_apps_own_answers_are_kept_for_the_web_review()
    {
        Checkpoints();
        AssertOk(await _t.Json("/SA/SubmitParameter", new
        {
            saId = Co, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new
            {
                parameterId = "1", parameterCode = "A1",
                requirements = new object[]
                {
                    new { id = 21, code = "R1", conformance = "True", comments = "", checkpointAnswers = new object[]
                    {
                        new { id = 501, answer = "Yes" },
                        new { id = 502, answer = "Partial", actions = new[] { "Display it in the local language" } },
                    } },
                    // No checkpoints: the app's own Yes / No ("False" from older builds).
                    new { id = 22, code = "R2", conformance = "False", comments = "Missing" },
                },
            },
        }));
        static string? Value(object? args, string name) =>
            (args as Dapper.DynamicParameters)!.Get<object?>(name) switch { Dapper.DbString s => s.Value, var v => v?.ToString() };
        var kept = Assert.Single(_t.Fake.Calls, c => c.Name.StartsWith(SiteAppAnswers.CheckpointUpdateSql(0), StringComparison.Ordinal));
        Assert.Contains(SiteAppAnswers.CheckpointUpdateSql(1), kept.Name);
        Assert.Contains(SiteAppAnswers.RequirementUpdateSql(1), kept.Name);
        Assert.Equal(("501", "Yes", "502", "Partial"), (Value(kept.Args, "Id0"), Value(kept.Args, "Answer0"), Value(kept.Args, "Id1"), Value(kept.Args, "Answer1")));
        // Requirement 21 follows its checkpoints (No); requirement 22 is the app's False.
        Assert.Equal(("21", "No", "22", "No"),
            (Value(kept.Args, "Requirement0"), Value(kept.Args, "Conformance0"), Value(kept.Args, "Requirement1"), Value(kept.Args, "Conformance1")));
        Assert.Equal(("ZEDMSME000001", "Silver"), (Value(kept.Args, "ZedId"), Value(kept.Args, "Certification")));
        // After the app's own save (the parameter, then the site answers).
        var calls = _t.Fake.Calls.Select(c => c.Name).ToList();
        Assert.True(calls.FindIndex(c => c.Contains("UPDATE dbo.MsmeOptions SET SaAnswer", StringComparison.Ordinal)) < calls.IndexOf(kept.Name));
    }

    [Fact]
    public async Task Checkpoint_answers_follow_the_web_rules_and_an_old_app_is_asked_to_update()
    {
        Checkpoints(verified: "No");
        // Yes needs the mandatory evidence not refused by the desktop assessor.
        var refused = await _t.Json("/SA/SubmitParameter", CheckpointParameter(new object[] { new { id = 501, answer = "Yes" }, new { id = 502, answer = "Yes" } }));
        Assert.Equal("0", refused.GetProperty("status").GetString());
        Assert.Contains("\"Policy\" was not verified", refused.GetProperty("errorMessage").GetString());
        // A Partial needs the actions needed ticked.
        refused = await _t.Json("/SA/SubmitParameter", CheckpointParameter(new object[] { new { id = 501, answer = "No", remarks = "Not written" }, new { id = 502, answer = "Partial" } }));
        Assert.Contains("please tick the actions needed", refused.GetProperty("errorMessage").GetString());
        // An app without checkpoint answers (before V4).
        AssertFail(await _t.Json("/SA/SubmitParameter", CheckpointParameter(null)), "Please update the ZED SA app to answer this requirement checkpoint by checkpoint.");
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_APP_SA_SAVE_PARAMETER");
    }

    /// <summary>Requirement 21's listed evidences: 31 of checkpoint 1, 32 of the requirement itself.</summary>
    private void Listed() => _t.Fake.Queries[SiteEvidenceChecks.Sql("dbo")] = _ =>
        [new { RequirementRowId = 21L, Id = 31L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" },
         new { RequirementRowId = 21L, Id = 32L, OptionCode = (string?)null, EvidenceName = "Training register", Mandatory = false, Uploaded = false, IsVerified = (string?)null }];

    private static object EvidenceParameter(object[] checkpointAnswers, object[]? evidenceChecks, string[]? photos = null) => new
    {
        saId = Co, zedId = Zed, certificationType = "Silver",
        allottedParameterObj = new
        {
            parameterId = "1", parameterCode = "A1",
            requirements = new object[]
            {
                new
                {
                    id = 21, code = "R1", conformance = "True", comments = "• Policy seen", checkpointAnswers, evidenceChecks,
                    addedEvidences = (photos ?? []).Select(id => new { photoId = id, name = "Policy", timeStamp = "t", latitude = "1", longitude = "2" }).ToArray(),
                },
            },
        },
    };

    private static readonly object[] AllYes = [new { id = 501, answer = "Yes" }, new { id = 502, answer = "Yes" }];

    [Fact]
    public async Task Each_listed_evidence_is_answered_and_photographed_when_available()
    {
        Checkpoints();
        Listed();
        // An app without the checks (before the listed evidences).
        AssertFail(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes, null)), SAController.EvidenceNeedUpdate);
        AssertFail(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes, [new { id = 31, available = "Yes", photoIds = new[] { "p1" } }], ["p1"])),
            "R1: Please answer whether \"Training register\" is available at the site.");
        // A Yes needs its photo among the requirement's photos.
        AssertFail(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes,
            [new { id = 31, available = "Yes", photoIds = new[] { "p9" } }, new { id = 32, available = "Yes", photoIds = new[] { "p2" } }], ["p2"])),
            "R1: Please capture a photo of \"Policy\".");
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_APP_SA_SAVE_PARAMETER");

        AssertOk(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes,
            [new { id = 31, available = "Yes", photoIds = new[] { "p1" } }, new { id = 32, available = "yes", photoIds = new[] { "p2", "p3" } }], ["p1", "p2", "p3"])));
        var saves = _t.Fake.Calls.Where(c => c.Name == SiteEvidenceChecks.UpdateSql).ToList();
        Assert.Equal(2, saves.Count);
        string? Arg(int i, string name) => ((Dapper.DbString)saves[i].Args!.GetType().GetProperty(name)!.GetValue(saves[i].Args)!).Value;
        Assert.Equal("Yes", Arg(1, "Available"));
        Assert.Equal("p2,p3", Arg(1, "PhotoIds"));

        // At most three photos of one evidence.
        AssertFail(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes,
            [new { id = 31, available = "Yes", photoIds = new[] { "p1", "p2", "p3", "p4" } }, new { id = 32, available = "No" }], ["p1", "p2", "p3", "p4"])),
            "R1: \"Policy\" takes at most 3 photos.");
    }

    /// <summary>
    /// 2026-12-30 (rule 59): an onsite visit of a case paid since: every Yes has its own photo and remark; an older app is told to
    /// update and keeps its answers on the phone. Partial and No need their actions only. An earlier case is not touched.
    /// </summary>
    [Fact]
    public async Task Every_yes_of_a_new_case_has_its_own_photo_and_remark()
    {
        Checkpoints();
        _t.Fake.Queries[SiteEvidenceChecks.Sql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 31L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" }];
        _t.Fake.Queries[YesEvidenceRule.AppliesSql] = _ => [1];
        object[] checks = [new { id = 31, available = "Yes", photoIds = new[] { "p1" } }];
        object Answers(string? firstRemark, string[] second, string? secondRemark = "\u2022 Displayed") => EvidenceParameter(
            [new { id = 501, answer = "Yes", remarks = firstRemark, photoIds = new[] { "p1" } }, new { id = 502, answer = "Yes", remarks = secondRemark, photoIds = second }], checks, ["p1", "p2"]);

        AssertFail(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes, checks, ["p1"])), SAController.CheckpointPhotosNeedUpdate);
        AssertFail(await _t.Json("/SA/SubmitParameter", Answers(null, ["p2"])), "R1: Checkpoint 1: Yes needs at least one remark.");
        AssertFail(await _t.Json("/SA/SubmitParameter", Answers("\u2022 Policy seen", [])), "R1: Checkpoint 2: Yes needs at least one picture.");
        // A photo id that is not among the photos sent is no evidence.
        AssertFail(await _t.Json("/SA/SubmitParameter", Answers("\u2022 Policy seen", ["p9"])), "R1: Checkpoint 2: Yes needs at least one picture.");
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));

        var saved = await _t.Json("/SA/SubmitParameter", Answers("\u2022 Policy seen", ["p2"]));
        Assert.True(saved.GetProperty("status").GetString() == "1", saved.ToString());
        Assert.Equal([("1", "[\"p1\"]"), ("2", "[\"p2\"]")], _t.CallsTo(SitePictures.TieSql).Select(c => (FakeSql.Arg(c.Args, "OptionCode")!, FakeSql.Arg(c.Args, "Ids")!)).Order());

        // As the app sends it: the photo of a listed evidence comes with the evidence, its checkpoint names none.
        object AsTheApp(string[] ofEvidence) => EvidenceParameter(
            [new { id = 501, answer = "Yes", remarks = "\u2022 Policy seen" }, new { id = 502, answer = "Yes", remarks = "\u2022 Displayed", photoIds = new[] { "p2" } }],
            [new { id = 31, available = ofEvidence.Length > 0 ? "Yes" : "No", photoIds = ofEvidence }], ["p1", "p2"]);
        AssertOk(await _t.Json("/SA/SubmitParameter", AsTheApp(["p1"])));
        AssertFail(await _t.Json("/SA/SubmitParameter", AsTheApp([])), "R1: Checkpoint 1: Yes needs a picture of \"Policy\".");

        // Rule 63: an optional evidence without a photo holds nothing back, alone at its checkpoint or beside a mandatory one.
        _t.Fake.Queries[SiteEvidenceChecks.Sql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 31L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" },
             new { RequirementRowId = 21L, Id = 32L, OptionCode = "1", EvidenceName = "Board", Mandatory = false, Uploaded = false, IsVerified = (string?)null },
             new { RequirementRowId = 21L, Id = 33L, OptionCode = "2", EvidenceName = "Register", Mandatory = false, Uploaded = false, IsVerified = (string?)null }];
        _t.Fake.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 31L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" },
             new { RequirementRowId = 21L, Id = 33L, OptionCode = "2", EvidenceName = "Register", Mandatory = false, Uploaded = false, IsVerified = (string?)null }];
        object Optional(params object[] others) => EvidenceParameter(
            [new { id = 501, answer = "Yes", remarks = "\u2022 Policy seen" }, new { id = 502, answer = "Yes", remarks = "\u2022 Displayed" }],
            [new { id = 31, available = "Yes", photoIds = new[] { "p1" } }, .. others], ["p1"]);
        AssertOk(await _t.Json("/SA/SubmitParameter", Optional(new { id = 32, available = "No" }, new { id = 33, available = "No" })));
        AssertOk(await _t.Json("/SA/SubmitParameter", Optional()));
        _t.Fake.Queries[YesEvidenceRule.AppliesSql] = _ => [0];   // paid before the rule: every listed one, as it was
        AssertFail(await _t.Json("/SA/SubmitParameter", Optional(new { id = 32, available = "No" }, new { id = 33, available = "No" })),
            "R1: Checkpoint 1 cannot be Yes: \"Board\" is not available at the site.");
        _t.Fake.Queries[YesEvidenceRule.AppliesSql] = _ => [1];
        _t.Fake.Queries.Remove(CheckpointAnswers.EvidenceSql("dbo"), out var _);
        _t.Fake.Queries[SiteEvidenceChecks.Sql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 31L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" }];

        // Partial: the actions needed, no photo and no remark.
        object Partial(string[]? actions) => EvidenceParameter(
            [new { id = 501, answer = "Yes", remarks = "\u2022 Policy seen", photoIds = new[] { "p1" } }, new { id = 502, answer = "Partial", actions, photoIds = Array.Empty<string>() }], checks, ["p1"]);
        AssertFail(await _t.Json("/SA/SubmitParameter", Partial(null)), "R1: Checkpoint 2: please tick the actions needed.");
        AssertOk(await _t.Json("/SA/SubmitParameter", Partial(["Train supervisors"])));
    }

    [Theory]
    [InlineData(1, "", 0, "R1: Yes needs at least one picture as evidence.")]
    [InlineData(1, "", 1, "R1: Yes needs at least one remark.")]
    [InlineData(1, "\u2022 Seen", 1, null)]
    [InlineData(0, "", 0, null)]   // paid before the rule
    public async Task A_yes_of_a_requirement_without_checkpoints_needs_its_photo_and_remark(int applies, string comments, int photos, string? message)
    {
        _t.Fake.Queries[YesEvidenceRule.AppliesSql] = _ => [applies];
        var e = await _t.Json("/SA/SubmitParameter", new
        {
            saId = Co, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new
            {
                parameterId = "1", parameterCode = "A1",
                requirements = new object[]
                {
                    new { id = 21, code = "R1", conformance = "Yes", comments, addedEvidences = Enumerable.Range(0, photos).Select(i => Photo("e" + i)).ToArray() },
                    new { id = 22, code = "R2", conformance = "No", comments = "" },
                },
            },
        });
        if (message is null) AssertOk(e); else AssertFail(e, message);
    }

    // 2026-12-15 (the user: "I have captured all the evidences in Site Assessor app but not able to sync"): a mandatory evidence the
    // unit did not upload (or the desktop assessor refused) counts for Yes once the site assessor photographs it.
    [Fact]
    public async Task A_mandatory_evidence_photographed_at_the_site_counts_for_yes()
    {
        Checkpoints(verified: "No");
        Listed();
        AssertOk(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes,
            [new { id = 31, available = "Yes", photoIds = new[] { "p1" } }, new { id = 32, available = "Yes", photoIds = new[] { "p2" } }], ["p1", "p2"])));
        Assert.Equal("Yes", AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PARAMETER"), "RequirementsList")!.Rows[0]["Conformance"]);
    }

    [Fact]
    public async Task An_evidence_not_available_keeps_the_requirement_from_conforming()
    {
        Checkpoints();
        Listed();
        // The policy (checkpoint 1) is not available: checkpoint 1 cannot be Yes.
        AssertFail(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes,
            [new { id = 31, available = "No" }, new { id = 32, available = "Yes", photoIds = new[] { "p2" } }], ["p2"])),
            "R1: Checkpoint 1 cannot be Yes: \"Policy\" is not available at the site.");
        // The register (no checkpoint) is not available: the requirement cannot be Yes, whichever checkpoint says so.
        AssertFail(await _t.Json("/SA/SubmitParameter", EvidenceParameter(AllYes,
            [new { id = 31, available = "Yes", photoIds = new[] { "p1" } }, new { id = 32, available = "No" }], ["p1"])),
            "R1: The conformance cannot be Yes: \"Training register\" is not available at the site.");
        // With a Partial checkpoint the requirement is No (an NC) and the answers are kept.
        AssertOk(await _t.Json("/SA/SubmitParameter", EvidenceParameter(
            [new { id = 501, answer = "Yes" }, new { id = 502, answer = "Partial", actions = new[] { "Train supervisors" } }],
            [new { id = 31, available = "Yes", photoIds = new[] { "p1" } }, new { id = 32, available = "No" }], ["p1"])));
        Assert.Equal("No", AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PARAMETER"), "RequirementsList")!.Rows[0]["Conformance"]);
    }

    [Fact]
    public async Task Parameter_and_ofi_comments_for_another_assessors_unit_are_refused()
    {
        AssertNotAllotted(await _t.Json("/SA/SubmitParameter", new
        {
            saId = Other, zedId = Zed, certificationType = "Silver",
            allottedParameterObj = new { parameterId = "1", parameterCode = "A1", requirements = new[] { new { id = 1, code = "R1", conformance = "True" } } },
        }), "SP_APP_SA_SAVE_PARAMETER");
        AssertNotAllotted(await _t.Json("/SA/SubmitOfiComments", new { saId = Other, zedId = Zed, certificationType = "Silver", parameterCode = "A1", ofiComments = "x" }),
            "SP_APP_SA_SAVE_OFI_COMMENTS");
    }

    [Fact]
    public async Task Ofi_comments_are_saved()
    {
        AssertOk(await _t.Json("/SA/SubmitOfiComments", new { saId = Lead, zedId = Zed, certificationType = "Silver", parameterId = "1", parameterCode = "A1", ofiComments = "improve" }));
        var args = _t.LastArgs("SP_APP_SA_SAVE_OFI_COMMENTS");
        Assert.Equal("improve", AssessorTestHost.Arg(args, "OfiComments"));
        Assert.Equal(Lead, AssessorTestHost.Arg(args, "AssessorId"));
    }

    // ---------------------------------------------------------------- Start / End assessment

    [Fact]
    public async Task Open_meeting_saves_photos_and_participants()
    {
        _flags["OpenMeetingSubmitted"] = false;
        var e = await _t.Json("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = new[] { Photo("m1", "Exterior") },
            startParticipants = new[] { new { name = "A", designation = (string?)null } },
        });
        AssertOk(e);
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "Exterior_m1.jpg")));
        var args = _t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING");
        Assert.Equal("Open Meeting", AssessorTestHost.Arg(args, "PhotoType"));
        Assert.Equal("start", AssessorTestHost.Arg(args, "Comments"));
        Assert.Equal("", AssessorTestHost.Tvp(args, "ParticipantsList")!.Rows[0]["Designation"]);
        // 2026-12-25: all of it or nothing.
        Assert.Equal(["SP_SA_APP_INSERT_OPEN_MEETING"], _t.Fake.Transacted);
        Assert.Equal(0, _t.Fake.RolledBack);
    }

    /// <summary>
    /// 2026-12-30: an outside picture the app let through without confirming it as real is marked, in the meeting's transaction; the
    /// mark on any other picture is not taken, and an app that sends none marks none.
    /// </summary>
    [Fact]
    public async Task Only_an_outside_picture_is_marked_not_confirmed_as_real()
    {
        _flags["OpenMeetingSubmitted"] = false;
        object Shot(string id, string name, bool? mark) => new { photoId = id, name, photo = AssessorTestHost.JpegBase64, timeStamp = "t", notConfirmedReal = mark };
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = new[] { Shot("e1", "Site Exterior Photo 1", true), Shot("e2", "Site Exterior Photo 2", null), Shot("m1", "Opening Meeting Photo", true) },
            startParticipants = new[] { new { name = "A", designation = "Manager" } },
        }));
        var marks = _t.Fake.Calls.Where(c => c.Name == OutsidePictures.MarkSql).ToList();
        Assert.Equal((Zed, "e1"), (FakeSql.Arg(Assert.Single(marks).Args, "ZedId"), FakeSql.Arg(marks[0].Args, "PhotoId")));
        Assert.Equal(["SP_SA_APP_INSERT_OPEN_MEETING", OutsidePictures.MarkSql], _t.Fake.Transacted);
    }

    /// <summary>2026-12-25: a meeting whose save fails part way is undone whole and answered as failed, so the app sends it again.</summary>
    [Fact]
    public async Task A_meeting_that_fails_part_way_is_undone()
    {
        _flags["OpenMeetingSubmitted"] = false;
        _t.Sql.Failing["SP_SA_APP_INSERT_OPEN_MEETING"] = true;
        var e = await _t.Json("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = new[] { Photo("m1", "Exterior") }, startParticipants = new[] { new { name = "A", designation = "Manager" } },
        });
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(1, _t.Fake.RolledBack);
    }

    /// <summary>2026-12-25: the opening meeting and the basic information are the lead's; the allotment decides, not the userType sent.</summary>
    [Fact]
    public async Task A_co_assessor_cannot_do_the_leads_steps()
    {
        _flags["OpenMeetingSubmitted"] = false;
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Co, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = new[] { Photo("m1", "Exterior") }, startParticipants = new[] { new { name = "A", designation = "Manager" } },
        }), SAController.LeadStepOnly);
        AssertFail(await _t.Json("/SA/SubmitBasicInformation", new { saId = Co, zedId = Zed, certificationType = "Silver", basicInformation = new { energySources = new[] { "x" } } }),
            SAController.LeadStepOnly);
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { saId = Co, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1") } }), SAController.LeadStepOnly);
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_INSERT_BASIC_INFO"));
        Assert.Empty(_t.AllFiles());
    }

    /// <summary>
    /// 2026-11-30 (the product owner): no opening meeting without its photo, its remarks and a participant from the unit; the
    /// assessors are always participants (added when left out).
    /// </summary>
    [Fact]
    public async Task Open_meeting_needs_photo_remarks_and_a_unit_participant_and_keeps_the_assessors()
    {
        _flags["OpenMeetingSubmitted"] = false;
        _t.Fake.Queries[SAController.MeetingAssessorsSql] = _ => [new { SiteAssessorId = Lead, LeadName = "Ravi Kumar", CoAssessorId = Co, CoName = "Asha Rao" }];
        object Request(string? comment = "start", bool photo = true, params string[] names) => new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = comment,
            assessmentPhotos = photo ? new[] { Photo("m1", "Opening Meeting Photo") } : [],
            startParticipants = names.Select(n => new { name = n, designation = "Manager" }).ToArray(),
        };

        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request(photo: false, names: ["Unit Head"])), SAController.OpenMeetingNoPhoto);
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request(comment: "  ", names: ["Unit Head"])), SAController.OpenMeetingNoRemarks);
        // Only the assessors (any case or spacing of their names) is not enough.
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request(names: ["Ravi Kumar", " asha  rao "])), SAController.OpenMeetingNoUnitParticipant);
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request()), SAController.OpenMeetingNoUnitParticipant);
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_SA_APP_INSERT_OPEN_MEETING");
        Assert.Empty(_t.AllFiles());

        // The co-assessor was deleted in the app: put back, in front of the unit's people.
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", Request(names: ["Ravi Kumar", "Unit Head"])));
        var list = AssessorTestHost.Tvp(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "ParticipantsList")!;
        Assert.Equal(["Asha Rao", "Ravi Kumar", "Unit Head"], list.Rows.Cast<System.Data.DataRow>().Select(r => (string)r["Name"]));
        Assert.Equal("Assessor", list.Rows[0]["Designation"]);
    }

    /// <summary>2026-11-21 (the product owner): one onsite assessment at a time; another one's days covering today block the start.</summary>
    [Fact]
    public async Task Starting_is_refused_while_another_onsite_assessment_covers_today()
    {
        _flags["OpenMeetingSubmitted"] = false;
        _t.Fake.Queries[AssessorBusyDays.Sql] = args => AssessorTestHost.Arg(args, "UserId") == Lead
            ? [new { Source = "Assessment", ZedId = "ZEDMSME000777", Certification = "Gold", AssessmentDate = DateTime.Today.AddDays(-1), Days = 3 },
               new { Source = "Assessment", ZedId = Zed, Certification = "Silver", AssessmentDate = DateTime.Today, Days = 1 }]
            : [];
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver" }),
            "You cannot start this assessment today: you are allotted the onsite assessment of ZEDMSME000777 (Gold onsite assessment, " +
            DateTime.Today.AddDays(-1).ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + " to " +
            DateTime.Today.AddDays(1).ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + "). An assessor can do only one onsite assessment at a time.");
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_SA_APP_INSERT_OPEN_MEETING");

        // Only the unit's own assessment covers today (it is left out): the start goes through.
        _t.Fake.Queries[AssessorBusyDays.Sql] = _ => [new { Source = "Assessment", ZedId = Zed, Certification = "Silver", AssessmentDate = DateTime.Today, Days = 1 }];
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = new[] { Photo("m1", "Exterior") }, startParticipants = new[] { new { name = "A", designation = (string?)null } },
        }));
    }

    [Fact]
    public async Task Open_meeting_twice_gets_the_old_message_and_traversal_is_refused()
    {
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver" }),
            "MSME SA Open Meeting Submitted for the ZEDID: " + Zed);
        _flags["OpenMeetingSubmitted"] = false;
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", assessmentPhotos = new[] { Photo("m1", "..\\..\\..\\x") },
            inputComment = "start", startParticipants = new[] { new { name = "Unit Head", designation = "Manager" } },
        }), "Invalid Data.");
        AssertNotAllotted(await _t.Json("/SA/SubmitStartAssessment", new { saId = Other, zedId = Zed, certificationType = "Silver" }),
            "SP_SA_APP_INSERT_OPEN_MEETING");
    }

    /// <summary>
    /// 2026-12-13 (code review): a meeting sent again by the app's queue (its first answer lost) is answered as saved when this
    /// assessor's row of the current round is already recorded; nothing is saved twice.
    /// </summary>
    [Fact]
    public async Task A_retried_meeting_or_final_submit_is_answered_as_saved()
    {
        var recorded = new HashSet<string>();
        _t.Fake.Queries[SAController.MeetingRecordedSql] = args =>
            [recorded.Contains(FakeSql.Arg(args, "AssessorId") + "|" + FakeSql.Arg(args, "MeetingType")) ? 1 : 0];
        // Without a recorded row the old message stays.
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver" }),
            "MSME SA Open Meeting Submitted for the ZEDID: " + Zed);
        recorded.Add(Lead + "|Open Meeting");
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver" }));
        // Another assessor's row does not count.
        recorded.Add(Lead + "|Final Submit");
        _flags["FinalSubmissionDone"] = true;
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", endComment = "done" }),
            "MSME SA Final Submission done for the ZEDID: " + Zed);
        recorded.Add(Co + "|Final Submit");
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", endComment = "done" }));
        _flags["ClosingMeetingSubmitted"] = true;
        recorded.Add(Lead + "|Close Meeting");
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", endComment = "closed" }));
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_SA_APP_INSERT_OPEN_MEETING");
    }

    /// <summary>2026-12-30 (rule 54): the closing meeting and the final submission need their comments.</summary>
    [Fact]
    public async Task Closing_meeting_and_final_submit_need_their_comments()
    {
        foreach (var none in new[] { null, "", "  " })
            AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", endComment = none }), SAController.FinalSubmitNoComment);
        _flags["FinalSubmissionDone"] = true;
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", endComment = " " }), SAController.CloseMeetingNoComment);
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
    }

    [Fact]
    public async Task Co_assessor_final_submit_and_lead_closing_meeting()
    {
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", endComment = "done" }));
        Assert.Equal("Final Submit", AssessorTestHost.Arg(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "PhotoType"));

        _flags["FinalSubmissionDone"] = true;
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", endComment = "closed",
            assessmentPhotos = new[] { Photo("c1", "Closing") }, endParticipants = new[] { new { name = "B", designation = "CEO" } },
        }));
        Assert.Equal("Close Meeting", AssessorTestHost.Arg(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "PhotoType"));
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "Closing_c1.jpg")));
    }

    [Fact]
    public async Task The_final_submit_checklist_is_checked_and_recorded_when_the_app_sends_it()
    {
        // 2026-11-17 (approved): the Admin's assessor final submit checklist (Onsite); an older app (no list) goes through as before.
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", endComment = "done", submitChecklist = new[] { "coi" } }),
            "Please tick all 5 checklist items before you submit (4 not ticked).");
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));

        var all = global::Zed.Core.Assessment.SubmissionChecklists.AssessorSubmitKind.Defaults.Select(i => i.Id).ToArray();
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", endComment = "done", submitChecklist = all }));
        var ticks = Assert.Single(_t.Fake.Calls, c => c.Name.StartsWith("INSERT INTO dbo.AssessorComments", StringComparison.Ordinal) && c.Name.Contains("'SubmitChk'"));
        Assert.Equal(("assessor-submit", "Onsite", "Co-assessor", Co),
            (AssessorTestHost.Arg(ticks.Args, "Checklist"), AssessorTestHost.Arg(ticks.Args, "Stage"), AssessorTestHost.Arg(ticks.Args, "Role"), AssessorTestHost.Arg(ticks.Args, "By")));
    }

    [Fact]
    public async Task Closing_meeting_needs_every_site_tour_section_minimum()
    {
        _flags["FinalSubmissionDone"] = true;
        // Production / Machine Shop (3 needed) has two; an unsectioned photo of an older app counts for none.
        _tour = FullTour().Where(r => !((dynamic)r).PhotoId.Equals("production-3"))
            .Append(new { PhotoId = "old", Name = "gate" }).ToList();
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", endComment = "x" }),
            "Site Tour: \"Production / Machine Shop\" needs at least 3 photos (2 uploaded). Please capture and sync them before the closing meeting.");
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));

        // A photo sent twice (a resend) counts once; renumbered sections still count by name.
        _tour = FullTour().Append(new { PhotoId = "production-1", Name = "3. Production / Machine Shop - photo 1" })
            .Select(r => (object)new { ((dynamic)r).PhotoId, Name = ((string)((dynamic)r).Name).Replace("3. Production", "7. Production") }).ToList();
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", endComment = "x" }));
    }

    [Fact]
    public async Task Co_assessor_final_submit_does_not_check_the_site_tour()
    {
        _tour = [];
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", endComment = "done" }));
    }

    [Fact]
    public async Task End_assessment_role_must_match_the_allotment()
    {
        // The co-assessor cannot close the assessment by claiming to be the lead, and the reverse.
        AssertNotAllotted(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Co, zedId = Zed, certificationType = "Silver" }),
            "SP_SA_APP_INSERT_OPEN_MEETING");
        AssertNotAllotted(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Lead, zedId = Zed, certificationType = "Silver" }),
            "SP_SA_APP_INSERT_OPEN_MEETING");
    }

    /// <summary>2026-12-29 (the user): the lead's app asks before the closing meeting whether the co-assessor has submitted.</summary>
    [Fact]
    public async Task Close_readiness_waits_for_the_co_assessor_and_names_them()
    {
        _t.Fake.Queries[SAController.MeetingAssessorsSql] = _ => [new { SiteAssessorId = Lead, LeadName = "L One", CoAssessorId = Co, CoName = "C Two" }];
        async Task<(bool Ready, string? Reason)> Ask()
        {
            var r = await _t.Json("/SA/CloseReadiness", new { saId = Lead, zedId = Zed, certificationType = "Silver" });
            AssertOk(r);
            return (r.GetProperty("ready").GetBoolean(), r.TryGetProperty("reason", out var x) ? x.GetString() : null);
        }
        Assert.Equal((false, "The co-assessor C Two has not done the Final Submit in the app yet. You can close the assessment after the co-assessor's Final Submit."), await Ask());
        _flags["FinalSubmissionDone"] = true;
        Assert.Equal((true, null), await Ask());
        _flags["AllParametersSyncedByCo"] = false;
        Assert.StartsWith("The co-assessor C Two has not synced all the parameters", (await Ask()).Reason);

        AssertNotAllotted(await _t.Json("/SA/CloseReadiness", new { saId = Co, zedId = Zed, certificationType = "Silver" }), "SP_SA_APP_INSERT_OPEN_MEETING");
    }

    [Fact]
    public async Task End_assessment_gets_the_old_status_messages()
    {
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver" }),
            "The co-assessor has not done the Final Submit in the app yet. You can close the assessment after the co-assessor's Final Submit.");
        _flags["AllParametersSyncedByCo"] = false;
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver" }),
            "The co-assessor has not synced all the parameters in the app yet. You can close the assessment after the co-assessor's Final Submit.");
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver" }),
            "All Parameters not synced yet for the ZEDID: " + Zed);
        _flags["FinalSubmissionDone"] = true;
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver" }),
            "MSME SA Final Submission done for the ZEDID: " + Zed);
    }

    [Fact]
    public async Task Closing_meeting_refuses_path_traversal()
    {
        _flags["FinalSubmissionDone"] = true;
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", endComment = "closed", assessmentPhotos = new[] { Photo("..\\..\\x", "a") },
        }), "Invalid Data.");
        Assert.Empty(_t.AllFiles());
    }

    // ---------------------------------------------------------------- Basic information

    [Fact]
    public async Task Basic_information_is_saved_with_products_and_raw_materials()
    {
        var e = await _t.Json("/SA/SubmitBasicInformation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            basicInformation = new
            {
                auditsConducted = "Yes", energySources = new[] { "Solar", "Grid" },
                productDetailsList = new[] { new { productName = "Bolt", exported = "No", productPhoto = Photo("pp1"), productDescriptionPhoto = Photo("pd1", isPdf: true) } },
                rawMaterialsList = new[] { new { rawMaterialName = "Steel", rawMaterialPercentage = "80", countryName = "India" } },
            },
        });
        AssertOk(e);
        var args = _t.LastArgs("SP_APP_SA_INSERT_BASIC_INFO");
        Assert.Equal("Solar,Grid", AssessorTestHost.Arg(args, "EnergySources"));
        Assert.Equal(["Bolt", "No", "pp1.jpg", "pd1.pdf"], AssessorTestHost.Tvp(args, "ProductList")!.Rows[0].ItemArray.Select(x => x?.ToString()));
        Assert.Equal("Product Photo", AssessorTestHost.Tvp(args, "ProductPhotos")!.Rows[0]["Name"]);
        Assert.Equal("pdf", AssessorTestHost.Tvp(args, "ProductDescriptionPhotos")!.Rows[0]["PhotoType"]);
        Assert.Equal("Steel", AssessorTestHost.Tvp(args, "RawMaterialList")!.Rows[0]["Name"]);
    }

    [Fact]
    public async Task Basic_information_checks_a_named_assessor_and_keeps_old_texts()
    {
        AssertNotAllotted(await _t.Json("/SA/SubmitBasicInformation", new
        {
            saId = Other, zedId = Zed, certificationType = "Silver", basicInformation = new { energySources = new[] { "x" } },
        }), "SP_APP_SA_INSERT_BASIC_INFO");
        AssertFail(await _t.Json("/SA/SubmitBasicInformation", new { saId = Lead, zedId = Zed, certificationType = "Silver" }), "No data found.");
        // No assessor named (neither saId nor userName): refused, it cannot be checked (H2).
        AssertNoAssessorRefused(await _t.Json("/SA/SubmitBasicInformation", new { zedId = Zed, certificationType = "Silver", basicInformation = new { energySources = new[] { "x" } } }),
            "SP_APP_SA_INSERT_BASIC_INFO");
        AssertOk(await _t.Json("/SA/SubmitBasicInformation", new { userName = Lead, zedId = Zed, certificationType = "Silver", basicInformation = new { energySources = new[] { "x" } } }));
    }

    [Fact]
    public async Task Basic_info_photos_are_stored_as_jpg_or_pdf()
    {
        var e = await _t.Json("/SA/SubmitBasicInfoPhotos", new
        {
            userName = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1"), Photo("b2", isPdf: true) },
        });
        AssertOk(e);
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BasicInfo", "b1.jpg")));
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BasicInfo", "b2.pdf")));
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { userName = Lead, zedId = Zed, certificationType = "Silver" }), "No photos found.");
    }

    [Fact]
    public async Task Basic_info_photos_take_the_assessor_from_saId_as_the_app_sends_it()
    {
        AssertOk(await _t.Json("/SA/SubmitBasicInfoPhotos", new { saId = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1") } }));
        Assert.Equal(AssessorTestHost.Jpeg, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BasicInfo", "b1.jpg")));
    }

    [Fact]
    public async Task Basic_info_photos_naming_no_assessor_or_another_one_are_refused()
    {
        AssertNoAssessorRefused(await _t.Json("/SA/SubmitBasicInfoPhotos", new { zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1") } }),
            "SP_SA_APP_CHECK_STATUS");
        AssertNotAllotted(await _t.Json("/SA/SubmitBasicInfoPhotos", new { saId = Other, userName = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1") } }),
            "SP_SA_APP_CHECK_STATUS");
    }

    [Fact]
    public async Task Uploads_that_are_not_images_or_pdfs_are_refused()
    {
        var html = Convert.ToBase64String("<html><script>alert(1)</script></html>"u8.ToArray());
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { saId = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1", data: html) } }),
            "Invalid Data.");
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b2", isPdf: true, data: AssessorTestHost.JpegBase64) },
        }), "Invalid Data.");
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("ev1", data: html) } }),
            "Invalid Data.");
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task Basic_info_photos_refuse_other_units_and_path_traversal()
    {
        AssertNotAllotted(await _t.Json("/SA/SubmitBasicInfoPhotos", new { userName = Other, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1") } }),
            "SP_SA_APP_CHECK_STATUS");
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { userName = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("..\\..\\b1") } }),
            "Invalid Data.");
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { userName = Lead, zedId = Zed, certificationType = "../../x", photos = new[] { Photo("b1") } }),
            "Invalid Data.");
        Assert.Empty(_t.AllFiles());
    }

    // ---------------------------------------------------------------- Evidences

    [Fact]
    public async Task Evidences_are_stored_in_the_site_tour_folder()
    {
        AssertOk(await _t.Json("/SA/SubmitEvidences", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("ev1") } }));
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "SiteTour", "ev1.jpg")));
        Assert.Equal("Evidences", AssessorTestHost.Arg(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "PhotoType"));
        // Nothing to add: success without a database write, as before.
        _t.Fake.Calls.Clear();
        AssertOk(await _t.Json("/SA/SubmitEvidences", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver" }));
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task Evidences_refuse_a_name_over_100_characters_before_anything_is_stored()
    {
        AssertFail(await _t.Json("/SA/SubmitEvidences", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Named("ev1", "Boiler", "c"), Named("ev2", new string('n', 101), "c") },
        }), EvidenceNames.TooLong);
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));

        AssertOk(await _t.Json("/SA/SubmitEvidences", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Named("ev3", new string('n', 100), "c") },
        }));
        Assert.Equal(new string('n', 100), AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "PhotoList")!.Rows[0]["Name"]);
    }

    [Fact]
    public async Task Evidences_keep_the_old_texts_and_refuse_other_units_and_traversal()
    {
        _flags["FinalSubmissionDone"] = true;
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { userType = 2, saId = Co, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("ev1") } }),
            "MSME SA Final Submit done for the ZEDID: " + Zed);
        // 2026-12-25: also when the co-assessor's request says it is the lead's.
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { userType = 1, saId = Co, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("ev1") } }),
            "MSME SA Final Submit done for the ZEDID: " + Zed);
        AssertNotAllotted(await _t.Json("/SA/SubmitEvidences", new { userType = 1, saId = Other, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("ev1") } }),
            "SP_APP_SA_SAVE_PHOTOS");
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("../../ev1") } }),
            "Invalid Data.");
        Assert.Empty(_t.AllFiles());
    }

    // ---------------------------------------------------------------- Database errors

    [Fact]
    public async Task A_database_error_is_a_status_0_answer_without_its_text()
    {
        _t.Sql.Failing["SP_APP_SA_SAVE_OFI_COMMENTS"] = true;
        var (body, _, status) = await _t.Post("/SA/SubmitOfiComments", new { saId = Lead, zedId = Zed, certificationType = "Silver", parameterCode = "A1" });
        Assert.Equal(200, status);
        AssertFail(body, "An error has occurred, please try again later.");
        Assert.DoesNotContain("stored procedure", body.GetRawText());
    }

    /// <summary>
    /// Production's Admin → Site Tour Sections (2026-12-18): entrance, inward and production in use, ticked for Bronze only; the
    /// other seven switched off.
    /// </summary>
    internal static object[] ProductionSiteTourSetting() =>
    [
        new
        {
            SettingKey = SiteTourSections.Key,
            SettingValue = JsonSerializer.Serialize(
                SiteTourSections.Defaults.Select((s, i) => i < 3 ? s with { Levels = ["Bronze"] } : s with { Active = false }).ToList(),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        },
    ];

    [Theory]
    [InlineData("Silver")]
    [InlineData("Gold")]
    [InlineData("ZEDX")]
    public async Task A_level_without_site_tour_sections_closes_without_a_site_tour(string level)
    {
        // 2026-12-18 (the user): no section ticked for the level = no site tour; the closing meeting needs none.
        _t.Sql.Allot(Zed, level, Lead, Co);
        _t.Fake.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => ProductionSiteTourSetting();
        _flags["FinalSubmissionDone"] = true;
        _tour = [];
        AssertFail(await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = level, siteTourPhotos = new[] { Photo("t1") }, siteTour = new[] { new { photoId = "t1", section = "entrance" } },
        }), SAController.SiteTourNotRequired);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = level, endComment = "closed",
            assessmentPhotos = new[] { Photo("c1", "Closing") }, endParticipants = new[] { new { name = "B", designation = "CEO" } },
        }));
        Assert.Equal("Close Meeting", AssessorTestHost.Arg(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "PhotoType"));
    }

    [Theory]
    [InlineData("Bronze")]
    [InlineData("Silver")]
    [InlineData("Gold")]
    [InlineData("ZEDX")]
    public async Task Every_section_switched_off_closes_without_a_site_tour_and_without_its_tick(string level)
    {
        // 2026-12-30 (rule 62, the user: no site tour section set by the Admin = the closing meeting can be done without it).
        _t.Sql.Allot(Zed, level, Lead, Co);
        var off = JsonSerializer.Serialize(SiteTourSections.Defaults.Select(s => s with { Active = false }), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        _t.Fake.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => [new { SettingKey = SiteTourSections.Key, SettingValue = off }];
        _flags["FinalSubmissionDone"] = true;
        _tour = [];
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = level, endComment = "closed",
            submitChecklist = new[] { "answers", "evidence", "meetings", "coi" },
        }));
        Assert.Equal("Close Meeting", AssessorTestHost.Arg(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "PhotoType"));
    }

    [Fact]
    public async Task With_sections_set_the_site_tour_tick_and_the_minimum_photos_are_needed()
    {
        _t.Sql.Allot(Zed, "Bronze", Lead, Co);
        _t.Fake.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => ProductionSiteTourSetting();
        _flags["FinalSubmissionDone"] = true;
        _tour = FullTour().Take(1 + 2 + 3).ToList();
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Bronze", endComment = "x", submitChecklist = new[] { "answers", "evidence", "meetings", "coi" },
        }), "Please tick the checklist item before you submit.");
        _tour = [];
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Bronze", endComment = "x", submitChecklist = new[] { "answers", "evidence", "photos", "meetings", "coi" },
        }), "Site Tour: \"Unit Entrance & Signage\" needs at least 1 photo (0 uploaded). Please capture and sync them before the closing meeting.");
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
    }

    [Fact]
    public async Task Bronze_still_needs_its_three_production_sections()
    {
        _t.Sql.Allot(Zed, "Bronze", Lead, Co);
        _t.Fake.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => ProductionSiteTourSetting();
        _flags["FinalSubmissionDone"] = true;
        _tour = [new { PhotoId = "a", Name = "1. Unit Entrance & Signage" }];
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Bronze", endComment = "x" }),
            "Site Tour: \"Raw Material Inward & Store\" needs at least 2 photos (0 uploaded). Please capture and sync them before the closing meeting.");
        _tour = FullTour().Take(1 + 2 + 3).ToList();
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { userType = 1, saId = Lead, zedId = Zed, certificationType = "Bronze", endComment = "x" }));
    }

    /// <summary>2026-12-29 (0292): what a phone still holds of a visit the Master Admin reset is never stored in the new one.</summary>
    [Theory]
    [InlineData(Zed + "|0", true)]
    [InlineData(Zed + "|1", false)]
    [InlineData("ZEDMSME000002|0", false)]
    [InlineData(null, false)]
    public async Task Work_from_before_a_reset_is_refused(string? visit, bool refused)
    {
        _t.Sql.Resets[Zed] = 1;
        _flags["OpenMeetingSubmitted"] = true;
        if (visit is not null) _t.Client.DefaultRequestHeaders.Add(SAController.VisitHeader, visit);
        var e = await _t.Json("/SA/SubmitSelfie", new { saId = Lead, zedId = Zed, certificationType = "Silver", selfieImage = Photo("s1", "Selfie") });
        if (refused) AssertFail(e, SAController.WasReset);
        else AssertOk(e);
        Assert.Equal(refused ? 0 : 1, _t.CallsTo("SP_APP_SA_SAVE_PHOTOS").Count());
    }

    /// <summary>2026-12-30 (the user): a picture dated ahead of the server's time is refused before anything is saved; an earlier one is a visit without internet.</summary>
    [Fact]
    public async Task A_picture_dated_ahead_of_the_time_now_is_refused_and_nothing_is_saved()
    {
        object Tour(double minutes) => new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTour = Array.Empty<object>(),
            siteTourPhotos = new[] { Photo("ok"), PhotoTimes.At(minutes) },
        };
        var e = await _t.Json("/SA/SubmitSiteTour", Tour(180));
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.StartsWith("A picture shows ", e.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_APP_SA_SAVE_PHOTOS");
        Assert.False(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "SiteTour", "ok.jpg")));
        AssertOk(await _t.Json("/SA/SubmitSiteTour", Tour(5)));
        AssertOk(await _t.Json("/SA/SubmitSiteTour", Tour(-9 * 60)));
    }
}
