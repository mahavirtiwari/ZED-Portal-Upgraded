using System.Data.Common;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Mis;
using Zed.Portal.Features.Staff.PasswordReset;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-13 (whole-codebase code review): the remaining findings fixed after the first ten.</summary>
public sealed class ReviewFixesTests
{
    private sealed class ReadFailure() : DbException("timeout");

    private static ZedUser User(int role, bool sub = false) =>
        new("U1", "U", role, null, null, null, null, SubRoles: [], ActingUserId: sub ? "SUB1" : null);

    [Fact]
    public async Task A_month_whose_snapshots_cannot_be_read_is_not_written()
    {
        var sql = new FakeSql();
        sql.Queries[MisStore.SnapshotsSql] = _ => throw new ReadFailure();
        var month = new DateTime(2026, 11, 1);
        Assert.Equal(MisWrites.NotCheckedProblem, await MisWrites.FrozenProblemAsync(sql, month, NullLogger.Instance, default));
        // The link page shows such a month read-only; the reads that only display keep "nothing frozen".
        Assert.True(await MisWrites.FrozenAsync(sql, month, NullLogger.Instance, default));
        Assert.Empty(await MisStore.SnapshotsAsync(sql, NullLogger.Instance, default));

        sql.Queries[MisStore.SnapshotsSql] = _ => [new { SnapshotId = 3, MonthStart = month, FrozenOn = month, FrozenBy = "ADMIN1", MailedOn = (DateTime?)null }];
        Assert.Equal(MisWrites.FrozenProblem, await MisWrites.FrozenProblemAsync(sql, month, NullLogger.Instance, default));
        Assert.Null(await MisWrites.FrozenProblemAsync(sql, month.AddMonths(1), NullLogger.Instance, default));
    }

    [Fact]
    public async Task Only_the_owner_roles_get_My_Targets_at_sign_in()
    {
        var sql = new FakeSql();
        sql.Queries[MisAccess.OwnerSql] = _ => [new MisAccess.OwnerIdRow { OwnerId = 4 }];
        foreach (var role in new[] { UserRole.Admin, UserRole.StateCoordinator, UserRole.MasterAdmin, UserRole.Ministry, UserRole.SuperAdmin })
            Assert.Equal([MisAccess.OwnerSubRole], await MisAccess.SubRolesAsync(sql, PortalSystem.Main, "U1", (int)role, false, NullLogger.Instance, default));
        // Approved 2026-12-12: no MIS for agencies and their people, even when named as an owner.
        foreach (var role in new[] { UserRole.Agency, UserRole.DesktopAssessor })
            Assert.Empty(await MisAccess.SubRolesAsync(sql, PortalSystem.Main, "U1", (int)role, false, NullLogger.Instance, default));
    }

    [Fact]
    public void An_operation_admin_cannot_send_a_reset_link_to_the_admin_accounts()
    {
        var o = new StaffPasswordResetOptions { ExcludedRoles = "7,10" };
        var master = User((int)UserRole.MasterAdmin);
        var operationAdmin = User((int)UserRole.MasterAdmin, sub: true);
        Assert.True(StaffPasswordResets.MaySendTo(o, (int)UserRole.MasterAdmin, master));
        Assert.True(StaffPasswordResets.MaySendTo(o, (int)UserRole.Agency, master));
        Assert.True(StaffPasswordResets.MaySendTo(o, (int)UserRole.Agency, operationAdmin));
        foreach (var role in new[] { UserRole.Admin, UserRole.MasterAdmin, UserRole.SuperAdmin })
            Assert.False(StaffPasswordResets.MaySendTo(o, (int)role, operationAdmin));
        // Without the excluded roles set, a Master Admin's Operation Admin still cannot reach them.
        Assert.False(StaffPasswordResets.MaySendTo(new StaffPasswordResetOptions(), (int)UserRole.MasterAdmin, operationAdmin));
    }
}
