-- Run on ZEDCS_V2_LIVE (first), then on ZED_SURVEILLANCE; after 0258. Safe to re-run: the functions are CREATE OR ALTER, and an
-- object already edited (marker "V4 0259") is skipped.
--
-- 2026-12-20 (the user: "If owner is not there, then how can employee work?"): an account never covers more than the account above
-- it, checked live wherever a case is listed, allotted or chosen. 0258 narrowed an agency's sector by its creator's; now the whole
-- chain, for the sector, the plant states, the levels and the active status:
--   Master Admin (or the other logins with a scope: Ministry, Dashboard Admin, MSME DFO) -> the agencies it created (Users.CreatedBy):
--     the creator is active (a disabled or blocked creator = its agencies get no new case), its sector (0258), its plant states
--     (Users.ScopeStates, state codes of dbo.States) and its levels (Users.ScopeLevels) cover the unit and the level.
--   Agency -> its assessors (Users.CreatedBy): the agency is active and covers the unit itself: its states (AgencyUserStates), its
--     sector narrowed by its creator (FN_V4_AGENCY_SERVES), the level not disabled for it (Users.Allow{Level}Assessments) and its
--     own creator's limits above. An assessor of a disabled agency gets no new allotment.
-- Empty = no limit, as everywhere. Cases already allotted stay as they are; only new allotments follow the chain.
--   dbo.FN_V4_UNIT_LEVEL     (new) the certification level a case's level name starts with (Bronze of BronzeSurveillance).
--   dbo.FN_V4_CREATOR_COVERS (new) 1 when the login that created @UserId (a scoped login) is active and its scope covers the case.
--   dbo.FN_V4_AGENCY_COVERS  (new) 1 when the agency is active, covers the case itself and its creator covers it.
--   dbo.FN_V4_OWNER_COVERS   (new) the chain above a user: an agency's creator; an assessor's agency (FN_V4_AGENCY_COVERS).
--   dbo.FN_V4_AGENCY_ELIGIBLE, dbo.SP_V4_AUTO_ALLOT_AGENCY, dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN(_SILVER_GOLD): every candidate
--                             (round robin and the facilitator "Direct" branch) also by FN_V4_OWNER_COVERS.
-- ZED_SURVEILLANCE has its own logins (its own Master Admins and the agencies they create, e.g. a surveillance-only agency), so it
-- gets the same functions on its own Users, AgencyUserStates and Msme (a unit not copied there: main's Msme; state codes: main's
-- States, the master); an account or creator kept only on main (an agency copied from main) is checked by main's functions. Surveillance has no per-level disabling of agencies (main only).
--   ZED_SURVEILLANCE dbo.FN_V4_UNIT_CATEGORY, FN_V4_CREATOR_COVERS, FN_V4_AGENCY_COVERS, FN_V4_OWNER_COVERS (new there).
--   ZED_SURVEILLANCE dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED  the other agency's round robin: by its own FN_V4_OWNER_COVERS.
-- One transaction per database: an error changes nothing. A live definition that differs from the reviewed one is not changed.
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_UNIT_LEVEL (@Level varchar(50))
RETURNS varchar(50)
AS
BEGIN
    -- V4 0259: the certification level (Administration -> Certification Levels) a level name starts with: Bronze of Bronze,
    -- BronzeSurveillance or BronzeMilestone1; NULL when none.
    RETURN (SELECT TOP (1) LTRIM(RTRIM(SectionType)) FROM dbo.SectionTypes
            WHERE ISNULL(IsCertificationLevel, 1) = 1 AND LTRIM(RTRIM(SectionType)) <> ''''
              AND LTRIM(RTRIM(@Level)) LIKE LTRIM(RTRIM(SectionType)) + ''%''
            ORDER BY LEN(LTRIM(RTRIM(SectionType))) DESC);
END';
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_CREATOR_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: the login that created @UserId (Users.CreatedBy), when it is one of the logins with a scope (6 MSME DFO, 7 Master
    -- Admin, 8 Ministry, 10 Dashboard Admin): it is active and its sector, plant states (not Ministry: no state scope) and levels
    -- cover the unit and the level. Another creator (or none) = no limit.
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
        DECLARE @Category varchar(20) = dbo.FN_V4_UNIT_CATEGORY(@ZedId);
        IF @Category IS NOT NULL AND @Category <> @Sector RETURN 0;
    END
    DECLARE @Base varchar(50) = dbo.FN_V4_UNIT_LEVEL(@Level);
    IF @Levels IS NOT NULL AND @Base IS NOT NULL AND CHARINDEX('','' + UPPER(@Base) + '','', '','' + UPPER(@Levels) + '','') = 0 RETURN 0;
    IF @States IS NOT NULL AND @Role IN (6, 7, 10)
       AND NOT EXISTS (SELECT 1 FROM dbo.States S JOIN dbo.Msme M ON M.ZedId = @ZedId
                       AND UPPER(LTRIM(RTRIM(S.StateName))) = UPPER(LTRIM(RTRIM(M.PStateName)))
                       WHERE CHARINDEX('','' + LTRIM(RTRIM(CAST(S.StateCode AS varchar(10)))) + '','', '','' + @States + '','') > 0)
        RETURN 0;
    RETURN 1;
END';
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_COVERS (@AgencyId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: what an agency covers, the limit of its assessors: it is active, its states (AgencyUserStates; none = every state)
    -- hold the unit''s plant state, its sector narrowed by its creator''s (FN_V4_AGENCY_SERVES) the unit''s, the level is not disabled
    -- for it (Users.Allow{Level}Assessments = 0) and its creator covers the case (FN_V4_CREATOR_COVERS). Not an agency = no limit.
    DECLARE @Agency varchar(50) = LTRIM(RTRIM(@AgencyId)), @Active bit, @Sector varchar(20), @Allowed bit;
    DECLARE @Base varchar(50) = dbo.FN_V4_UNIT_LEVEL(@Level);
    SELECT TOP (1) @Active = CASE WHEN IsActive = 1 THEN 1 ELSE 0 END, @Sector = SectorActivity,
           @Allowed = CASE @Base WHEN ''Bronze'' THEN ISNULL(AllowBronzeAssessments, 1) WHEN ''Silver'' THEN ISNULL(AllowSilverAssessments, 1)
                                 WHEN ''Gold'' THEN ISNULL(AllowGoldAssessments, 1) WHEN ''ZEDX'' THEN ISNULL(AllowZedxAssessments, 1) ELSE 1 END
    FROM dbo.Users WHERE UserId = @Agency AND RoleId = 2
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Active IS NULL RETURN 1;
    IF @Active = 0 OR @Allowed = 0 RETURN 0;
    IF EXISTS (SELECT 1 FROM dbo.AgencyUserStates WHERE UserId = @Agency AND RoleId = 2)
       AND NOT EXISTS (SELECT 1 FROM dbo.AgencyUserStates A JOIN dbo.Msme M ON M.ZedId = @ZedId
                       WHERE A.UserId = @Agency AND A.RoleId = 2 AND UPPER(LTRIM(RTRIM(A.States))) = UPPER(LTRIM(RTRIM(M.PStateName))))
        RETURN 0;
    IF dbo.FN_V4_AGENCY_SERVES(@Agency, @Sector, dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 0 RETURN 0;
    RETURN dbo.FN_V4_CREATOR_COVERS(@Agency, @ZedId, @Level);
END';
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_OWNER_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: whether the accounts above @UserId let it take the case: an agency (RoleId 2) its creator (FN_V4_CREATOR_COVERS);
    -- an assessor (RoleId 3) its agency (Users.CreatedBy, FN_V4_AGENCY_COVERS: the agency''s own cover and its creator''s). Any
    -- other user, or one not found here, = no limit.
    DECLARE @Id varchar(50) = LTRIM(RTRIM(@UserId)), @Role int, @Owner varchar(50);
    SELECT TOP (1) @Role = RoleId, @Owner = NULLIF(LTRIM(RTRIM(CreatedBy)), '''')
    FROM dbo.Users WHERE UserId = @Id AND RoleId IN (2, 3)
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Role = 2 RETURN dbo.FN_V4_CREATOR_COVERS(@Id, @ZedId, @Level);
    IF @Role = 3 AND @Owner IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Owner AND RoleId = 2)
        RETURN dbo.FN_V4_AGENCY_COVERS(@Owner, @ZedId, @Level);
    RETURN 1;
END';
GO
IF DB_NAME() = N'ZED_SURVEILLANCE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_UNIT_CATEGORY (@ZedId varchar(50))
RETURNS varchar(20)
AS
BEGIN
    -- V4 0259 (as main''s, 0258, on this database''s Msme): the unit''s NIC sector''s type (Master -> Sectors), else its Udyam
    -- activity (Manufacturing, anything else Services); NULL when neither is known.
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
IF DB_NAME() = N'ZED_SURVEILLANCE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_CREATOR_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: as main''s, on this database''s logins: the login that created @UserId, when it is a login with a scope (6, 7, 8, 10)
    -- here, is active and its sector, plant states (not Ministry) and levels cover the case. A user or creator not kept here (an
    -- agency copied from main) = main''s FN_V4_CREATOR_COVERS.
    DECLARE @Creator varchar(50) = (SELECT TOP (1) NULLIF(LTRIM(RTRIM(CreatedBy)), '''') FROM dbo.Users
                                    WHERE UserId = LTRIM(RTRIM(@UserId)) ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END);
    DECLARE @Role int, @Active bit, @Sector varchar(20), @Levels varchar(400), @States varchar(max);
    SELECT TOP (1) @Role = RoleId, @Active = CASE WHEN IsActive = 1 THEN 1 ELSE 0 END, @Sector = LTRIM(RTRIM(SectorActivity)),
           @Levels = NULLIF(REPLACE(LTRIM(RTRIM(ScopeLevels)), '' '', ''''), ''''), @States = NULLIF(REPLACE(LTRIM(RTRIM(ScopeStates)), '' '', ''''), '''')
    FROM dbo.Users WHERE UserId = @Creator AND RoleId IN (6, 7, 8, 10)
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Role IS NULL RETURN ZEDCS_V2_LIVE.dbo.FN_V4_CREATOR_COVERS(@UserId, @ZedId, @Level);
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
IF DB_NAME() = N'ZED_SURVEILLANCE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_COVERS (@AgencyId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: as main''s, on this database''s logins: the agency is active, its states (AgencyUserStates; none = every state) hold
    -- the unit''s plant state, its sector (Users.SectorActivity, when set) the unit''s category, and its creator covers the case. No
    -- per-level disabling here (main only). An agency not kept here = main''s FN_V4_AGENCY_COVERS.
    DECLARE @Agency varchar(50) = LTRIM(RTRIM(@AgencyId)), @Active bit, @Sector varchar(20);
    SELECT TOP (1) @Active = CASE WHEN IsActive = 1 THEN 1 ELSE 0 END, @Sector = LTRIM(RTRIM(SectorActivity))
    FROM dbo.Users WHERE UserId = @Agency AND RoleId = 2
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Active IS NULL RETURN ZEDCS_V2_LIVE.dbo.FN_V4_AGENCY_COVERS(@Agency, @ZedId, @Level);
    IF @Active = 0 RETURN 0;
    IF EXISTS (SELECT 1 FROM dbo.AgencyUserStates WHERE UserId = @Agency AND RoleId = 2)
       AND NOT EXISTS (SELECT 1 FROM dbo.AgencyUserStates A JOIN (SELECT TOP (1) PStateName, TwoDigitActivity FROM (SELECT PStateName COLLATE DATABASE_DEFAULT AS PStateName, TwoDigitActivity COLLATE DATABASE_DEFAULT AS TwoDigitActivity, 0 AS Pick FROM dbo.Msme WHERE ZedId = @ZedId UNION ALL SELECT PStateName COLLATE DATABASE_DEFAULT, TwoDigitActivity COLLATE DATABASE_DEFAULT, 1 FROM ZEDCS_V2_LIVE.dbo.Msme WHERE ZedId = @ZedId) U ORDER BY Pick) M ON 1 = 1
                       WHERE A.UserId = @Agency AND A.RoleId = 2 AND UPPER(LTRIM(RTRIM(A.States))) = UPPER(LTRIM(RTRIM(M.PStateName))))
        RETURN 0;
    IF @Sector IN (''Manufacturing'', ''Services'')
    BEGIN
        DECLARE @Category varchar(20) = COALESCE(dbo.FN_V4_UNIT_CATEGORY(@ZedId), ZEDCS_V2_LIVE.dbo.FN_V4_UNIT_CATEGORY(@ZedId));
        IF @Category IS NOT NULL AND @Category <> @Sector RETURN 0;
    END
    RETURN dbo.FN_V4_CREATOR_COVERS(@Agency, @ZedId, @Level);
END';
GO
IF DB_NAME() = N'ZED_SURVEILLANCE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_OWNER_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: as main''s, on this database''s logins: an agency (2) its creator; an assessor (3) its agency. A user not kept here
    -- = main''s FN_V4_OWNER_COVERS.
    DECLARE @Id varchar(50) = LTRIM(RTRIM(@UserId)), @Role int, @Owner varchar(50);
    SELECT TOP (1) @Role = RoleId, @Owner = NULLIF(LTRIM(RTRIM(CreatedBy)), '''')
    FROM dbo.Users WHERE UserId = @Id AND RoleId IN (2, 3)
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Role IS NULL RETURN ZEDCS_V2_LIVE.dbo.FN_V4_OWNER_COVERS(@Id, @ZedId, @Level);
    IF @Role = 2 RETURN dbo.FN_V4_CREATOR_COVERS(@Id, @ZedId, @Level);
    IF @Owner IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Owner AND RoleId = 2)
        RETURN dbo.FN_V4_AGENCY_COVERS(@Owner, @ZedId, @Level);
    IF @Owner IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Owner)
        RETURN ZEDCS_V2_LIVE.dbo.FN_V4_OWNER_COVERS(@Id, @ZedId, @Level);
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
        THROW 50259, @msg, 1;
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
INSERT @e VALUES
(N'ZEDCS_V2_LIVE', N'dbo.FN_V4_AGENCY_ELIGIBLE', 1, N'RETURN CASE WHEN dbo.FN_V4_AGENCY_PO_STOPPED(@Agency, @Level) = 1 THEN 0 ELSE 1 END;', 1,
 N'--   * V4 0259: and the login that created it is active and its sector, states and levels cover the case (FN_V4_OWNER_COVERS).
    IF dbo.FN_V4_OWNER_COVERS(@Agency, @ZedId, @Level) = 0 RETURN 0;
    RETURN CASE WHEN dbo.FN_V4_AGENCY_PO_STOPPED(@Agency, @Level) = 1 THEN 0 ELSE 1 END;'),
-- The facilitator branch's dynamic query: the owner check, with the unit passed in (@z).
(N'ZEDCS_V2_LIVE', N'dbo.SP_V4_AUTO_ALLOT_AGENCY', 1, N'AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @lv) = 0;'';', 1,
 N'AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @lv) = 0
              AND dbo.FN_V4_OWNER_COVERS(UserId, @z, @lv) = 1 /* V4 0259: its creator active and covering the case */;'';'),
(N'ZEDCS_V2_LIVE', N'dbo.SP_V4_AUTO_ALLOT_AGENCY', 2, N'@o varchar(100), @c varchar(20), @lv varchar(50)'',', 1,
 N'@o varchar(100), @c varchar(20), @lv varchar(50), @z varchar(50)'','),
(N'ZEDCS_V2_LIVE', N'dbo.SP_V4_AUTO_ALLOT_AGENCY', 3, N'@o = @OrgPartnerEmailId, @c = @Category, @lv = @CertificationType;', 1,
 N'@o = @OrgPartnerEmailId, @c = @Category, @lv = @CertificationType, @z = @ZedId;'),
(N'ZEDCS_V2_LIVE', N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN', 1,
 N'dbo.FN_V4_AGENCY_SERVES(UserId, SectorActivity, dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 1 /* V4 0258 */', 1,
 N'dbo.FN_V4_AGENCY_SERVES(UserId, SectorActivity, dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 1 /* V4 0258 */ AND dbo.FN_V4_OWNER_COVERS(UserId, @ZedId, @CertificationType) = 1 /* V4 0259 */'),
(N'ZEDCS_V2_LIVE', N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD', 1,
 N'dbo.FN_V4_AGENCY_SERVES(UserId, SectorActivity, dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 1 /* V4 0258 */', 1,
 N'dbo.FN_V4_AGENCY_SERVES(UserId, SectorActivity, dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 1 /* V4 0258 */ AND dbo.FN_V4_OWNER_COVERS(UserId, @ZedId, @CertificationType) = 1 /* V4 0259 */'),
(N'ZED_SURVEILLANCE', N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 1,
 N'.dbo.FN_V4_AGENCY_SERVES(U.UserId, U.SectorActivity, @Category) = 1 /* V4 0258: its sector narrowed by its creator (main) */', 1,
 N'.dbo.FN_V4_AGENCY_SERVES(U.UserId, U.SectorActivity, @Category) = 1 /* V4 0258: its sector narrowed by its creator (main) */
      AND dbo.FN_V4_OWNER_COVERS(U.UserId, @ZedId, @Certification) = 1 /* V4 0259: its creator active and covering the case */');

DECLARE @obj nvarchar(200), @id int, @def nvarchar(max), @find nvarchar(400), @rep nvarchar(1000), @exp int, @n int, @msg nvarchar(2048);
DECLARE o CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT Obj FROM @e WHERE Db = DB_NAME() ORDER BY Obj;
OPEN o;
FETCH NEXT FROM o INTO @obj;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @id = OBJECT_ID(@obj);
    IF @id IS NULL PRINT CONCAT(DB_NAME(), N'.', @obj, N': not in this database, skipped.');
    ELSE IF CHARINDEX(N'V4 0259', OBJECT_DEFINITION(@id)) > 0 PRINT CONCAT(DB_NAME(), N'.', @obj, N': already edited.');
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
                THROW 50259, @msg, 1;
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
