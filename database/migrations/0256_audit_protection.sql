-- 0256_audit_protection.sql  (all three databases)
-- 2026-12-19 (security audit M-15, L-18, L-19).
--   1. dbo.V4SettingsHistory + trigger dbo.TR_V4Settings_History: every insert, change and delete of a dbo.V4Settings row
--      (the Admin's settings: payment gateway, captcha, TAT, ...) keeps who (UpdatedBy and the database login), when, the
--      old and the new value. Values of keys that hold secrets (names with Key, Secret, Password, Pwd, Token, Salt,
--      Credential, AccessCode) are not copied: only "changed" is kept (ValueHidden = 1). A new table and not columns on a
--      legacy table: V4Settings keeps one row per key and has no legacy counterpart; the history needs many rows per key.
--   2. dbo.SP_V4_PROTECT_AUDIT_TABLES (run here and by database\security\01_v4_logins_and_roles.sql after it creates the
--      roles), for the V4 roles zed_v4_app and zed_v4_jobs when they exist (production; not on a developer machine):
--        * DENY DELETE on the audit tables (V4LoginEvents, UserBlockHistory, V4MsmeEditHistory, MsmeHistory,
--          AgencyAllotmentHistory, V4SettingsHistory) and DENY UPDATE on their columns, except the columns V4 itself
--          updates: MsmeHistory.Descrip and StatusType (case history edits, sub-user name), AgencyAllotmentHistory.MailPending
--          (allotment mails), UserBlockHistory.BlockPeriod (block expiry sweep). INSERT stays. The legacy procedures that
--          update or delete MsmeHistory rows (NC step back, resets) keep working: inside a procedure, ownership chaining
--          skips these checks; none of them does it through dynamic SQL or from another database (checked 2026-12-19).
--        * L-19: zed_v4_jobs gets zed_v4_app's rights itself (same role memberships and grants) and leaves zed_v4_app;
--          then DENY EXECUTE on dbo.SP_V4_INDEX_MAINTENANCE (EXECUTE AS OWNER) to zed_v4_app only: the portals and the
--          mobile hosts can no longer start full rebuilds, Zed.Jobs still runs it on Sundays.
--   3. L-18 (consultancy): dbo.SP_CONSULTANCY_UPDATE_COLUMN_VALUE (update any column of any table; the old consultancy
--      site's milestone review page, never called by V4) is dropped. Undo: its text is in database\schema\02_ZED_CONSULTANT.sql
--      and migration 0169.
-- Undo of 2: REVOKE the DENYs (REVOKE DELETE ON dbo.MsmeHistory FROM zed_v4_app; ...). Re-runnable: everything checks first.
SET NOCOUNT ON;
IF DB_NAME() NOT LIKE N'%ZEDCS[_]V2[_]LIVE' AND DB_NAME() NOT LIKE N'%ZED[_]CONSULTANT' AND DB_NAME() NOT LIKE N'%ZED[_]SURVEILLANCE'
    THROW 50256, '0256 runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE only.', 1;

IF OBJECT_ID(N'dbo.V4SettingsHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.V4SettingsHistory
    (
        Id          bigint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_V4SettingsHistory PRIMARY KEY,
        At          datetime2(3)   NOT NULL CONSTRAINT DF_V4SettingsHistory_At DEFAULT SYSDATETIME(),
        SettingKey  varchar(100)   NOT NULL,
        Action      char(1)        NOT NULL CONSTRAINT CK_V4SettingsHistory_Action CHECK (Action IN ('I', 'U', 'D')),
        OldValue    nvarchar(max)  NULL,
        NewValue    nvarchar(max)  NULL,
        ValueHidden bit            NOT NULL,
        UpdatedBy   varchar(50)    NULL,     -- V4Settings.UpdatedBy after the change (the Admin's UserId; NULL for a delete)
        LoginName   nvarchar(128)  NOT NULL CONSTRAINT DF_V4SettingsHistory_LoginName DEFAULT ORIGINAL_LOGIN()
    );
    CREATE INDEX IX_V4SettingsHistory_SettingKey ON dbo.V4SettingsHistory (SettingKey, At);
    PRINT '0256: dbo.V4SettingsHistory created.';
END
GO
CREATE OR ALTER TRIGGER dbo.TR_V4Settings_History ON dbo.V4Settings
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    -- V4 0256: settings history (security audit M-15). Values of secret keys are never copied.
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted) RETURN;
    INSERT dbo.V4SettingsHistory (SettingKey, Action, OldValue, NewValue, ValueHidden, UpdatedBy)
    SELECT x.SettingKey, x.Action,
           CASE WHEN x.Hidden = 1 THEN NULL ELSE x.OldValue END,
           CASE WHEN x.Hidden = 1 THEN NULL ELSE x.NewValue END,
           x.Hidden, x.UpdatedBy
    FROM (
        SELECT COALESCE(i.SettingKey, d.SettingKey) AS SettingKey,
               CASE WHEN d.SettingKey IS NULL THEN 'I' WHEN i.SettingKey IS NULL THEN 'D' ELSE 'U' END AS Action,
               d.SettingValue AS OldValue, i.SettingValue AS NewValue, i.UpdatedBy,
               CASE WHEN COALESCE(i.SettingKey, d.SettingKey) LIKE '%Key%' OR COALESCE(i.SettingKey, d.SettingKey) LIKE '%Secret%'
                      OR COALESCE(i.SettingKey, d.SettingKey) LIKE '%Password%' OR COALESCE(i.SettingKey, d.SettingKey) LIKE '%Pwd%'
                      OR COALESCE(i.SettingKey, d.SettingKey) LIKE '%Token%' OR COALESCE(i.SettingKey, d.SettingKey) LIKE '%Salt%'
                      OR COALESCE(i.SettingKey, d.SettingKey) LIKE '%Credential%' OR COALESCE(i.SettingKey, d.SettingKey) LIKE '%AccessCode%'
                    THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS Hidden
        FROM inserted i FULL OUTER JOIN deleted d ON d.SettingKey = i.SettingKey
    ) x
    -- an update that leaves the value as it was (a save of the whole page) is not history
    WHERE x.Action <> 'U' OR EXISTS (SELECT x.OldValue EXCEPT SELECT x.NewValue);
END
GO
CREATE OR ALTER PROCEDURE dbo.SP_V4_PROTECT_AUDIT_TABLES
AS
BEGIN
    -- V4 0256 (security audit M-15, L-19): run by migration 0256 and by database\security\01_v4_logins_and_roles.sql.
    SET NOCOUNT ON;
    IF DATABASE_PRINCIPAL_ID(N'zed_v4_app') IS NULL
    BEGIN
        PRINT '0256: no zed_v4_app role in ' + DB_NAME() + ' (developer machine); audit tables not restricted.';
        RETURN;
    END
    DECLARE @sql nvarchar(max) = N'', @steps int = 0;
    DECLARE @app int = DATABASE_PRINCIPAL_ID(N'zed_v4_app'), @jobs int = DATABASE_PRINCIPAL_ID(N'zed_v4_jobs');

    -- L-19: zed_v4_jobs gets zed_v4_app's role memberships and grants, then leaves zed_v4_app.
    IF @jobs IS NOT NULL AND EXISTS (SELECT 1 FROM sys.database_role_members WHERE role_principal_id = @app AND member_principal_id = @jobs)
    BEGIN
        SELECT @sql += N'ALTER ROLE ' + QUOTENAME(r.name) + N' ADD MEMBER [zed_v4_jobs];' + NCHAR(10)
        FROM sys.database_role_members rm JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
        WHERE rm.member_principal_id = @app
          AND NOT EXISTS (SELECT 1 FROM sys.database_role_members x WHERE x.role_principal_id = rm.role_principal_id AND x.member_principal_id = @jobs);
        SELECT @sql += N'GRANT ' + p.permission_name + N' ON '
            + CASE p.class WHEN 0 THEN N'DATABASE::' + QUOTENAME(DB_NAME())
                           WHEN 3 THEN N'SCHEMA::' + QUOTENAME(SCHEMA_NAME(p.major_id))
                           ELSE QUOTENAME(OBJECT_SCHEMA_NAME(p.major_id)) + N'.' + QUOTENAME(OBJECT_NAME(p.major_id))
                                + CASE WHEN p.minor_id > 0 THEN N' (' + QUOTENAME(COL_NAME(p.major_id, p.minor_id)) + N')' ELSE N'' END END
            + N' TO [zed_v4_jobs];' + NCHAR(10)
        FROM sys.database_permissions p
        WHERE p.grantee_principal_id = @app AND p.state IN ('G', 'W') AND p.class IN (0, 1, 3) AND p.permission_name <> N'CONNECT'
          AND NOT EXISTS (SELECT 1 FROM sys.database_permissions x WHERE x.grantee_principal_id = @jobs AND x.state IN ('G', 'W')
                          AND x.class = p.class AND x.major_id = p.major_id AND x.minor_id = p.minor_id AND x.permission_name = p.permission_name);
        SET @sql += N'ALTER ROLE [zed_v4_app] DROP MEMBER [zed_v4_jobs];' + NCHAR(10);
        PRINT '0256: zed_v4_jobs gets its own rights and leaves zed_v4_app:' + NCHAR(10) + @sql;
        EXEC sys.sp_executesql @sql;
        SET @steps += 1;
    END

    -- M-15: no DELETE, and UPDATE only on the columns V4 updates, for both roles.
    DECLARE @Audit TABLE (TableName sysname);
    INSERT @Audit VALUES (N'V4LoginEvents'), (N'UserBlockHistory'), (N'V4MsmeEditHistory'), (N'MsmeHistory'), (N'AgencyAllotmentHistory'), (N'V4SettingsHistory');
    DECLARE @Allowed TABLE (TableName sysname, ColumnName sysname);
    INSERT @Allowed VALUES (N'MsmeHistory', N'Descrip'), (N'MsmeHistory', N'StatusType'), (N'AgencyAllotmentHistory', N'MailPending'), (N'UserBlockHistory', N'BlockPeriod');
    DECLARE @Roles TABLE (RoleId int, RoleName sysname);
    INSERT @Roles SELECT @app, N'zed_v4_app';
    IF @jobs IS NOT NULL INSERT @Roles SELECT @jobs, N'zed_v4_jobs';

    SET @sql = N'';
    -- DENY DELETE on each table
    SELECT @sql += N'DENY DELETE ON [dbo].' + QUOTENAME(a.TableName) + N' TO ' + QUOTENAME(r.RoleName) + N';' + NCHAR(10)
    FROM @Audit a CROSS JOIN @Roles r
    WHERE OBJECT_ID(N'dbo.' + a.TableName, N'U') IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM sys.database_permissions p WHERE p.grantee_principal_id = r.RoleId AND p.state = 'D' AND p.class = 1
                      AND p.major_id = OBJECT_ID(N'dbo.' + a.TableName) AND p.minor_id = 0 AND p.permission_name = N'DELETE');
    -- DENY UPDATE on each column but the allowed ones (a column added later is denied at the next run)
    SELECT @sql += N'DENY UPDATE ON [dbo].' + QUOTENAME(a.TableName) + N' (' + QUOTENAME(c.name) + N') TO ' + QUOTENAME(r.RoleName) + N';' + NCHAR(10)
    FROM @Audit a CROSS JOIN @Roles r
    JOIN sys.columns c ON c.object_id = OBJECT_ID(N'dbo.' + a.TableName, N'U')
    WHERE c.is_computed = 0
      AND NOT EXISTS (SELECT 1 FROM @Allowed x WHERE x.TableName = a.TableName AND x.ColumnName = c.name)
      AND NOT EXISTS (SELECT 1 FROM sys.database_permissions p WHERE p.grantee_principal_id = r.RoleId AND p.state = 'D' AND p.class = 1
                      AND p.major_id = c.object_id AND p.permission_name = N'UPDATE' AND p.minor_id IN (0, c.column_id));
    -- L-19: only Zed.Jobs runs the index maintenance
    IF OBJECT_ID(N'dbo.SP_V4_INDEX_MAINTENANCE', N'P') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM sys.database_permissions p WHERE p.grantee_principal_id = @app AND p.state = 'D' AND p.class = 1
                       AND p.major_id = OBJECT_ID(N'dbo.SP_V4_INDEX_MAINTENANCE') AND p.permission_name = N'EXECUTE')
       AND (@jobs IS NULL OR NOT EXISTS (SELECT 1 FROM sys.database_role_members WHERE role_principal_id = @app AND member_principal_id = @jobs))
        SET @sql += N'DENY EXECUTE ON [dbo].[SP_V4_INDEX_MAINTENANCE] TO [zed_v4_app];' + NCHAR(10);
    IF @sql <> N''
    BEGIN
        PRINT '0256: ' + DB_NAME() + ':' + NCHAR(10) + @sql;
        EXEC sys.sp_executesql @sql;
        SET @steps += 1;
    END
    IF @steps = 0 PRINT '0256: ' + DB_NAME() + ': audit tables already protected; nothing to change.';
END
GO
EXEC dbo.SP_V4_PROTECT_AUDIT_TABLES;
GO
-- L-18
IF OBJECT_ID(N'dbo.SP_CONSULTANCY_UPDATE_COLUMN_VALUE', N'P') IS NOT NULL
BEGIN
    DROP PROCEDURE dbo.SP_CONSULTANCY_UPDATE_COLUMN_VALUE;
    PRINT '0256: dbo.SP_CONSULTANCY_UPDATE_COLUMN_VALUE dropped (security audit L-18).';
END
GO
