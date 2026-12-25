using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-25 (own dashboards): the agencies a Master Admin created and their applications, for the tests of its dashboards.</summary>
internal static class OwnAgencies
{
    /// <param name="cases">"ZEDID" or "ZEDID|Level" of the applications its agencies have.</param>
    public static void Are(TestHost host, string owner, string[] agencies, params string[] cases) => Are(host.Sql, owner, agencies, cases);

    public static void Are(FakeSql sql, string owner, string[] agencies, params string[] cases)
    {
        sql.Queries[DashboardReach.MainAgenciesSql] = sql.Queries[DashboardReach.AgenciesSql] = _ =>
            agencies.Select(a => (object)new { UserId = a, CreatedBy = owner, IsActive = true, Incentive = false })
                .Append(new { UserId = "OTHERAGY", CreatedBy = "OTHERADM", IsActive = true, Incentive = false }).ToArray();
        sql.Queries[ScopedUnits.OwnAgencyUnitsSql] = _ =>
            cases.Select(c => (object)new { ZedId = c.Split('|')[0], Certification = c.Contains('|') ? c.Split('|')[1] : null }).ToArray();
        // The agencies and their people, by user ID.
        sql.Queries[LoginUserScope.EveryoneSql] = _ =>
            agencies.Select(a => (object)new { UserId = a, RoleId = 2, CreatedBy = owner, SectorActivity = (string?)null })
                .Concat(People.Select(p => (object)new { UserId = p, RoleId = 3, CreatedBy = agencies[0], SectorActivity = (string?)null })).ToArray();
    }

    /// <summary>The assessors the tests' fixtures use, of the owner's first agency.</summary>
    private static readonly string[] People = ["AS1", "ASSESSOR1"];
}
