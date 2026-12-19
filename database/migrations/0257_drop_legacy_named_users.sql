-- 0257_drop_legacy_named_users.sql  (ZEDCS_V2_LIVE, ZED_CONSULTANT, ZED_SURVEILLANCE)
-- 2026-12-19 (security audit L-20): the old system's named database users (suraj_ro and swamy are db_owner; GeoReportUser,
-- ro_qci and Ro_User1 read everything) came with the restored databases and are re-created WITHOUT LOGIN by
-- database\schema. Unused, but mapping one to a login (database\security\02_orphaned_users.sql) would give a person
-- db_owner again. This drops each of them that no login uses: a user created WITHOUT LOGIN, or one whose SID matches no
-- login on this server (orphaned after the restore). A user mapped to a login is kept and reported (decide with its
-- owner, never make it db_owner again); one that owns a schema or an object is kept and reported too.
-- Undo: CREATE USER [<name>] WITHOUT LOGIN WITH DEFAULT_SCHEMA = [dbo]; (database\schema\0[1-3]_*.sql, with its roles).
-- Re-runnable: a dropped user is not found again.
SET NOCOUNT ON;
IF DB_NAME() NOT LIKE N'%ZEDCS[_]V2[_]LIVE' AND DB_NAME() NOT LIKE N'%ZED[_]CONSULTANT' AND DB_NAME() NOT LIKE N'%ZED[_]SURVEILLANCE'
    THROW 50257, '0257 runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE only.', 1;

DECLARE @Names TABLE (Name sysname);
INSERT @Names VALUES (N'suraj_ro'), (N'swamy'), (N'GeoReportUser'), (N'ro_qci'), (N'Ro_User1');
DECLARE @name sysname, @why nvarchar(200), @sql nvarchar(400);
DECLARE users CURSOR LOCAL FAST_FORWARD FOR
    SELECT dp.name,
           CASE WHEN SUSER_SNAME(dp.sid) IS NOT NULL THEN N'mapped to login ' + SUSER_SNAME(dp.sid)
                WHEN EXISTS (SELECT 1 FROM sys.schemas s WHERE s.principal_id = dp.principal_id) THEN N'owns a schema'
                WHEN EXISTS (SELECT 1 FROM sys.objects o WHERE o.principal_id = dp.principal_id) THEN N'owns an object'
                WHEN EXISTS (SELECT 1 FROM sys.database_principals r WHERE r.owning_principal_id = dp.principal_id) THEN N'owns a role' END
    FROM sys.database_principals dp JOIN @Names n ON n.Name = dp.name
    WHERE dp.type IN ('S', 'U', 'G', 'E', 'X') AND dp.principal_id > 4;
OPEN users; FETCH NEXT FROM users INTO @name, @why;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF @why IS NULL
    BEGIN
        SET @sql = N'DROP USER ' + QUOTENAME(@name) + N';';
        EXEC sys.sp_executesql @sql;
        PRINT '0257: ' + DB_NAME() + ': legacy user ' + @name + ' dropped (no login).';
    END
    ELSE
        PRINT '0257: WARNING: ' + DB_NAME() + ': legacy user ' + @name + ' kept (' + @why + '): '
            + CASE WHEN IS_ROLEMEMBER(N'db_owner', @name) = 1 THEN 'it is db_owner; ' ELSE '' END
            + 'drop it or take its roles away by hand (docs/SECURITY-STEPS.md L-20).';
    FETCH NEXT FROM users INTO @name, @why;
END
CLOSE users; DEALLOCATE users;
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE major_id = OBJECT_ID(N'dbo.Users') AND minor_id = 0 AND name = N'V4_0257_LegacyUsers')
    EXEC sys.sp_addextendedproperty @name = N'V4_0257_LegacyUsers', @value = N'legacy named users without a login dropped by migration 0257', @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'Users';
GO
