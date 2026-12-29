-- V4 0304 (2026-12-29, the user on rule 38, "Accepted. Please go ahead."): a unit may answer its non-conformance until the end of the
-- last date (23:59:59), in the certification and in the surveillance. The closing date kept the time of day at which NC 1 was raised, while
-- the mail, the app and the pages name the date only. ZEDCS_V2_LIVE and ZED_SURVEILLANCE, after 0297. Safe to re-run.
--   V4Settings 'Nc.FullLastDayFrom'   when this rule came in (written once): it is for applications (in ZED_SURVEILLANCE: surveillance
--                                     applications) made from then on; the earlier ones keep the hour, as told to them.
--   FN_V4_NC_CLOSES                   the closing date and time of an NC raised now, from the Admin's NC days.
--   SP_ASSESSMENT_DA_FINAL_SUBMIT, SP_ASSESSMENT_RA_FINAL_SUBMIT   take it from there. Everything that reads the date follows: the replies
--   and the final submit, the hourly partial rejection (after the day is over), and an extension (it adds whole days).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50304, '0304 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO
IF NOT EXISTS (SELECT 1 FROM dbo.V4Settings WHERE SettingKey = 'Nc.FullLastDayFrom')
    INSERT dbo.V4Settings (SettingKey, SettingValue, UpdatedBy) VALUES ('Nc.FullLastDayFrom', CONVERT(varchar(19), GETDATE(), 126), 'system');
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_NC_CLOSES (@ZedId varchar(50), @Certification varchar(50), @Days int)
RETURNS datetime
AS
BEGIN
    -- V4 0304: the closing time of an NC raised now: the end of the last of the Admin's days; the same hour for an application made before the rule.
    DECLARE @Closes datetime = DATEADD(DAY, @Days, GETDATE()), @From datetime, @Applied datetime;
    SELECT @From = TRY_CONVERT(datetime, SettingValue, 126) FROM dbo.V4Settings WHERE SettingKey = 'Nc.FullLastDayFrom';
    SELECT TOP (1) @Applied = CreatedDate FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;
    IF @Applied >= @From
        SET @Closes = DATEADD(SECOND, -1, DATEADD(DAY, 1, CONVERT(datetime, CONVERT(date, @Closes))));
    RETURN @Closes;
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

IF DB_NAME() = N'ZEDCS_V2_LIVE'
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', 1, N'NcFinalClosureDt=DATEADD(DAY, @NcDays, GETDATE())',
     N'NcFinalClosureDt=dbo.FN_V4_NC_CLOSES(@ZedId, @CertificationType, @NcDays) /* V4 0304 */', 1),
    (N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1, N'NcFinalClosureDt=DATEADD(DAY, @NcDays, GETDATE())',
     N'NcFinalClosureDt=dbo.FN_V4_NC_CLOSES(@ZedId, @CertificationType, @NcDays) /* V4 0304 */', 1);
ELSE
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', 1, N'NcFinalClosureDt=DATEADD(DAY, @NcDays, GETDATE())',
     N'NcFinalClosureDt=dbo.FN_V4_NC_CLOSES(@ZedId, @CertificationType, @NcDays) /* V4 0304 */', 1),
    (N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1, N'NcFinalClosureDt = DATEADD(DAY, @NcDays, GETDATE())',
     N'NcFinalClosureDt = dbo.FN_V4_NC_CLOSES(@ZedId, @CertificationType, @NcDays) /* V4 0304 */', 1);
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', @Marker = N'V4 0304';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', @Marker = N'V4 0304';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0304 an NC may be answered until the end of its last date.');
GO
