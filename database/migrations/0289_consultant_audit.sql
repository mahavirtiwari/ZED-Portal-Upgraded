-- database\migrations\0289_consultant_audit.sql  (ZED_CONSULTANT; after 0288). Safe to re-run.
--
-- 2026-12-26 (consultant audit):
--   1. The four "Measures taken" texts of the handholding basic information were cut to 50 characters (the app takes 500):
--      ConsultancyBasicInformation and SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO keep 500.
--   2. SP_APP_SA_INSERT_DAILY_ATTENDANCE stored a punch sent again (its first answer was lost) twice: the same photo of the same
--      consultant and unit is answered as saved. @MileStone (optional): the milestone of the punch in, for a punch out that reaches
--      the server after the next milestone has started.
--   3. SP_SA_APP_INSERT_OPEN_MEETING changed "Assessor" to "Consultant" in the meeting participants of every unit, at every meeting:
--      the meeting's own unit only.
--   4. SP_MONITORING_GET_LIST: a co-consultant's Completed list was always empty; the cases it is allotted to as co-consultant.
-- Pattern edit as 0287: the text must be found as reviewed, else nothing is changed; the marker is the comment "V4 0289".
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50289, '0289 runs on ZED_CONSULTANT.', 1;
GO

DECLARE @sql nvarchar(max) = N'';
SELECT @sql += CONCAT(N'ALTER TABLE dbo.ConsultancyBasicInformation ALTER COLUMN ', QUOTENAME(name), N' varchar(500) NULL;')
FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.ConsultancyBasicInformation')
  AND name IN (N'EnergyMgmtMeasuresTaken', N'EnviMgmtMeasuresTaken', N'HrmMeasuresTaken', N'NrmMeasuresTaken') AND max_length BETWEEN 1 AND 499;
EXEC sys.sp_executesql @sql;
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
(N'dbo.SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO', 1, N',@EnergyMgmtMeasuresTaken VARCHAR(50) = NULL', N',@EnergyMgmtMeasuresTaken VARCHAR(500) = NULL /* V4 0289 */', 1),
(N'dbo.SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO', 2, N',@EnviMgmtMeasuresTaken VARCHAR(50) = NULL', N',@EnviMgmtMeasuresTaken VARCHAR(500) = NULL', 1),
(N'dbo.SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO', 3, N',@HrmMeasuresTaken VARCHAR(50) = NULL', N',@HrmMeasuresTaken VARCHAR(500) = NULL', 1),
(N'dbo.SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO', 4, N',@NrmMeasuresTaken VARCHAR(50) = NULL', N',@NrmMeasuresTaken VARCHAR(500) = NULL', 1),
(N'dbo.SP_APP_SA_INSERT_DAILY_ATTENDANCE', 1, N'@Comments varchar(max) = NULL', N'@Comments varchar(max) = NULL,
	@MileStone int = NULL /* V4 0289 */', 1),
(N'dbo.SP_APP_SA_INSERT_DAILY_ATTENDANCE', 2, N'SELECT TOP 1 @FinancialAssistanceId=FinancialAssistanceId',
 N'SET @NcCount = ISNULL(@MileStone, @NcCount);

	IF ISNULL(@PhotoId, '''') <> '''' AND EXISTS (SELECT 1 FROM ConsultantDailyAttendance WHERE ZedId = @ZedId AND Certification = @CertificationType
		AND ConsultantId = @AssessorId AND PhotoId = @PhotoId AND AttendanceType = @AttendanceType)
	BEGIN
		SELECT 1 Status, CONCAT(@AttendanceType, '' ATTENDANCE SUBMITTED SUCCESSFULLY'') Message;
		RETURN;
	END

	SELECT TOP 1 @FinancialAssistanceId=FinancialAssistanceId', 1),
(N'dbo.SP_SA_APP_INSERT_OPEN_MEETING', 1, N'where Designation like ''%Assessor%''', N'where ZedId=@ZedId /* V4 0289 */ and Designation like ''%Assessor%''', 2),
(N'dbo.SP_MONITORING_GET_LIST', 1, N'and ((DesktopAssessorId=@UserId OR SiteAssessorId=@UserId))',
 N'and ((DesktopAssessorId=@UserId OR SiteAssessorId=@UserId OR CHARINDEX('',''+@UserId+'','', '',''+REPLACE(P.CoAssessorId,'' '','''')+'','') > 0 /* V4 0289 */))', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO', @Marker = N'V4 0289';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_SA_INSERT_DAILY_ATTENDANCE', @Marker = N'V4 0289';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_SA_APP_INSERT_OPEN_MEETING', @Marker = N'V4 0289';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_GET_LIST', @Marker = N'V4 0289';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
