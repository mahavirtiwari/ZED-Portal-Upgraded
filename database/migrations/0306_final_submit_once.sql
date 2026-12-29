-- V4 0306 (2026-12-30, the user's rule 48, "This is fine"): a second Final Submit of the same application is ignored: one submission, one
-- history line, one agency. ZEDCS_V2_LIVE and ZED_SURVEILLANCE, after 0116 and 0117. Safe to re-run. No data is changed.
--   SP_APP_MSME_FINAL_SUBMIT on main: a second call stopped only after it had put the first one's "Submitted on" line aside (ZedId_DEL), so
--     two presses at the same moment left the unit without that line. The old line is put aside only by a call that really submits.
--   SP_APP_MSME_FINAL_SUBMIT on surveillance: it had no check at all; it submits only a surveillance not yet submitted.
--   Both: the Final Submit of an NC reply counts once per round: a second one wrote another line and moved the reply's date.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50306, '0306 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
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
    (N'dbo.SP_APP_MSME_FINAL_SUBMIT', 1,
     N'update MsmeHistory set ZedId=concat(ZedId,''_DEL'') WHERE ZedId=@ZedId and CertificationType=@CertificationType and StatusType=''BasicInfoStatus''',
     N'-- V4 0306: only a call that submits puts the earlier line aside (below)', 1),
    (N'dbo.SP_APP_MSME_FINAL_SUBMIT', 2,
     N'IF @@ROWCOUNT = 0 RETURN;   -- V4 0116: already submitted (a double tap): no second history row or allotment',
     N'IF @@ROWCOUNT = 0 RETURN;   -- V4 0116: already submitted (a double tap): no second history row or allotment
		update MsmeHistory set ZedId=concat(ZedId,''_DEL'') WHERE ZedId=@ZedId and CertificationType=@CertificationType and StatusType=''BasicInfoStatus''', 1);
ELSE
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_APP_MSME_FINAL_SUBMIT', 1,
     N'UPDATE MsmeCertifications set CertificationStatus=2, EvidenceSubmissionDate=getdate(),CertificationStatusDate=getdate() where ZedId=@ZedId and Certification=@CertificationType',
     N'-- V4 0306: submitted above', 1),
    (N'dbo.SP_APP_MSME_FINAL_SUBMIT', 2,
     N'INSERT INTO AdditionalSupportQuestions(',
     N'UPDATE MsmeCertifications set CertificationStatus=2, EvidenceSubmissionDate=getdate(),CertificationStatusDate=getdate() where ZedId=@ZedId and Certification=@CertificationType AND ISNULL(CertificationStatus, 1) <= 1
		IF @@ROWCOUNT = 0 RETURN;   -- V4 0306: already submitted: no second history row or answers
		INSERT INTO AdditionalSupportQuestions(', 1);
-- The NC reply, the same text on both: the round is answered once, in one statement.
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_APP_MSME_FINAL_SUBMIT', 3,
 N'UPDATE MsmeCertifications set NcStatus=2, EvidenceSubmissionDate=getdate(),CertificationStatusDate=getdate() where ZedId=@ZedId and Certification=@CertificationType',
 N'UPDATE MsmeCertifications set NcStatus=2, EvidenceSubmissionDate=getdate(),CertificationStatusDate=getdate(),
			Nc1Status=CASE WHEN @NcCount=1 THEN 2 ELSE Nc1Status END, Nc2Status=CASE WHEN @NcCount=2 THEN 2 ELSE Nc2Status END,
			Nc3Status=CASE WHEN @NcCount=3 THEN 2 ELSE Nc3Status END, Nc4Status=CASE WHEN @NcCount=4 THEN 2 ELSE Nc4Status END,
			Nc5Status=CASE WHEN @NcCount=5 THEN 2 ELSE Nc5Status END
		where ZedId=@ZedId and Certification=@CertificationType
			AND ISNULL(CASE @NcCount WHEN 1 THEN Nc1Status WHEN 2 THEN Nc2Status WHEN 3 THEN Nc3Status WHEN 4 THEN Nc4Status WHEN 5 THEN Nc5Status END, 0) <> 2
		IF @@ROWCOUNT = 0 RETURN;   -- V4 0306: this NC is already answered: no second history row, the dates stay', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_FINAL_SUBMIT', @Marker = N'V4 0306';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
