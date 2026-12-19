using System.Net;
using System.Net.Http.Json;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives.Agencies;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-19 (security review M-06, L-07, L-08): an operation admin limited to some agencies (a Master Admin sub-user with
/// ScopeAgencies) reaches only those agencies and their assessors on the detail and change endpoints too, and the punch photo
/// endpoints take only assessors.
/// </summary>
public sealed class OperationAdminAgencyScopeTests : IDisposable
{
    private const string SubPassword = "Sub#Pass123";
    private readonly TestHost _host = new();
    private readonly Dictionary<string, object> _subUsers = new(StringComparer.OrdinalIgnoreCase);

    private static object User(string id, string name, int role, string createdBy) => new
    {
        UserId = id, UserName = name, RoleId = role, IsActive = true, Email = id.ToLowerInvariant() + "@zed.test", MobileNo = "9876543210",
        Address = "Plot 1", Pincode = "110001", CreatedBy = createdBy, CreatedDate = new DateTime(2026, 1, 2),
    };

    private readonly Dictionary<string, object> _users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AGENCYA"] = User("AGENCYA", "Acme Assessors", 2, "MASTER1"),
        ["AGENCYB"] = User("AGENCYB", "Bharat Certifiers", 2, "MASTER1"),
        ["ZEDASA1"] = User("ZEDASA1", "Asha Rao", 3, "AGENCYA"),
        ["ZEDASB1"] = User("ZEDASB1", "Bala Iyer", 3, "AGENCYB"),
    };

    public OperationAdminAgencyScopeTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries["SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId"] =
            args => _subUsers.TryGetValue(FakeSql.Arg(args, "UserId") ?? "", out var row) ? [row] : [];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") switch
        {
            "MASTER1" => FakeSql.Sets([new { UserId = "MASTER1", UserName = "Master One", RoleId = 7, IsActive = true, Email = "master1@zed.test", MobileNo = "9999999999" }]),
            { } id when _users.TryGetValue(id, out var u) => FakeSql.Sets([u], [], [], []),
            _ => FakeSql.Sets([]),
        };
        _host.Sql.Queries[IncentiveAgencies.IdsSql] = _ => [];
        _host.Sql.Queries[AssessorMobileController.AssessorSql] = args =>
            _users.TryGetValue(FakeSql.Arg(args, "UserId") ?? "", out var u) && (int)u.GetType().GetProperty("RoleId")!.GetValue(u)! == 3 ? [1] : [0];
        _host.Sql.Queries[AssessorMobileController.CreatedBySql] = args =>
            _users.TryGetValue(FakeSql.Arg(args, "UserId") ?? "", out var u) ? [(string?)u.GetType().GetProperty("CreatedBy")!.GetValue(u)] : [];
        _subUsers["OPSA"] = new
        {
            UserId = "OPSA", OwnerUserId = "MASTER1", OwnerRoleId = 7, UserName = "Ravi OPSA", Email = "ravi@zed.test", MobileNo = (string?)null,
            Permissions = "users", IsActive = true, PasswordHash = PasswordStore.Hash(SubPassword), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "MASTER1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = "AGENCYA", ScopeSector = (string?)null, ScopeLevels = (string?)null,
        };
    }

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> OperationAdminAsync()
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "OPSA", password = SubPassword })).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task Agencies_and_assessors_outside_the_scope_are_not_found()
    {
        var ops = await OperationAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await ops.GetAsync("/api/staff/users/agencies/AGENCYA")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ops.GetAsync("/api/staff/users/agencies/AGENCYB")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ops.GetAsync("/api/staff/users/agencies/AGENCYB/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ops.PostAsJsonAsync("/api/staff/users/agencies/AGENCYB/mobile", new { mobileNo = "9123456780" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ops.GetAsync("/api/staff/users/assessors/ZEDASB1/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ops.PostAsJsonAsync("/api/staff/users/assessors/ZEDASB1/mobile", new { mobileNo = "9123456780" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ops.GetAsync("/api/staff/users/assessors/ZEDASA1/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ops.GetAsync("/api/staff/face-photos/ZEDASB1/info")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ops.GetAsync("/api/staff/face-photos/ZEDASA1/info")).StatusCode);
    }

    [Fact]
    public async Task The_punch_photo_is_only_an_assessors()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        // An agency (or any other account id) has no punch photo to set.
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/face-photos/AGENCYA/info")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/face-photos/MASTER1/info")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/face-photos/ZEDASB1/info")).StatusCode);
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/face-photos/AGENCYB/info")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/staff/face-photos/ZEDASB1/info")).StatusCode);
    }
}
