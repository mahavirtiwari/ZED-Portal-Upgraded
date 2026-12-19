-- PRODUCTION (https://zedv3.qci.org.in), security audit M-20: disables the first staff accounts made while this server was
-- the test server (database\staging\03_first_accounts.sql: ZEDV4MA01, ZEDV4AD01, ZEDV4AG01, ZEDV4DA01, ZEDV4SA01,
-- ZEDV4CO01, ZEDV4CC01, ZEDV4DFO01) and every other staff account whose e-mail is the shared developer mailbox
-- (@SharedMailbox): whoever reads that mailbox could use "Forgot password?" on them.
--
-- In ZEDV4_ZEDCS_V2_LIVE, ZEDV4_ZED_CONSULTANT and ZEDV4_ZED_SURVEILLANCE (@DatabasePrefix), for those accounts (MSME
-- logins, RoleId 5, are never touched):
--   * Users.IsActive = 0 (sign-in and every password link refuse it), a new SessionStamp (open sessions end within a
--     minute), a 'Blocked' row in UserBlockHistory (shown in the account's History), unused password links invalidated.
--   * An account listed in @Keep is left as it is: give it its owner's real e-mail first (Admin -> User Management),
--     then list it here.
-- PREVIEW (default) lists the accounts and changes nothing. APPLY needs @ExpectedServerName and refuses when it would
-- leave the main portal without an active Master Admin (RoleId 7) and Admin (RoleId 1) outside the list: give the real
-- people their own accounts first. All three databases in one transaction. Run it again: it must list nothing.
-- Undo for one account: Admin -> User Management -> Unblock (or UPDATE dbo.Users SET IsActive = 1 WHERE UserId = ...).
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @Mode varchar(10) = 'PREVIEW';                   -- PREVIEW (default) or APPLY
DECLARE @ExpectedServerName sysname = NULL;              -- must equal SELECT @@SERVERNAME on this server (APPLY)
DECLARE @DatabasePrefix sysname = N'ZEDV4_';
DECLARE @SharedMailbox varchar(200) = 'dev.zed@qcin.org';
DECLARE @Keep TABLE (UserId varchar(50) PRIMARY KEY);    -- accounts to leave active, e.g. INSERT @Keep VALUES ('ZEDV4MA01');

IF @Mode NOT IN ('PREVIEW', 'APPLY') THROW 50320, '@Mode must be PREVIEW or APPLY.', 1;
IF @DatabasePrefix LIKE N'%[^A-Za-z0-9_]%' OR LEN(@DatabasePrefix) > 20 THROW 50321, '@DatabasePrefix: letters, digits and _ only (at most 20).', 1;
IF @Mode = 'APPLY' AND (@ExpectedServerName IS NULL OR @ExpectedServerName <> @@SERVERNAME)
    THROW 50322, 'APPLY refused: @ExpectedServerName must equal @@SERVERNAME of this server.', 1;

IF OBJECT_ID('tempdb..#A') IS NOT NULL DROP TABLE #A;
CREATE TABLE #A (Db sysname, UserId varchar(50), RoleId int NULL, UserName varchar(200) NULL, Why varchar(40), Kept bit);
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
        INSERT #A (Db, UserId, RoleId, UserName, Why, Kept)
        SELECT DB_NAME(), u.UserId, u.RoleId, u.UserName,
               CASE WHEN u.UserId LIKE ''ZEDV4%01'' THEN ''first account'' ELSE ''shared mailbox'' END, 0
        FROM dbo.Users u
        WHERE ISNULL(u.RoleId, 0) <> 5 AND u.IsActive = 1
          AND (u.UserId LIKE ''ZEDV4%01''
               OR LOWER(LTRIM(RTRIM(u.Email))) = LOWER(@m));',
        N'@m varchar(200)', @m = @SharedMailbox;
END
UPDATE a SET Kept = 1 FROM #A a JOIN @Keep k ON k.UserId = a.UserId;

SELECT Db AS [Database], UserId, RoleId, UserName, Why, CASE WHEN Kept = 1 THEN 'kept (@Keep)' ELSE 'to disable' END AS [Action]
FROM #A ORDER BY Db, RoleId, UserId;
DECLARE @n int = (SELECT COUNT(*) FROM #A WHERE Kept = 0);
IF @n = 0 BEGIN PRINT 'Nothing to disable: no active first account and no active staff account with ' + @SharedMailbox + '.'; RETURN; END
PRINT CONCAT(@n, ' account(s) to disable.');

-- The main portal keeps an active Master Admin and Admin outside this list (Admin works from main).
DECLARE @main sysname = @DatabasePrefix + N'ZEDCS_V2_LIVE', @left7 int, @left1 int;
SET @exec = QUOTENAME(@main) + N'.sys.sp_executesql';
EXEC @exec N'SELECT @l7 = SUM(CASE WHEN RoleId = 7 THEN 1 ELSE 0 END), @l1 = SUM(CASE WHEN RoleId = 1 THEN 1 ELSE 0 END)
             FROM dbo.Users u WHERE u.IsActive = 1 AND u.RoleId IN (1, 7)
               AND NOT EXISTS (SELECT 1 FROM #A a WHERE a.Db = DB_NAME() AND a.UserId = u.UserId AND a.Kept = 0);',
    N'@l7 int OUTPUT, @l1 int OUTPUT', @l7 = @left7 OUTPUT, @l1 = @left1 OUTPUT;
IF ISNULL(@left7, 0) = 0 OR ISNULL(@left1, 0) = 0
    PRINT 'WARNING: afterwards the main portal would have ' + CAST(ISNULL(@left7, 0) AS varchar) + ' active Master Admin(s) and '
        + CAST(ISNULL(@left1, 0) AS varchar) + ' active Admin(s). Create the real people''s own accounts first (or keep one in @Keep '
        + 'after giving it its owner''s e-mail); APPLY refuses until then.';

IF @Mode = 'PREVIEW' BEGIN PRINT 'PREVIEW: nothing changed. Set @Mode = ''APPLY'' and @ExpectedServerName to disable them.'; RETURN; END
IF ISNULL(@left7, 0) = 0 OR ISNULL(@left1, 0) = 0 THROW 50323, 'APPLY refused: the main portal would have no active Master Admin or Admin.', 1;

BEGIN TRAN;
SET @seq = 0;
WHILE 1 = 1
BEGIN
    SELECT TOP (1) @seq = Seq, @db = Db FROM @Dbs WHERE Seq > @seq ORDER BY Seq;
    IF @@ROWCOUNT = 0 BREAK;
    IF DB_ID(@db) IS NULL CONTINUE;
    SET @exec = QUOTENAME(@db) + N'.sys.sp_executesql';
    EXEC @exec N'
        DECLARE @ids TABLE (UserId varchar(50), RoleId int NULL);
        INSERT @ids SELECT UserId, RoleId FROM #A WHERE Db = DB_NAME() AND Kept = 0;
        UPDATE u SET IsActive = 0, SessionStamp = NEWID() FROM dbo.Users u JOIN @ids i ON i.UserId = u.UserId
        WHERE ISNULL(u.RoleId, 0) <> 5;
        INSERT INTO dbo.UserBlockHistory (UserId, RoleId, Action, Reason, ActionBy, ActionByRole, ActionDate)
        SELECT UserId, RoleId, ''Blocked'', ''Security audit M-20: first account of the test server or shared developer mailbox'', ''security-m20'', NULL, GETDATE()
        FROM @ids;
        IF OBJECT_ID(N''dbo.V4PasswordResets'', N''U'') IS NOT NULL
            UPDATE r SET InvalidatedAt = SYSUTCDATETIME() FROM dbo.V4PasswordResets r JOIN @ids i ON i.UserId = r.UserId
            WHERE r.UsedAt IS NULL AND r.InvalidatedAt IS NULL;
        DECLARE @c int = (SELECT COUNT(*) FROM @ids);
        PRINT CONCAT(DB_NAME(), '': '', @c, '' account(s) disabled.'');';
END
COMMIT;
PRINT 'APPLY: done. Run it again: it must list nothing.';
