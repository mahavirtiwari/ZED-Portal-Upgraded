-- V4 0274: password reset links used at the same moment no longer end as deadlock victims (HTTP 500). Run on ALL THREE databases
-- (ZEDCS_V2_LIVE, ZED_CONSULTANT, ZED_SURVEILLANCE), after 0008 and 0009. Safe to re-run: it only replaces procedures.
--   SP_V4_STAFF_RESET_USE  on the three databases
--   SP_V4_MSME_RESET_USE   where 0009 created it (ZEDCS_V2_LIVE)
-- Cause (2026-12-24, from the deadlock graphs): the step that closes the account's other open links looked for them by UserId, and on
-- a small V4PasswordResets SQL Server read the whole table for it. Each request had already locked its own link, then waited for the
-- links of all the others: 6 links in the same second were enough.
-- Now each request locks only the links of its own account, through IX_V4PasswordResets_UserId, always in the same order and
-- before it changes anything. FORCESEEK makes that independent of the size of the table and of the plan in the cache. Two requests
-- with the same link (or two links of one account) still wait for each other, so a link works once.
-- Results, parameters and permissions are as before. The sub-users' copy of this statement is StaffPasswordResets.UseSubUserSql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID(N'dbo.V4PasswordResets', N'U') IS NULL OR OBJECT_ID(N'dbo.SP_V4_STAFF_RESET_USE', N'P') IS NULL
    THROW 50274, '0274_password_reset_no_deadlock: run 0008_staff_password_reset.sql first.', 1;
-- The two indexes the procedures name (0008 creates them; a missing one would stop every reset).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_V4PasswordResets_TokenHash' AND object_id = OBJECT_ID(N'dbo.V4PasswordResets'))
    CREATE UNIQUE INDEX UX_V4PasswordResets_TokenHash ON dbo.V4PasswordResets (TokenHash);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_V4PasswordResets_UserId' AND object_id = OBJECT_ID(N'dbo.V4PasswordResets'))
    CREATE INDEX IX_V4PasswordResets_UserId ON dbo.V4PasswordResets (UserId, CreatedAt);
GO
-- Uses an open link: marks it used (only one caller can), closes the account's other open links and clears its failed
-- logins (the legacy login procedures lock an account after more than 10 failures in 30 minutes). Returns the account,
-- or no row when the link is not open. The caller then sets the password (PasswordStore).
CREATE OR ALTER PROCEDURE dbo.SP_V4_STAFF_RESET_USE
    @TokenHash binary(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Now datetime2(0) = SYSUTCDATETIME();
    DECLARE @Used TABLE (UserId varchar(50));
    DECLARE @UserId varchar(50), @Links int;

    -- V4 0274: whose link it is, read before the transaction so that no lock is held yet.
    SELECT @UserId = R.UserId
    FROM dbo.V4PasswordResets R WITH (FORCESEEK (UX_V4PasswordResets_TokenHash (TokenHash)))
    WHERE R.TokenHash = @TokenHash;

    IF @UserId IS NOT NULL
    BEGIN
        BEGIN TRAN;
        -- V4 0274: the account's links, and no others, locked in one order before anything changes.
        SELECT @Links = COUNT(R.ExpiresAt)
        FROM dbo.V4PasswordResets R WITH (UPDLOCK, FORCESEEK (IX_V4PasswordResets_UserId (UserId)))
        WHERE R.UserId = @UserId;

        UPDATE R SET UsedAt = @Now
        OUTPUT inserted.UserId INTO @Used
        FROM dbo.V4PasswordResets R WITH (UPDLOCK, FORCESEEK (UX_V4PasswordResets_TokenHash (TokenHash)))
        WHERE R.TokenHash = @TokenHash AND R.UsedAt IS NULL AND R.InvalidatedAt IS NULL AND R.ExpiresAt > @Now
          AND EXISTS (SELECT 1 FROM dbo.Users U WHERE U.UserId = R.UserId AND ISNULL(U.RoleId, 0) <> 5 AND U.IsActive = 1);

        SET @UserId = (SELECT TOP (1) UserId FROM @Used);
        IF @UserId IS NOT NULL
        BEGIN
            UPDATE R SET InvalidatedAt = @Now
            FROM dbo.V4PasswordResets R WITH (UPDLOCK, FORCESEEK (IX_V4PasswordResets_UserId (UserId)))
            WHERE R.UserId = @UserId AND R.UsedAt IS NULL AND R.InvalidatedAt IS NULL;
            IF OBJECT_ID('dbo.FailedLogins', 'U') IS NOT NULL
                EXEC sp_executesql N'DELETE FROM dbo.FailedLogins WHERE UserId = @UserId', N'@UserId varchar(50)', @UserId = @UserId;
        END
        COMMIT;
    END

    SELECT TOP (1) U.UserId, U.UserName, U.RoleId, U.Email
    FROM dbo.Users U
    WHERE U.UserId = @UserId AND ISNULL(U.RoleId, 0) <> 5 AND U.IsActive = 1
    ORDER BY U.Id DESC;
END
GO
-- Uses an open MSME link: marks it used (only one caller can), closes the account's other open links, clears its failed
-- logins and its legacy reset code (Users.PwdCode), so an older link of the old site stops working too. Returns the
-- account, or no row when the link is not open. The caller then sets the password (PasswordStore).
-- MSME logins live on ZEDCS_V2_LIVE only: the other two databases do not have the procedure and do not get it.
IF OBJECT_ID(N'dbo.SP_V4_MSME_RESET_USE', N'P') IS NOT NULL
EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.SP_V4_MSME_RESET_USE
    @TokenHash binary(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Now datetime2(0) = SYSUTCDATETIME();
    DECLARE @Used TABLE (UserId varchar(50));
    DECLARE @UserId varchar(50), @Links int;

    -- V4 0274: whose link it is, read before the transaction so that no lock is held yet.
    SELECT @UserId = R.UserId
    FROM dbo.V4PasswordResets R WITH (FORCESEEK (UX_V4PasswordResets_TokenHash (TokenHash)))
    WHERE R.TokenHash = @TokenHash;

    IF @UserId IS NOT NULL
    BEGIN
        BEGIN TRAN;
        -- V4 0274: the account''s links, and no others, locked in one order before anything changes.
        SELECT @Links = COUNT(R.ExpiresAt)
        FROM dbo.V4PasswordResets R WITH (UPDLOCK, FORCESEEK (IX_V4PasswordResets_UserId (UserId)))
        WHERE R.UserId = @UserId;

        UPDATE R SET UsedAt = @Now
        OUTPUT inserted.UserId INTO @Used
        FROM dbo.V4PasswordResets R WITH (UPDLOCK, FORCESEEK (UX_V4PasswordResets_TokenHash (TokenHash)))
        WHERE R.TokenHash = @TokenHash AND R.UsedAt IS NULL AND R.InvalidatedAt IS NULL AND R.ExpiresAt > @Now
          AND EXISTS (SELECT 1 FROM dbo.Users U WHERE U.UserId = R.UserId AND U.RoleId = 5 AND U.IsActive = 1);

        SET @UserId = (SELECT TOP (1) UserId FROM @Used);
        IF @UserId IS NOT NULL
        BEGIN
            UPDATE R SET InvalidatedAt = @Now
            FROM dbo.V4PasswordResets R WITH (UPDLOCK, FORCESEEK (IX_V4PasswordResets_UserId (UserId)))
            WHERE R.UserId = @UserId AND R.UsedAt IS NULL AND R.InvalidatedAt IS NULL;
            UPDATE dbo.Users SET PwdCode = NULL WHERE UserId = @UserId AND RoleId = 5;
            IF OBJECT_ID(''dbo.FailedLogins'', ''U'') IS NOT NULL
                EXEC sp_executesql N''DELETE FROM dbo.FailedLogins WHERE UserId = @UserId'', N''@UserId varchar(50)'', @UserId = @UserId;
        END
        COMMIT;
    END

    SELECT TOP (1) U.UserId AS ZedId, ISNULL(M.EnterpriseName, U.UserName) AS EnterpriseName, COALESCE(NULLIF(LTRIM(RTRIM(M.PledgeEmailId)), ''''), U.Email) AS Email
    FROM dbo.Users U
    LEFT JOIN dbo.Msme M ON M.ZedId = U.UserId
    WHERE U.UserId = @UserId AND U.RoleId = 5 AND U.IsActive = 1
    ORDER BY U.Id DESC;
END';
GO
