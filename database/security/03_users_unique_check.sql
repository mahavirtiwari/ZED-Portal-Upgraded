-- Security audit M-17: dbo.Users.UserId has no unique constraint and RoleId no foreign key, so a create path that skips
-- its own existence check could add a second row with the same UserId (sign-in picks "active first, newest Id", so such a
-- row could shadow the real account). READ ONLY: this script changes nothing.
--
-- Run in SSMS on the server, in any database. For ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE (@DatabasePrefix) it
-- lists:
--   1. every UserId with more than one row (all rows of it: Id, role, active, created), and how many are active;
--   2. every Users row whose RoleId has no dbo.Roles row;
--   3. the statements that would add the constraints, for when 1 and 2 are empty (or settled with the account owners):
--        CREATE UNIQUE INDEX UX_Users_UserId_Active ON dbo.Users (UserId) WHERE IsActive = 1;   -- one active row per id
--        CREATE UNIQUE INDEX UX_Users_UserId ON dbo.Users (UserId);                           -- when no duplicates at all
--        ALTER TABLE dbo.Users WITH CHECK ADD CONSTRAINT FK_Users_Roles FOREIGN KEY (RoleId) REFERENCES dbo.Roles (RoleId);
--      They are printed, not run: a duplicate decides which row is the real account, with its owner (docs/SECURITY-STEPS.md
--      M-17). The FK needs a unique key on Roles.RoleId (printed too when missing).
SET NOCOUNT ON;
DECLARE @DatabasePrefix sysname = N'ZEDV4_';

IF @DatabasePrefix LIKE N'%[^A-Za-z0-9_]%' OR LEN(@DatabasePrefix) > 20 THROW 50330, '@DatabasePrefix: letters, digits and _ only (at most 20).', 1;
IF OBJECT_ID('tempdb..#Dup') IS NOT NULL DROP TABLE #Dup;
IF OBJECT_ID('tempdb..#Orphan') IS NOT NULL DROP TABLE #Orphan;
IF OBJECT_ID('tempdb..#State') IS NOT NULL DROP TABLE #State;
CREATE TABLE #Dup (Db sysname, UserId varchar(100), Id int, RoleId int NULL, IsActive bit NULL, CreatedDate datetime NULL, Rows int, ActiveRows int);
CREATE TABLE #Orphan (Db sysname, Id int, UserId varchar(100), RoleId int NULL);
CREATE TABLE #State (Db sysname, HasUnique bit, HasActiveUnique bit, HasFk bit, RolesKeyed bit);
DECLARE @Dbs TABLE (Seq int IDENTITY, Db sysname);
INSERT @Dbs (Db) VALUES (@DatabasePrefix + N'ZEDCS_V2_LIVE'), (@DatabasePrefix + N'ZED_CONSULTANT'), (@DatabasePrefix + N'ZED_SURVEILLANCE');
DECLARE @db sysname, @exec nvarchar(300), @seq int = 0;
WHILE 1 = 1
BEGIN
    SELECT TOP (1) @seq = Seq, @db = Db FROM @Dbs WHERE Seq > @seq ORDER BY Seq;
    IF @@ROWCOUNT = 0 BREAK;
    IF DB_ID(@db) IS NULL BEGIN PRINT 'WARNING: ' + @db + ' not found; skipped.'; CONTINUE; END
    SET @exec = QUOTENAME(@db) + N'.sys.sp_executesql';
    EXEC @exec N'
        INSERT #Dup (Db, UserId, Id, RoleId, IsActive, CreatedDate, Rows, ActiveRows)
        SELECT DB_NAME(), u.UserId, u.Id, u.RoleId, u.IsActive, u.CreatedDate, d.Rows, d.ActiveRows
        FROM dbo.Users u
        JOIN (SELECT UserId, COUNT(*) AS Rows, SUM(CASE WHEN IsActive = 1 THEN 1 ELSE 0 END) AS ActiveRows
              FROM dbo.Users GROUP BY UserId HAVING COUNT(*) > 1) d ON d.UserId = u.UserId;
        IF OBJECT_ID(N''dbo.Roles'', N''U'') IS NOT NULL
            INSERT #Orphan (Db, Id, UserId, RoleId)
            SELECT DB_NAME(), u.Id, u.UserId, u.RoleId FROM dbo.Users u
            WHERE u.RoleId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.Roles r WHERE r.RoleId = u.RoleId);
        INSERT #State (Db, HasUnique, HasActiveUnique, HasFk, RolesKeyed)
        SELECT DB_NAME(),
            CASE WHEN EXISTS (SELECT 1 FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                              WHERE i.object_id = OBJECT_ID(N''dbo.Users'') AND i.is_unique = 1 AND i.has_filter = 0
                                AND COL_NAME(ic.object_id, ic.column_id) = N''UserId''
                                AND (SELECT COUNT(*) FROM sys.index_columns x WHERE x.object_id = i.object_id AND x.index_id = i.index_id AND x.is_included_column = 0) = 1)
                 THEN 1 ELSE 0 END,
            CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.Users'') AND name = N''UX_Users_UserId_Active'') THEN 1 ELSE 0 END,
            CASE WHEN EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.Users'') AND referenced_object_id = OBJECT_ID(N''dbo.Roles'')) THEN 1 ELSE 0 END,
            CASE WHEN EXISTS (SELECT 1 FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                              WHERE i.object_id = OBJECT_ID(N''dbo.Roles'') AND i.is_unique = 1 AND COL_NAME(ic.object_id, ic.column_id) = N''RoleId'') THEN 1 ELSE 0 END;';
END

SELECT Db AS [Database], UserId, Rows, ActiveRows, Id, RoleId, IsActive, CreatedDate FROM #Dup ORDER BY Db, UserId, Id;
SELECT Db AS [Database], Id, UserId, RoleId AS [RoleId without a Roles row] FROM #Orphan ORDER BY Db, RoleId, Id;

DECLARE @report nvarchar(max) = N'';
SELECT @report += s.Db + N': '
    + CAST((SELECT COUNT(DISTINCT UserId) FROM #Dup d WHERE d.Db = s.Db) AS nvarchar(10)) + N' duplicated UserId(s) ('
    + CAST((SELECT COUNT(DISTINCT UserId) FROM #Dup d WHERE d.Db = s.Db AND d.ActiveRows > 1) AS nvarchar(10)) + N' active more than once), '
    + CAST((SELECT COUNT(*) FROM #Orphan o WHERE o.Db = s.Db) AS nvarchar(10)) + N' row(s) with an unknown RoleId.' + NCHAR(10)
    + CASE WHEN s.HasUnique = 1 THEN N'   UserId is already unique.' + NCHAR(10)
           WHEN NOT EXISTS (SELECT 1 FROM #Dup d WHERE d.Db = s.Db) THEN N'   USE ' + QUOTENAME(s.Db) + N'; CREATE UNIQUE INDEX UX_Users_UserId ON dbo.Users (UserId);' + NCHAR(10)
           WHEN s.HasActiveUnique = 0 AND NOT EXISTS (SELECT 1 FROM #Dup d WHERE d.Db = s.Db AND d.ActiveRows > 1)
                THEN N'   USE ' + QUOTENAME(s.Db) + N'; CREATE UNIQUE INDEX UX_Users_UserId_Active ON dbo.Users (UserId) WHERE IsActive = 1;' + NCHAR(10)
           WHEN s.HasActiveUnique = 1 THEN N'   One active row per UserId is already enforced (UX_Users_UserId_Active).' + NCHAR(10)
           ELSE N'   Settle the ids active more than once (above) first.' + NCHAR(10) END
    + CASE WHEN s.HasFk = 1 THEN N'   RoleId already has its foreign key.' + NCHAR(10)
           WHEN EXISTS (SELECT 1 FROM #Orphan o WHERE o.Db = s.Db) THEN N'   Settle the unknown RoleIds (above) before the foreign key.' + NCHAR(10)
           ELSE CASE WHEN s.RolesKeyed = 0 THEN N'   USE ' + QUOTENAME(s.Db) + N'; CREATE UNIQUE INDEX UX_Roles_RoleId ON dbo.Roles (RoleId);' + NCHAR(10) ELSE N'' END
                + N'   USE ' + QUOTENAME(s.Db) + N'; ALTER TABLE dbo.Users WITH CHECK ADD CONSTRAINT FK_Users_Roles FOREIGN KEY (RoleId) REFERENCES dbo.Roles (RoleId);' + NCHAR(10) END
FROM #State s ORDER BY s.Db;
PRINT @report;
PRINT 'Read only: nothing changed. Run the printed statements yourself once the lists above are empty or settled.';
