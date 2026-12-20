-- Run on ZEDCS_V2_LIVE (first), then on ZED_SURVEILLANCE; after 0116, 0117, 0130, 0140, 0161, 0215 and 0220. Safe to re-run: the
-- functions are CREATE OR ALTER, and an object already edited (marker "V4 0258") is skipped.
--
-- 2026-12-20 (the user tested on production: the one Master Admin covered Manufacturing and Services; switched to Manufacturing
-- only, its agencies, set to Both, still got Services units in the ZED MSME app's facilitator list): an assessment agency's
-- sector is its own Users.SectorActivity narrowed, live, by the sector of the login that created it (Users.CreatedBy: the Master
-- Admin, Ministry, Dashboard Admin or MSME DFO, the logins that have a sector scope; Both / not set = no limit). A
-- Manufacturing-only Master Admin's agencies serve Manufacturing only, even when the agency says Both or Services; an agency
-- whose own sector and its creator's do not overlap serves no unit. Cases already allotted stay as they are.
--   dbo.FN_V4_AGENCY_SECTOR   (new) the agency's effective sector: Manufacturing, Services, its own value (Both / NULL) when the
--                             creator does not narrow it, or 'None'.
--   dbo.FN_V4_AGENCY_SERVES   (new) 1 when that sector covers the unit's category (NULL category = every agency but a 'None' one).
--   dbo.FN_V4_UNIT_CATEGORY   (new) the unit's Manufacturing / Services, as SP_V4_AUTO_ALLOT_AGENCY works it out (its NIC
--                             sector's type in Master -> Sectors, else its Udyam activity; NULL when neither is known).
--   dbo.FN_V4_AGENCY_ELIGIBLE the round robins' eligibility (main: SP_V4_AUTO_ALLOT_AGENCY, SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN
--                             and _SILVER_GOLD) had no sector check at all: now FN_V4_AGENCY_SERVES too.
--   dbo.SP_V4_AUTO_ALLOT_AGENCY, dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN, dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD
--                             the facilitator ("Direct") branch: by FN_V4_AGENCY_SERVES (the legacy two had no sector check).
--   ZED_SURVEILLANCE dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED  the other agency's round robin: by main's FN_V4_AGENCY_SERVES.
-- One transaction per database: an error changes nothing. A live definition that differs from the reviewed one is not changed.
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_SECTOR (@AgencyId varchar(50), @Own varchar(20))
RETURNS varchar(20)
AS
BEGIN
    -- V4 0258: the agency''s own sector (Users.SectorActivity) narrowed by the sector of the login that created it (Users.CreatedBy;
    -- the roles with a sector scope: 6 MSME DFO, 7 Master Admin, 8 Ministry, 10 Dashboard Admin). Both / not set = no limit.
    DECLARE @a varchar(20) = NULLIF(LTRIM(RTRIM(@Own)), '''');
    DECLARE @c varchar(20) = (
        SELECT TOP (1) LTRIM(RTRIM(C.SectorActivity))
        FROM dbo.Users A
        JOIN dbo.Users C ON C.UserId = LTRIM(RTRIM(A.CreatedBy)) AND C.RoleId IN (6, 7, 8, 10)
        WHERE A.UserId = LTRIM(RTRIM(@AgencyId)) AND A.RoleId = 2
        ORDER BY CASE WHEN A.IsActive = 1 THEN 0 ELSE 1 END, CASE WHEN C.IsActive = 1 THEN 0 ELSE 1 END);
    IF ISNULL(@c, '''') NOT IN (''Manufacturing'', ''Services'') RETURN @a;
    IF ISNULL(@a, '''') NOT IN (''Manufacturing'', ''Services'') OR @a = @c RETURN @c;
    RETURN ''None'';
END';
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_SERVES (@AgencyId varchar(50), @Own varchar(20), @Category varchar(20))
RETURNS bit
AS
BEGIN
    -- V4 0258: whether the agency (its sector narrowed by its creator''s, FN_V4_AGENCY_SECTOR) may assess a unit of @Category
    -- (Manufacturing / Services; NULL = not known: every agency but one that serves no unit).
    DECLARE @s varchar(20) = dbo.FN_V4_AGENCY_SECTOR(@AgencyId, @Own);
    IF @s = ''None'' RETURN 0;
    IF @Category IS NULL OR ISNULL(@s, '''') NOT IN (''Manufacturing'', ''Services'') OR @s = @Category RETURN 1;
    RETURN 0;
END';
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_UNIT_CATEGORY (@ZedId varchar(50))
RETURNS varchar(20)
AS
BEGIN
    -- V4 0258: the unit''s category as SP_V4_AUTO_ALLOT_AGENCY works it out: its NIC sector''s type (Master -> Sectors), else its
    -- Udyam activity (Manufacturing, anything else Services); NULL when neither is known.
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
        THROW 50258, @msg, 1;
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
 N'--   * V4 0258: and its sector, narrowed by the sector of the Master Admin who created it, covers the unit''s (FN_V4_AGENCY_SERVES).
    IF dbo.FN_V4_AGENCY_SERVES(@Agency, (SELECT TOP (1) SectorActivity FROM dbo.Users WHERE UserId = @Agency AND RoleId = 2
                                         ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END), dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 0
        RETURN 0;
    RETURN CASE WHEN dbo.FN_V4_AGENCY_PO_STOPPED(@Agency, @Level) = 1 THEN 0 ELSE 1 END;'),
(N'ZEDCS_V2_LIVE', N'dbo.SP_V4_AUTO_ALLOT_AGENCY', 1, N'AND (@c IS NULL OR SectorActivity IS NULL OR SectorActivity IN (''''Both'''', @c))', 2,
 N'AND dbo.FN_V4_AGENCY_SERVES(UserId, SectorActivity, @c) = 1 /* V4 0258: its sector narrowed by its creator */'),
(N'ZEDCS_V2_LIVE', N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN', 1, N'AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @CertificationType) = 0', 1,
 N'AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @CertificationType) = 0 AND dbo.FN_V4_AGENCY_SERVES(UserId, SectorActivity, dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 1 /* V4 0258 */'),
(N'ZEDCS_V2_LIVE', N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD', 1, N'AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @CertificationType) = 0', 1,
 N'AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @CertificationType) = 0 AND dbo.FN_V4_AGENCY_SERVES(UserId, SectorActivity, dbo.FN_V4_UNIT_CATEGORY(@ZedId)) = 1 /* V4 0258 */'),
(N'ZED_SURVEILLANCE', N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 1,
 N'AND (@Category IS NULL OR U.SectorActivity IS NULL OR U.SectorActivity NOT IN (''Manufacturing'', ''Services'') OR U.SectorActivity = @Category)', 1,
 N'AND ZEDCS_V2_LIVE.dbo.FN_V4_AGENCY_SERVES(U.UserId, U.SectorActivity, @Category) = 1 /* V4 0258: its sector narrowed by its creator (main) */');

DECLARE @obj nvarchar(200), @id int, @def nvarchar(max), @find nvarchar(400), @rep nvarchar(1000), @exp int, @n int, @msg nvarchar(2048);
DECLARE o CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT Obj FROM @e WHERE Db = DB_NAME() ORDER BY Obj;
OPEN o;
FETCH NEXT FROM o INTO @obj;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @id = OBJECT_ID(@obj);
    IF @id IS NULL PRINT CONCAT(DB_NAME(), N'.', @obj, N': not in this database, skipped.');
    ELSE IF CHARINDEX(N'V4 0258', OBJECT_DEFINITION(@id)) > 0 PRINT CONCAT(DB_NAME(), N'.', @obj, N': already edited.');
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
                THROW 50258, @msg, 1;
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
