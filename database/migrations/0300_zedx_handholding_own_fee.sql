-- V4 0300 (2026-12-29, the user's rule 32: "Z export is also one handholding. Hope you have configured the same."): ZED-X handholding
-- never takes another level's fee, and is dated in the partner's handholding report. Safe to re-run (marker 'V4 0300').
--
-- ZEDCS_V2_LIVE and ZED_SURVEILLANCE, SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS (0045: a level without fee rows of its own took the rows
--   of any level): with no ZED-X fee set by the Admin, a Gold unit was charged Silver's or Gold's fee for ZED-X. Now a level other than
--   Silver and Gold is charged by its own rows only: no fee set, no payment ("Fee details are not available for this milestone.").
--   A unit that has started such a level while it has no fee at all goes on as before.
-- ZED_CONSULTANT, SP_API_MSME_CONSULTANCY_RAMP_REPORT: the day the handholding was taken, also for ZED-X (was empty).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE', N'ZED_CONSULTANT')
    THROW 50300, '0300 runs on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT.', 1;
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

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS', 1,
 N'Certification = @Certification) THEN @Certification END',
 N'Certification = @Certification)
		OR (@Certification NOT IN (''Silver'', ''Gold'') /* V4 0300 ZED-X: its own fee only */ AND (@MileStoneNo = 1
			OR EXISTS (SELECT 1 FROM ZED_CONSULTANT.dbo.AssessmentFee WHERE EnterpriseTypee = @EnterpriseTypee AND Certification = @Certification)))
		THEN @Certification END', 1),
(N'dbo.SP_API_MSME_CONSULTANCY_RAMP_REPORT', 1,
 N'certification IN (''Silver'', ''Gold'') AND nccount = 1',
 N'certification IN (''Silver'', ''Gold'', ''ZEDX'') /* V4 0300 */ AND nccount = 1', 1);
GO
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS', @Marker = N'V4 0300';
IF DB_NAME() = N'ZED_CONSULTANT'
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_API_MSME_CONSULTANCY_RAMP_REPORT', @Marker = N'V4 0300', @Optional = 1;
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0300 ZED-X handholding is charged by its own fee only.');
GO
