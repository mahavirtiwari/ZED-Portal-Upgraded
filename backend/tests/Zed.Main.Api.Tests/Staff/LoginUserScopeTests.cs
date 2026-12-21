using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-21 (the user: a Services-only Master Admin saw Manufacturing agencies and their counts; "If it is service sector, only
/// show service sector number"): which agencies and people a scoped login sees and manages (<see cref="LoginUserScope"/>), the
/// scope sent to the counts (<see cref="UserLevelCounts.Parameters"/>), and (option B) when its Block stops only its sector
/// (<see cref="AgencySectorStops"/>).
/// </summary>
public sealed class LoginUserScopeTests
{
    private static readonly Dictionary<string, string> Sectors = new()
    {
        ["MFG"] = "Manufacturing", ["SVC"] = "Services", ["BOTH"] = "Both", ["NONE"] = "None",
    };

    private static LoginScope Services() => new("Services", [], []);

    [Fact]
    public void A_services_login_sees_services_both_and_unset_agencies_only()
    {
        var scope = LoginUserScope.Of(Services(), Sectors);
        Assert.False(scope.AllowsAgency("MFG"));
        Assert.False(scope.AllowsAgency("NONE"));
        Assert.True(scope.AllowsAgency("SVC"));
        Assert.True(scope.AllowsAgency("BOTH"));
        Assert.True(scope.AllowsAgency("UNSET"));
    }

    [Fact]
    public void An_unscoped_login_sees_every_agency()
    {
        var scope = LoginUserScope.Of(LoginScope.None, Sectors);
        Assert.All(new[] { "MFG", "SVC", "BOTH", "NONE", "UNSET" }, id => Assert.True(scope.AllowsAgency(id)));
        Assert.Null(scope.StopSectorOf("BOTH"));
        Assert.Null(scope.PeopleOf("BOTH"));
    }

    [Fact]
    public void A_state_login_sees_agencies_with_one_of_its_states_or_no_states()
    {
        var login = new LoginScope(null, [], ["9"]);
        var states = new Dictionary<string, List<string>> { ["UP"] = ["Uttar Pradesh", "Bihar"], ["AP"] = ["ANDHRA PRADESH"] };
        var scope = LoginUserScope.Of(login, agencyStates: states);
        Assert.True(scope.AllowsAgency("UP"));
        Assert.False(scope.AllowsAgency("AP"));
        Assert.True(scope.AllowsAgency("ANYWHERE"));
    }

    [Fact]
    public void People_follow_their_agency_and_their_own_sector()
    {
        var people = new[]
        {
            new LoginUserScope.PersonRow { UserId = "A1", CreatedBy = "BOTH", SectorActivity = "Services" },
            new LoginUserScope.PersonRow { UserId = "A2", CreatedBy = "BOTH", SectorActivity = "Manufacturing" },
            new LoginUserScope.PersonRow { UserId = "A3", CreatedBy = "MFG", SectorActivity = "Both" },
        };
        var scope = LoginUserScope.Of(Services(), Sectors, people: people);
        Assert.True(scope.AllowsPerson("A1", "BOTH"));
        Assert.False(scope.AllowsPerson("A2", "BOTH"));
        Assert.False(scope.AllowsPerson("A3", "MFG"));
        Assert.Equal(1, scope.PeopleOf("BOTH"));
    }

    [Fact]
    public void A_single_sector_login_only_stops_its_sector_even_for_an_agency_of_its_own_sector()
    {
        // 2026-12-21 (the user: "Block only service cases"): never a block of the agency's login.
        var scope = LoginUserScope.Of(Services(), Sectors);
        Assert.Equal("Services", scope.StopSectorOf("BOTH"));
        Assert.Equal("Services", scope.StopSectorOf("UNSET"));
        Assert.Equal("Services", scope.StopSectorOf("SVC"));
        Assert.Null(LoginUserScope.Of(LoginScope.None, Sectors).StopSectorOf("SVC"));
    }

    [Fact]
    public void An_unblock_resumes_the_logins_own_sector_or_the_one_asked_by_a_login_covering_both()
    {
        var services = LoginUserScope.Of(Services(), Sectors);
        Assert.Equal(("Services", (string?)null), AgencySectorStops.ResumeOf(services, "BOTH", null));
        Assert.NotNull(AgencySectorStops.ResumeOf(services, "BOTH", "Manufacturing").Error);
        Assert.NotNull(AgencySectorStops.ResumeOf(services, "BOTH", "Retail").Error);
        // Its sector stopped: resumed; not stopped (a login blocked before 2026-12-21): an unblock of the login, as before.
        var stopped = new List<AgencySectorStops.Stop> { new("Services", null, null, "r") };
        Assert.Equal(("Services", (string?)null), AgencySectorStops.ResumeOf(services, "SVC", null, stopped));
        Assert.Equal(((string?)null, (string?)null), AgencySectorStops.ResumeOf(services, "SVC", null, []));

        var both = LoginUserScope.Of(LoginScope.None, Sectors);
        Assert.Equal(("Manufacturing", (string?)null), AgencySectorStops.ResumeOf(both, "BOTH", "manufacturing"));
        Assert.Equal(((string?)null, (string?)null), AgencySectorStops.ResumeOf(both, "BOTH", null));
    }

    [Fact]
    public void A_login_resumes_only_the_stops_of_the_sectors_it_covers()
    {
        var stops = new List<AgencySectorStops.Stop> { new("Manufacturing", null, null, "r"), new("Services", null, null, "r") };
        Assert.Equal(["Services"], AgencySectorStops.Resumable(stops, LoginUserScope.Of(Services(), Sectors)));
        Assert.Equal(["Manufacturing", "Services"], AgencySectorStops.Resumable(stops, LoginUserScope.Of(LoginScope.None, Sectors)));
    }

    [Fact]
    public void The_counts_get_the_logins_sector_states_and_agencies_as_parameters()
    {
        var unscoped = UserLevelCounts.Parameters(null);
        Assert.Equal(0, unscoped.Scoped);
        Assert.Null(unscoped.Sector.Value);

        var login = new LoginScope("Services", [], ["9", "x"]) { Agencies = [" ZEDAA0081 "] };
        var args = UserLevelCounts.Parameters("ZEDAA0081", login);
        Assert.Equal(1, args.Scoped);
        Assert.Equal(1, args.StatesLimited);
        Assert.Equal([9, -1], args.StateCodes);
        Assert.Equal(["UTTAR PRADESH"], args.StateNames);
        Assert.Equal("Services", args.Sector.Value);
        Assert.Equal(1, args.AgenciesLimited);
        Assert.Equal(["ZEDAA0081"], args.Agencies);
        Assert.Contains("@Sector IS NULL", UserLevelCounts.AgencySql);
        Assert.Contains("@Sector IS NULL", UserLevelCounts.AssessorSql);
        Assert.Contains("@Sector IS NULL", UserLevelCounts.MilestoneSql);
    }

    [Fact]
    public void A_level_limited_login_counts_its_levels_only()
    {
        var rows = new List<UserLevelCounts.Row>
        {
            new() { UserId = "A", Code = "Bronze", Allotted = 2 },
            new() { UserId = "A", Code = "Gold", Allotted = 5 },
        };
        var counts = new UserLevelCounts.Counts(rows, new LoginScope(null, ["Bronze"], []));
        var of = counts.Of("A");
        Assert.Equal(2, of.Sum(c => c.Allotted));
        Assert.DoesNotContain(of, c => c.Code == "Gold");
    }
}
