-- V4 0198 (2026-12-17, certification test, Bronze ZEDMSME998371: the NC 1 reply date passed). Runs on ZEDCS_V2_LIVE. Safe to re-run
-- (an edited procedure is left as it is).
--
-- 1. NcCount 6 stays the legacy marker of a partial rejection ("past the NC rounds"; ZEDCS review's correction of 0197's first
--    version): on a database where 0197's first version kept NcCount at the last round, SP_ASSESSMENT_RA_FINAL_SUBMIT,
--    SP_ASSESSMENT_DA_FINAL_SUBMIT and SP_ASSESSMENT_DA_AUTO_REJECT write NcCount 6 again (elsewhere they already do: "already
--    edited" is printed). Found by the text itself, not by a marker, so a later run of that first version is undone too.
--    The pages read the round of a partial rejection from the Nc{n}Status flags. Rows that version moved back keep their round.
-- 2. SP_ASSESSMENT_DA_AUTO_REJECT's history line read as a final rejection ("Auto Rejected On December 17, 2026"): it now says
--    "Partially rejected on December 17, 2026: NC 1 not answered by December 16, 2026". The StatusType is kept (the rejection
--    report, the TAT and partial rejection date queries read it).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50195, '0198 runs on ZEDCS_V2_LIVE.', 1;
GO

IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400)
AS
-- Each edit's text must be found the expected number of times; at least one change is required.
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50195, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        IF @expect <> -1 AND @count <> @expect
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ', @expect,
                N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50196, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50199, @msg, 1;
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
        THROW 50197, @msg, 1;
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
        THROW 50198, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

-- 1. NcCount 6 back, by the text itself: wherever 0197's first version is found, whatever else the procedure carries (the marker
--    of each undo is the original text, so a procedure that never had 0197's first version is left as it is).
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1,
 N'IF @NcCount > @NcRounds   -- V4 0197 last round: the partial rejection keeps the round reviewed (no NC n+1, NcStatus as it was)
				UPDATE MsmeCertifications set CertificationStatusDate=getdate() where ZedId=@ZedId AND Certification=@CertificationType
			ELSE
				UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate() where ZedId=@ZedId AND Certification=@CertificationType',
 N'UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate()  where ZedId=@ZedId AND Certification=@CertificationType', 1),
(N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', 1,
 N'IF @NcCount > @NcRounds   -- V4 0197 last round: the partial rejection keeps the round reviewed (no NC n+1, NcStatus as it was)
				UPDATE MsmeCertifications set CertificationStatusDate=getdate(),AssessorRemarks=@AssessorRemarks where ZedId=@ZedId AND Certification=@CertificationType
			ELSE
				UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate(),AssessorRemarks=@AssessorRemarks where ZedId=@ZedId AND Certification=@CertificationType',
 N'UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate(),AssessorRemarks=@AssessorRemarks  where ZedId=@ZedId AND Certification=@CertificationType', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 1,
 N'UPDATE C set /* V4 0197 last round: NcCount kept */ CertificationStatus=CASE',
 N'UPDATE C set NcCount=6, CertificationStatus=CASE', 1);
-- The first version's text has the line ends of the checkout that ran it (LF or CR LF): both are looked for.
UPDATE #V4_EDITS SET Expect = -1 WHERE CHARINDEX(NCHAR(10), Find) > 0;
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect)
SELECT Obj, Seq + 10, REPLACE(Find, NCHAR(13) + NCHAR(10), NCHAR(10)), Replacement, -1 FROM #V4_EDITS WHERE CHARINDEX(NCHAR(10), Find) > 0
UNION ALL
SELECT Obj, Seq + 20, REPLACE(REPLACE(Find, NCHAR(13) + NCHAR(10), NCHAR(10)), NCHAR(10), NCHAR(13) + NCHAR(10)), Replacement, -1 FROM #V4_EDITS WHERE CHARINDEX(NCHAR(10), Find) > 0;
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT',
    @Marker = N'UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate()  where ZedId=@ZedId AND Certification=@CertificationType';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT',
    @Marker = N'UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate(),AssessorRemarks=@AssessorRemarks  where ZedId=@ZedId AND Certification=@CertificationType';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', @Marker = N'UPDATE C set NcCount=6, CertificationStatus=CASE';
GO
DELETE #V4_EDITS;
GO

-- 2. The closure job's history line.
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 1,
 N'DECLARE @Due TABLE (Id int PRIMARY KEY, ZedId varchar(50), Certification varchar(50), CertificationStatus int);',
 N'DECLARE @Due TABLE (Id int PRIMARY KEY, ZedId varchar(50), Certification varchar(50), CertificationStatus int, NcCount int, NcFinalClosureDt datetime);', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 2,
 N'INSERT @Due (Id, ZedId, Certification, CertificationStatus)',
 N'INSERT @Due (Id, ZedId, Certification, CertificationStatus, NcCount, NcFinalClosureDt)', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 3,
 N'SELECT Id, ZedId, Certification, CertificationStatus FROM dbo.MsmeCertifications',
 N'SELECT Id, ZedId, Certification, CertificationStatus, NcCount, NcFinalClosureDt FROM dbo.MsmeCertifications', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 4,
 N'select ZedId,concat(''Auto Rejected On '',FORMAT(getdate(), ''MMMM d, yyyy'')),getdate(),Certification,',
 N'select ZedId,concat(''Partially rejected on '',FORMAT(getdate(), ''MMMM d, yyyy''),'': NC '',NcCount,'' not answered by '',FORMAT(NcFinalClosureDt, ''MMMM d, yyyy'')),getdate(),Certification, /* V4 0198 partial rejection line */', 1);;
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', @Marker = N'V4 0198 partial rejection line';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
