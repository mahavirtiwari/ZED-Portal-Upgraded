-- V4 0213 (2026-12-18, Admin review S7): surveillance rounds beyond 2 are numbered as they are. ZED_SURVEILLANCE only.
-- Safe to re-run: the functions are CREATE OR ALTER, each procedure is edited once (marker FN_V4_SURVEILLANCE_ROUND).
-- Before: the round was read from MsmeBasicInformation.ReSurveillance (1 or 2), so round 3, 4 and 5 (Admin's count up to 5)
-- were "2nd Surveillance" on the staff lists and reports, the surveillance certificate of a site level said round 2 at most
-- and Bronze's always 1.
--   dbo.FN_V4_SURVEILLANCE_ROUND(ZedId, level)       the unit's current round: 1 + the earlier rounds kept under {ZedId}_S_{Id}
--                                                    (SP_RESET_FOR_SECOND_SURVEILLANCE renames a round when the next is paid).
--   dbo.FN_V4_SURVEILLANCE_ROUND_NAME(ZedId, level)  "2nd Surveillance", "3rd Surveillance", ... (never "1st": used where the
--                                                    procedures said "2nd Surveillance").
--   SP_DA_GET_CERTIFICATE_DETAILS / SP_RA_GET_CERTIFICATE_DETAILS (SurveillanceNo), the staff lists and the reports
--   (SP_ASSESSMENT_ALLOT_LIST, SP_MONITORING_GET_LIST, SP_DASHBOARD_REGISTERED_MSME, SP_DYNAMIC_REPORT_*): their round from them.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50213, '0213_surveillance_round_numbers runs on ZED_SURVEILLANCE only.', 1;
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_SURVEILLANCE_ROUND (@ZedId varchar(100), @Level varchar(50))
RETURNS int
AS
BEGIN
    -- V4 0213: 1 + the unit's earlier rounds of the level, renamed {ZedId}_S_{Id} when the next one was paid.
    DECLARE @Base varchar(100) = LTRIM(RTRIM(@ZedId));
    IF CHARINDEX('_', @Base) > 0 SET @Base = LEFT(@Base, CHARINDEX('_', @Base) - 1);
    RETURN 1 + (SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId LIKE @Base + '[_]S[_]%' AND Certification = LTRIM(RTRIM(@Level)));
END
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_SURVEILLANCE_ROUND_NAME (@ZedId varchar(100), @Level varchar(50))
RETURNS varchar(30)
AS
BEGIN
    -- V4 0213: where the procedures said "2nd Surveillance" (a round after the first): its own number, 2 at least.
    DECLARE @r int = dbo.FN_V4_SURVEILLANCE_ROUND(@ZedId, @Level);
    IF @r < 2 SET @r = 2;
    RETURN CONCAT(@r, CASE @r WHEN 2 THEN 'nd' WHEN 3 THEN 'rd' ELSE 'th' END, ' Surveillance');
END
GO
-- ---------------------------------------------------------------------------------------------------------
-- The pattern-edit helper of 0086 / 0116 (temporary, dropped at the end): each text must be found as reviewed, else nothing changes.
-- ---------------------------------------------------------------------------------------------------------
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
        -- Expect -1 (2026-11-28): optional, for text an optional fix script adds (database\fixes, not run by the deploy).
        IF ISNULL(@expect, 0) <> -1 AND ((@expect IS NULL AND @count = 0) OR (@expect IS NOT NULL AND @count <> @expect))
        BEGIN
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
        -- Only optional replacements, none found: the procedure has nothing this migration changes.
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': nothing to edit here (its optional text is not in this database), left as it is.');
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

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect)
SELECT p.Obj, 1, N'''2nd Surveillance''', N'dbo.FN_V4_SURVEILLANCE_ROUND_NAME(B.ZedId, B.ReSurveillanceLevel)', p.n
FROM (VALUES (N'dbo.SP_ASSESSMENT_ALLOT_LIST', 2), (N'dbo.SP_MONITORING_GET_LIST', 3), (N'dbo.SP_DASHBOARD_REGISTERED_MSME', 4),
             (N'dbo.SP_DYNAMIC_REPORT_LIST_OF_CERTIFIED_MSME', 3), (N'dbo.SP_DYNAMIC_REPORT_LIST_OF_PAYMENT_RECEIVED', 1),
             (N'dbo.SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME', 2), (N'dbo.SP_DYNAMIC_REPORT_LIST_OF_SURVEILLANCE_MSME', 1),
             (N'dbo.SP_DYNAMIC_REPORT_ZED_SURVEILLANCE_MASTER_REPORT', 1), (N'dbo.SP_DYNAMIC_REPORT_ZED_SURVEILLANCE_REPORT', 1)) AS p (Obj, n);
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_DA_GET_CERTIFICATE_DETAILS', 1, N'DateOfSurveillance, 1 SurveillanceNo',
 N'DateOfSurveillance, dbo.FN_V4_SURVEILLANCE_ROUND(@ZedId, @CertificationType) SurveillanceNo', 1),
(N'dbo.SP_RA_GET_CERTIFICATE_DETAILS', 1, N'CASE WHEN B.ReSurveillance > 1 THEN 2 ELSE 1 END AS SurveillanceNo',
 N'dbo.FN_V4_SURVEILLANCE_ROUND(@ZedId, @CertificationType) AS SurveillanceNo', 1);
GO
DECLARE @o nvarchar(200);
DECLARE eo CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT Obj FROM #V4_EDITS;
OPEN eo; FETCH NEXT FROM eo INTO @o;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC #V4_EDIT_PROCEDURE @Object = @o, @Marker = N'FN_V4_SURVEILLANCE_ROUND';
    FETCH NEXT FROM eo INTO @o;
END
CLOSE eo; DEALLOCATE eo;
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0213 surveillance round numbers are in place.');
GO
