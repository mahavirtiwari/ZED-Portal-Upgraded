-- database\migrations\0250_allot_list_acceptance_days.sql  (ZEDCS_V2_LIVE, ZED_CONSULTANT, ZED_SURVEILLANCE). Safe to re-run.
--
-- 2026-12-18 (settings review, the user: "Fix it"): the Master Admin's Allot list marked a unit "Reallot" (red row, the Attention
-- count "Rejected, to re-allot") after a fixed 72 hours, while Admin -> TAT -> Agency acceptance sets the window per level (production:
-- 3 days, no per-level days). SP_ASSESSMENT_ALLOT_LIST (the Master Admin's branch, RoleId 7) now counts the level's window instead:
--   ZEDCS_V2_LIVE, ZED_SURVEILLANCE: dbo.SectionTypes.AgencyAcceptDays (0136);
--   ZED_CONSULTANT:                  dbo.V4Settings 'Allotment.AcceptanceDays.<level>' (0179);
--   blank or outside 1 to 30 days:   3 days (AgencyAcceptance.DefaultDays), as before for a level never set.
-- dbo.FN_V4_AGENCY_ACCEPT_DAYS(@Level) gives the days; the two "72" of the procedure become 24 * those days (marker "V4 0250").
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_CONSULTANT' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50250, '0250 runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE.', 1;
GO

IF DB_NAME() LIKE N'%ZED_CONSULTANT'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_ACCEPT_DAYS (@Level varchar(50))
RETURNS int
AS
BEGIN
    -- V4 0250: the Consultant Organisation''s acceptance window of a level (Admin -> TAT -> Agency acceptance; 3 when not set).
    DECLARE @d int = TRY_CAST((SELECT TOP (1) SettingValue FROM dbo.V4Settings
                               WHERE SettingKey = CONCAT(''Allotment.AcceptanceDays.'', LTRIM(RTRIM(@Level)))) AS int);
    RETURN CASE WHEN @d BETWEEN 1 AND 30 THEN @d ELSE 3 END;
END';
ELSE
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_ACCEPT_DAYS (@Level varchar(50))
RETURNS int
AS
BEGIN
    -- V4 0250: the agency''s acceptance window of a level (Admin -> TAT -> Agency acceptance; 3 when not set).
    DECLARE @d int = (SELECT TOP (1) AgencyAcceptDays FROM dbo.SectionTypes
                      WHERE SectionType = LTRIM(RTRIM(@Level)) AND IsCertificationLevel = 1);
    RETURN CASE WHEN @d BETWEEN 1 AND 30 THEN @d ELSE 3 END;
END';
GO

IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400),
    @Optional bit = 0
AS
-- Expect -1: the text may be missing (an optional edit); @Optional = 1: a definition that differs is left as it is, with a message.
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        IF @Optional = 1 BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': not in this database, skipped.'); RETURN; END;
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50040, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id), @before nvarchar(max);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    SET @before = @def;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        IF ISNULL(@expect, 0) <> -1 AND ((@expect IS NULL AND @count = 0) OR (@expect IS NOT NULL AND @count <> @expect))
        BEGIN
            IF @Optional = 1
            BEGIN
                CLOSE e; DEALLOCATE e;
                PRINT CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s); not the reviewed text, left as it is.');
                RETURN;
            END
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ',
                ISNULL(CAST(@expect AS nvarchar(10)), N'at least 1'), N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50041, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = @before
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': nothing to edit here, left as it is.');
        RETURN;
    END

    -- CREATE -> ALTER: the first word outside comments.
    DECLARE @i int = 1, @j int, @len int = LEN(@def + N'x') - 1;
    WHILE @i <= @len
    BEGIN
        IF SUBSTRING(@def, @i, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @i += 1;
        ELSE IF SUBSTRING(@def, @i, 2) = N'--'
        BEGIN
            SET @j = CHARINDEX(NCHAR(10), @def, @i);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 1 END;
        END
        ELSE IF SUBSTRING(@def, @i, 2) = N'/*'
        BEGIN
            SET @j = CHARINDEX(N'*/', @def, @i + 2);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 2 END;
        END
        ELSE BREAK;
    END
    IF UPPER(SUBSTRING(@def, @i, 6)) <> N'CREATE'
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the definition does not start with CREATE.');
        THROW 50042, @msg, 1;
    END
    SET @def = STUFF(@def, @i, 6, N'ALTER');
    -- typed as CREATE OR ALTER: ALTER OR ALTER -> ALTER
    SET @j = @i + 5;
    WHILE SUBSTRING(@def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
    IF UPPER(SUBSTRING(@def, @j, 3)) IN (N'OR ', N'OR' + NCHAR(9), N'OR' + NCHAR(10), N'OR' + NCHAR(13))
    BEGIN
        DECLARE @k int = CHARINDEX(N'ALTER', @def, @j);
        SET @def = STUFF(@def, @j, @k + 5 - @j, N'');
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsAnsiNullsOn') = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsQuotedIdentOn') = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @def;
    IF CHARINDEX(@Marker, OBJECT_DEFINITION(@id)) = 0
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the procedure was not altered as expected.');
        THROW 50043, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_ALLOT_LIST', 1,
 N'DATEDIFF(hour, AcceptOrRejectDate,GETDATE())>=72)',
 N'DATEDIFF(hour, AcceptOrRejectDate,GETDATE())>=24 * dbo.FN_V4_AGENCY_ACCEPT_DAYS(P.Certification) /* V4 0250 */)', 1),
(N'dbo.SP_ASSESSMENT_ALLOT_LIST', 2,
 N'DATEDIFF(hour, DesktopAcceptOrRejectDate,GETDATE())>=72)',
 N'DATEDIFF(hour, DesktopAcceptOrRejectDate,GETDATE())>=24 * dbo.FN_V4_AGENCY_ACCEPT_DAYS(P.Certification))', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_ALLOT_LIST', @Marker = N'V4 0250';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
