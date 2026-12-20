-- Run on ZED_CONSULTANT (first: its functions), then on ZEDCS_V2_LIVE; after 0259. Safe to re-run: the functions are CREATE OR
-- ALTER, and an object already edited (marker "V4 0260") is skipped.
--
-- 2026-12-20 (the user: the owner chain of 0259 in handholding too): a Consultant Organisation (CO) never covers more than the login
-- that created it, and a consultant never more than its CO, checked live wherever a handholding case reaches a CO or a consultant.
-- On the Consultancy portal the CO's creator is the Consultancy Master Admin (its row is only in ZED_CONSULTANT.dbo.Users), so these
-- functions read ZED_CONSULTANT; main's 0259 functions read main's logins.
--   Master Admin (or Ministry / Dashboard Admin / MSME DFO) -> the COs it created (Users.CreatedBy): active (disabled or blocked = no
--     new case for its COs), its sector (Users.SectorActivity), plant states (Users.ScopeStates, state codes) and levels
--     (Users.ScopeLevels) cover the unit and the level.
--   CO -> its consultants and technical experts (Users.CreatedBy): the CO is active, its states (AgencyUserStates) and NIC sectors
--     (UserNicSectors; on the Consultancy portal a CO's sector is its NIC sectors) and its own sector, if set, cover the unit, and its
--     creator covers the case.
-- Empty = no limit. Cases already allotted stay as they are; only new allotments follow the chain.
--   ZED_CONSULTANT dbo.FN_V4_UNIT_CATEGORY  (new here) the unit's Manufacturing / Services (as main's, on this database's Msme).
--   ZED_CONSULTANT dbo.FN_V4_CREATOR_COVERS (new here) 1 when the login that created @UserId is active and its scope covers the case.
--   ZED_CONSULTANT dbo.FN_V4_AGENCY_COVERS  (new here) 1 when the CO is active, covers the case itself and its creator covers it.
--   ZED_CONSULTANT dbo.FN_V4_OWNER_COVERS   (new here) the chain above a user: a CO's creator; a consultant's / expert's CO.
--   Milestones 2 and 3 keep the previous milestone's CO only while it is active and FN_V4_OWNER_COVERS lets it (else the row waits
--   for the Master Admin, as for an inactive CO): main dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS; ZED_CONSULTANT
--   dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS(_WITH_INFO), dbo.SP_MSME_ZERO_PAYMENT_DETAILS.
-- The level name's base level (Silver of SilverR1) is main's FN_V4_UNIT_LEVEL (0259). A unit not yet copied to this database's
-- Msme (before its first handholding payment) is read from main's Msme; state codes are read from main's States (the master the
-- other databases copy).
-- One transaction per database: an error changes nothing. A live definition that differs from the reviewed one is not changed.
GO
IF DB_NAME() = N'ZED_CONSULTANT'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_UNIT_CATEGORY (@ZedId varchar(50))
RETURNS varchar(20)
AS
BEGIN
    -- V4 0260 (as main''s, 0258): the unit''s NIC sector''s type (Master -> Sectors), else its Udyam activity (Manufacturing,
    -- anything else Services); NULL when neither is known.
    RETURN (
        SELECT TOP (1) COALESCE(
            CASE WHEN s.SectorType IN (''Manufacturing'', ''Services'') THEN s.SectorType END,
            CASE WHEN NULLIF(LTRIM(m.Activity), '''') IS NULL THEN NULL
                 WHEN LTRIM(m.Activity) LIKE ''Manuf%'' THEN ''Manufacturing'' ELSE ''Services'' END)
        FROM dbo.Msme m
        LEFT JOIN dbo.Sectors s ON LTRIM(RTRIM(s.SectorCode)) = LEFT(LTRIM(m.TwoDigitActivity), 2)
        WHERE m.ZedId = @ZedId);
END';
GO
IF DB_NAME() = N'ZED_CONSULTANT'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_CREATOR_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0260: the login that created @UserId (Users.CreatedBy), when it is one of the logins with a scope (6 MSME DFO, 7 Master
    -- Admin, 8 Ministry, 10 Dashboard Admin): it is active and its sector, plant states (not Ministry) and levels cover the unit and
    -- the level. Another creator (or none) = no limit.
    DECLARE @Creator varchar(50) = (SELECT TOP (1) NULLIF(LTRIM(RTRIM(CreatedBy)), '''') FROM dbo.Users
                                    WHERE UserId = LTRIM(RTRIM(@UserId)) ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END);
    IF @Creator IS NULL RETURN 1;
    DECLARE @Role int, @Active bit, @Sector varchar(20), @Levels varchar(400), @States varchar(max);
    SELECT TOP (1) @Role = RoleId, @Active = CASE WHEN IsActive = 1 THEN 1 ELSE 0 END, @Sector = LTRIM(RTRIM(SectorActivity)),
           @Levels = NULLIF(REPLACE(LTRIM(RTRIM(ScopeLevels)), '' '', ''''), ''''), @States = NULLIF(REPLACE(LTRIM(RTRIM(ScopeStates)), '' '', ''''), '''')
    FROM dbo.Users WHERE UserId = @Creator AND RoleId IN (6, 7, 8, 10)
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Role IS NULL RETURN 1;
    IF @Active = 0 RETURN 0;
    IF @Sector IN (''Manufacturing'', ''Services'')
    BEGIN
        DECLARE @Category varchar(20) = COALESCE(dbo.FN_V4_UNIT_CATEGORY(@ZedId), ZEDCS_V2_LIVE.dbo.FN_V4_UNIT_CATEGORY(@ZedId));
        IF @Category IS NOT NULL AND @Category <> @Sector RETURN 0;
    END
    DECLARE @Base varchar(50) = ZEDCS_V2_LIVE.dbo.FN_V4_UNIT_LEVEL(@Level);
    IF @Levels IS NOT NULL AND @Base IS NOT NULL AND CHARINDEX('','' + UPPER(@Base) + '','', '','' + UPPER(@Levels) + '','') = 0 RETURN 0;
    IF @States IS NOT NULL AND @Role IN (6, 7, 10)
       AND NOT EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.States S JOIN (SELECT TOP (1) PStateName, TwoDigitActivity FROM (SELECT PStateName COLLATE DATABASE_DEFAULT AS PStateName, TwoDigitActivity COLLATE DATABASE_DEFAULT AS TwoDigitActivity, 0 AS Pick FROM dbo.Msme WHERE ZedId = @ZedId UNION ALL SELECT PStateName COLLATE DATABASE_DEFAULT, TwoDigitActivity COLLATE DATABASE_DEFAULT, 1 FROM ZEDCS_V2_LIVE.dbo.Msme WHERE ZedId = @ZedId) U ORDER BY Pick) M ON 1 = 1
                       AND UPPER(LTRIM(RTRIM(S.StateName))) = UPPER(LTRIM(RTRIM(M.PStateName)))
                       WHERE CHARINDEX('','' + LTRIM(RTRIM(CAST(S.StateCode AS varchar(10)))) + '','', '','' + @States + '','') > 0)
        RETURN 0;
    RETURN 1;
END';
GO
IF DB_NAME() = N'ZED_CONSULTANT'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_COVERS (@AgencyId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0260: what a Consultant Organisation covers, the limit of its consultants and experts: it is active, its states
    -- (AgencyUserStates; none = every state) hold the unit''s plant state, its NIC sectors (UserNicSectors; none = every one) the
    -- unit''s, its sector (Users.SectorActivity, when set) the unit''s category, and its creator covers the case. Not a CO = no limit.
    DECLARE @Co varchar(50) = LTRIM(RTRIM(@AgencyId)), @Active bit, @Sector varchar(20);
    SELECT TOP (1) @Active = CASE WHEN IsActive = 1 THEN 1 ELSE 0 END, @Sector = LTRIM(RTRIM(SectorActivity))
    FROM dbo.Users WHERE UserId = @Co AND RoleId = 2
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Active IS NULL RETURN 1;
    IF @Active = 0 RETURN 0;
    IF EXISTS (SELECT 1 FROM dbo.AgencyUserStates WHERE UserId = @Co AND RoleId = 2)
       AND NOT EXISTS (SELECT 1 FROM dbo.AgencyUserStates A JOIN (SELECT TOP (1) PStateName, TwoDigitActivity FROM (SELECT PStateName COLLATE DATABASE_DEFAULT AS PStateName, TwoDigitActivity COLLATE DATABASE_DEFAULT AS TwoDigitActivity, 0 AS Pick FROM dbo.Msme WHERE ZedId = @ZedId UNION ALL SELECT PStateName COLLATE DATABASE_DEFAULT, TwoDigitActivity COLLATE DATABASE_DEFAULT, 1 FROM ZEDCS_V2_LIVE.dbo.Msme WHERE ZedId = @ZedId) U ORDER BY Pick) M ON 1 = 1
                       WHERE A.UserId = @Co AND A.RoleId = 2 AND UPPER(LTRIM(RTRIM(A.States))) = UPPER(LTRIM(RTRIM(M.PStateName))))
        RETURN 0;
    IF EXISTS (SELECT 1 FROM dbo.UserNicSectors WHERE UserId = @Co AND RoleId = 2)
       AND NOT EXISTS (SELECT 1 FROM dbo.UserNicSectors S JOIN (SELECT TOP (1) PStateName, TwoDigitActivity FROM (SELECT PStateName COLLATE DATABASE_DEFAULT AS PStateName, TwoDigitActivity COLLATE DATABASE_DEFAULT AS TwoDigitActivity, 0 AS Pick FROM dbo.Msme WHERE ZedId = @ZedId UNION ALL SELECT PStateName COLLATE DATABASE_DEFAULT, TwoDigitActivity COLLATE DATABASE_DEFAULT, 1 FROM ZEDCS_V2_LIVE.dbo.Msme WHERE ZedId = @ZedId) U ORDER BY Pick) M ON 1 = 1
                       WHERE S.UserId = @Co AND S.RoleId = 2 AND LTRIM(RTRIM(S.NicSectorCode)) = SUBSTRING(LTRIM(M.TwoDigitActivity), 1, 2))
        RETURN 0;
    IF @Sector IN (''Manufacturing'', ''Services'')
    BEGIN
        DECLARE @Category varchar(20) = COALESCE(dbo.FN_V4_UNIT_CATEGORY(@ZedId), ZEDCS_V2_LIVE.dbo.FN_V4_UNIT_CATEGORY(@ZedId));
        IF @Category IS NOT NULL AND @Category <> @Sector RETURN 0;
    END
    RETURN dbo.FN_V4_CREATOR_COVERS(@Co, @ZedId, @Level);
END';
GO
IF DB_NAME() = N'ZED_CONSULTANT'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_OWNER_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0260: whether the accounts above @UserId let it take the case: a CO (RoleId 2) its creator (FN_V4_CREATOR_COVERS); a
    -- consultant (3) or technical expert (33) its CO (Users.CreatedBy, FN_V4_AGENCY_COVERS). Anyone else = no limit.
    DECLARE @Id varchar(50) = LTRIM(RTRIM(@UserId)), @Role int, @Owner varchar(50);
    SELECT TOP (1) @Role = RoleId, @Owner = NULLIF(LTRIM(RTRIM(CreatedBy)), '''')
    FROM dbo.Users WHERE UserId = @Id AND RoleId IN (2, 3, 33)
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Role = 2 RETURN dbo.FN_V4_CREATOR_COVERS(@Id, @ZedId, @Level);
    IF @Role IN (3, 33) AND @Owner IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Owner AND RoleId = 2)
        RETURN dbo.FN_V4_AGENCY_COVERS(@Owner, @ZedId, @Level);
    RETURN 1;
END';
GO
IF OBJECT_ID('tempdb..#V4_ALTER_MODULE') IS NOT NULL DROP PROCEDURE #V4_ALTER_MODULE;
GO
-- Runs @Def, an edited definition of the module @Id, as ALTER: the first word outside comments CREATE -> ALTER (CREATE OR
-- ALTER -> ALTER; permissions are kept), with the module's own ANSI_NULLS / QUOTED_IDENTIFIER (as 0220's helper).
CREATE PROCEDURE #V4_ALTER_MODULE @Id int, @Def nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @name nvarchar(300) = QUOTENAME(OBJECT_SCHEMA_NAME(@Id)) + N'.' + QUOTENAME(OBJECT_NAME(@Id)), @msg nvarchar(2048),
            @i int = 1, @j int, @k int, @len int = LEN(@Def + N'x') - 1;
    WHILE @i <= @len
    BEGIN
        IF SUBSTRING(@Def, @i, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @i += 1;
        ELSE IF SUBSTRING(@Def, @i, 2) = N'--'
        BEGIN
            SET @j = CHARINDEX(NCHAR(10), @Def, @i);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 1 END;
        END
        ELSE IF SUBSTRING(@Def, @i, 2) = N'/*'
        BEGIN
            SET @j = CHARINDEX(N'*/', @Def, @i + 2);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 2 END;
        END
        ELSE BREAK;
    END
    IF UPPER(SUBSTRING(@Def, @i, 6)) <> N'CREATE'
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @name, N': the definition does not start with CREATE.');
        THROW 50260, @msg, 1;
    END
    SET @Def = STUFF(@Def, @i, 6, N'ALTER');
    SET @j = @i + 5;
    WHILE SUBSTRING(@Def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
    IF UPPER(SUBSTRING(@Def, @j, 3)) IN (N'OR ', N'OR' + NCHAR(9), N'OR' + NCHAR(10), N'OR' + NCHAR(13))
    BEGIN
        SET @k = CHARINDEX(N'ALTER', @Def, @j);
        SET @Def = STUFF(@Def, @j, @k + 5 - @j, N'');
    END
    DECLARE @sql nvarchar(400) = (SELECT CONCAT(N'SET ANSI_NULLS ', CASE WHEN uses_ansi_nulls = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN uses_quoted_identifier = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;')
        FROM sys.sql_modules WHERE object_id = @Id);
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @Def;
    PRINT CONCAT(DB_NAME(), N'.', @name, N': edited.');
END
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @e TABLE (Db sysname NOT NULL, Obj nvarchar(200) NOT NULL, Seq int NOT NULL, Find nvarchar(400) NOT NULL, Expected int NOT NULL, Replacement nvarchar(1000) NOT NULL);
-- The next milestone keeps the previous milestone's CO only while it is active and its creator covers the case (V4 0260).
INSERT @e VALUES
(N'ZEDCS_V2_LIVE', N'dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS', 1, N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2)', 1,
 N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2 AND ZED_CONSULTANT.dbo.FN_V4_OWNER_COVERS(@Agency, @ZedId, @Certification) = 1 /* V4 0260 */)'),
(N'ZED_CONSULTANT', N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', 1, N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2)', 1,
 N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2 AND dbo.FN_V4_OWNER_COVERS(@Agency, @ZedId, @Certification) = 1 /* V4 0260 */)'),
(N'ZED_CONSULTANT', N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 1, N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2)', 1,
 N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2 AND dbo.FN_V4_OWNER_COVERS(@Agency, @ZedId, @Certification) = 1 /* V4 0260 */)'),
(N'ZED_CONSULTANT', N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 1, N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2)', 1,
 N'.dbo.Users where UserId=@Agency and IsActive=1 and RoleId=2 AND dbo.FN_V4_OWNER_COVERS(@Agency, @ZedId, @Certification) = 1 /* V4 0260 */)');

DECLARE @obj nvarchar(200), @id int, @def nvarchar(max), @find nvarchar(400), @rep nvarchar(1000), @exp int, @n int, @msg nvarchar(2048);
DECLARE o CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT Obj FROM @e WHERE Db = DB_NAME() ORDER BY Obj;
OPEN o;
FETCH NEXT FROM o INTO @obj;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @id = OBJECT_ID(@obj);
    IF @id IS NULL PRINT CONCAT(DB_NAME(), N'.', @obj, N': not in this database, skipped.');
    ELSE IF CHARINDEX(N'V4 0260', OBJECT_DEFINITION(@id)) > 0 PRINT CONCAT(DB_NAME(), N'.', @obj, N': already edited.');
    ELSE
    BEGIN
        SET @def = OBJECT_DEFINITION(@id);
        DECLARE r CURSOR LOCAL FAST_FORWARD FOR SELECT Find, Expected, Replacement FROM @e WHERE Db = DB_NAME() AND Obj = @obj ORDER BY Seq;
        OPEN r;
        FETCH NEXT FROM r INTO @find, @exp, @rep;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @n = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
            IF @n <> @exp
            BEGIN
                SET @msg = CONCAT(DB_NAME(), N'.', @obj, N': "', @find, N'" found ', @n, N' time(s), expected ', @exp,
                    N'. The live definition differs from the reviewed one: nothing was changed.');
                THROW 50260, @msg, 1;
            END
            SET @def = REPLACE(@def, @find, @rep);
            FETCH NEXT FROM r INTO @find, @exp, @rep;
        END
        CLOSE r;
        DEALLOCATE r;
        EXEC #V4_ALTER_MODULE @Id = @id, @Def = @def;
    END
    FETCH NEXT FROM o INTO @obj;
END
CLOSE o;
DEALLOCATE o;
COMMIT TRANSACTION;
GO
IF OBJECT_ID('tempdb..#V4_ALTER_MODULE') IS NOT NULL DROP PROCEDURE #V4_ALTER_MODULE;
GO
