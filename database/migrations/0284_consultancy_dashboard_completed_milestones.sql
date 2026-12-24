-- database\migrations\0284_consultancy_dashboard_completed_milestones.sql  (ZED_CONSULTANT only; after 0110, 0144). Safe to re-run.
--
-- 2026-12-24 (Consultancy Master Admin audit): the staff dashboard's level cards ("Applications by level") counted a milestone as
-- completed only while the unit's newest milestone row stood at exactly that milestone with status 100. As soon as the unit paid
-- for the next milestone the earlier one fell back to 0 (production: Silver milestone 1 and 2 completed 0, milestone 3 completed 1).
-- Now, as StaffDashboardController.HandholdingCardsSql: milestone n is completed when the unit has gone past it or finished it.
-- An earlier round of a level (SilverR1, GoldR1, ZEDXR1: handholding taken again after a certificate) counts as its level; it was
-- left out of every figure of this dashboard.
-- Pattern edits as 0144: each text must be found as reviewed, else nothing is changed; the marker is the comment "V4 0284".
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50284, '0284 runs on ZED_CONSULTANT.', 1;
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

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 1,
 N'C.Certification, C.CertificationStatus, C.NcCount,',
 N'CASE WHEN C.Certification LIKE ''Silver[R][0-9]%'' THEN ''Silver'' WHEN C.Certification LIKE ''Gold[R][0-9]%'' THEN ''Gold'' WHEN C.Certification LIKE ''ZEDX[R][0-9]%'' THEN ''ZEDX'' ELSE LTRIM(RTRIM(C.Certification)) END AS Certification /* V4 0284 */, C.CertificationStatus, C.NcCount,', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 2,
 N'AND C.Certification IN (''Silver'', ''Gold'', ''ZEDX'')',
 N'AND (C.Certification IN (''Silver'', ''Gold'', ''ZEDX'') OR C.Certification LIKE ''Silver[R][0-9]%'' OR C.Certification LIKE ''Gold[R][0-9]%'' OR C.Certification LIKE ''ZEDX[R][0-9]%'')', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 3,
 N'P.Certification, ISNULL(P.MileStoneNum, 1) AS MileStone',
 N'CASE WHEN P.Certification LIKE ''Silver[R][0-9]%'' THEN ''Silver'' WHEN P.Certification LIKE ''Gold[R][0-9]%'' THEN ''Gold'' WHEN P.Certification LIKE ''ZEDX[R][0-9]%'' THEN ''ZEDX'' ELSE LTRIM(RTRIM(P.Certification)) END AS Certification, ISNULL(P.MileStoneNum, 1) AS MileStone', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 4,
 N'AND P.Certification IN (''Silver'', ''Gold'', ''ZEDX'')',
 N'AND (P.Certification IN (''Silver'', ''Gold'', ''ZEDX'') OR P.Certification LIKE ''Silver[R][0-9]%'' OR P.Certification LIKE ''Gold[R][0-9]%'' OR P.Certification LIKE ''ZEDX[R][0-9]%'')', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 5,
 N'LTRIM(RTRIM(HC.Certification)), HC.NcCount,',
 N'CASE WHEN HC.Certification LIKE ''Silver[R][0-9]%'' THEN ''Silver'' WHEN HC.Certification LIKE ''Gold[R][0-9]%'' THEN ''Gold'' WHEN HC.Certification LIKE ''ZEDX[R][0-9]%'' THEN ''ZEDX'' ELSE LTRIM(RTRIM(HC.Certification)) END, HC.NcCount,', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 6,
 N'AND LTRIM(RTRIM(HC.Certification)) IN (''Silver'', ''Gold'', ''ZEDX'') AND',
 N'AND (LTRIM(RTRIM(HC.Certification)) IN (''Silver'', ''Gold'', ''ZEDX'') OR LTRIM(RTRIM(HC.Certification)) LIKE ''Silver[R][0-9]%'' OR LTRIM(RTRIM(HC.Certification)) LIKE ''Gold[R][0-9]%'' OR LTRIM(RTRIM(HC.Certification)) LIKE ''ZEDX[R][0-9]%'') AND', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 7,
 N'COUNT(*) FROM Stage WHERE rn = 1 AND Certification =',
 N'COUNT(DISTINCT ZedId) FROM Stage WHERE Certification =', 9),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 8,
 N'AND CertificationStatus = 100 AND NcCount = 1)',
 N'AND (NcCount > 1 OR (NcCount = 1 AND CertificationStatus = 100)))', 3),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 9,
 N'AND CertificationStatus = 100 AND NcCount = 2)',
 N'AND (NcCount > 2 OR (NcCount = 2 AND CertificationStatus = 100)))', 3);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_DASHBOARD_ANALYTICS', @Marker = N'V4 0284';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
