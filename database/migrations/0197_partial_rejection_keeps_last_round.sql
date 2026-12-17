-- V4 0197 (2026-12-17, certification test, Bronze ZEDMSME998371 Desktop + Onsite through NC 5 to partial rejection: "NcCount becomes 6
-- after the round-5 submit, with NcStatus 1, as if a sixth round started"). Runs on ZEDCS_V2_LIVE. Edits four procedures; safe to
-- re-run (an edited procedure is left as it is; the row correction finds nothing the second time).
--
-- A partial rejection keeps the NC round that was reviewed last: NcCount stays at the level's last round (Admin → Certification
-- Levels, FN_V4_NC_ROUNDS) and NcStatus stays as the unit's reply left it. Before, the final submits moved NcCount to rounds + 1 with
-- NcStatus 1 and the NC closure job wrote NcCount 6, so pages and lists showed an "NC 6" that was never raised.
--   SP_ASSESSMENT_RA_FINAL_SUBMIT          the site's last round with items still No: status 17 and the status date only
--   SP_ASSESSMENT_DA_FINAL_SUBMIT          the desktop's last round: status 7, the status date and the remarks only
--   SP_ASSESSMENT_DA_AUTO_REJECT           an NC not closed by its date: status 7 / 17, NcCount kept
--   SP_MONITORING_SEND_BACK_TO_ASSESSOR    a partial rejection is sent back from NC 1 on too (a level with one NC round); the round
--                                          sent back to is read from the Nc{n}Status flags, as before
-- The portal's review rules accept NC 1-6 at 7 / 17 (ReviewRules.IsRejectedRound): rows written before this migration keep working.
-- ZED_SURVEILLANCE keeps its own procedures and their rounds + 1 (not edited here).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50190, '0197 runs on ZEDCS_V2_LIVE.', 1;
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
        THROW 50190, @msg, 1;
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
            THROW 50191, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50194, @msg, 1;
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
        THROW 50192, @msg, 1;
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
        THROW 50193, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

-- The final submits: @NcCount is still moved past the last round in the variable (the procedure's later steps test it: status 7 / 17
-- and the "Assessor Rejected" history), but the row keeps its round and NcStatus.
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1,
 N'UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate()  where ZedId=@ZedId AND Certification=@CertificationType',
 N'IF @NcCount > @NcRounds   -- V4 0197 last round: the partial rejection keeps the round reviewed (no NC n+1, NcStatus as it was)
				UPDATE MsmeCertifications set CertificationStatusDate=getdate() where ZedId=@ZedId AND Certification=@CertificationType
			ELSE
				UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate() where ZedId=@ZedId AND Certification=@CertificationType', 1),
(N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', 1,
 N'UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate(),AssessorRemarks=@AssessorRemarks  where ZedId=@ZedId AND Certification=@CertificationType',
 N'IF @NcCount > @NcRounds   -- V4 0197 last round: the partial rejection keeps the round reviewed (no NC n+1, NcStatus as it was)
				UPDATE MsmeCertifications set CertificationStatusDate=getdate(),AssessorRemarks=@AssessorRemarks where ZedId=@ZedId AND Certification=@CertificationType
			ELSE
				UPDATE MsmeCertifications set NcStatus=1,NcCount=@NcCount,CertificationStatusDate=getdate(),AssessorRemarks=@AssessorRemarks where ZedId=@ZedId AND Certification=@CertificationType', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 1,
 N'UPDATE C set NcCount=6, CertificationStatus=CASE',
 N'UPDATE C set /* V4 0197 last round: NcCount kept */ CertificationStatus=CASE', 1),
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', 1,
 N'WHEN @NcNumber BETWEEN 2 AND 6 AND @CertiStatus IN (7, 17) THEN 1',
 N'WHEN @NcNumber BETWEEN 1 AND 6 AND @CertiStatus IN (7, 17) THEN 1   -- V4 0197 last round: a partial rejection keeps its round (NC 1 on)', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', @Marker = N'V4 0197 last round';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', @Marker = N'V4 0197 last round';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', @Marker = N'V4 0197 last round';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', @Marker = N'V4 0197 last round';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO

-- The partial rejections written before: NcCount back to the last round the flags show (the round the send back returns to).
UPDATE C SET NcCount = R.LastRound
FROM dbo.MsmeCertifications C
CROSS APPLY (SELECT CASE WHEN ISNULL(C.Nc5Status, 0) <> 0 THEN 5 WHEN ISNULL(C.Nc4Status, 0) <> 0 THEN 4 WHEN ISNULL(C.Nc3Status, 0) <> 0 THEN 3
                         WHEN ISNULL(C.Nc2Status, 0) <> 0 THEN 2 WHEN ISNULL(C.Nc1Status, 0) <> 0 THEN 1 ELSE 0 END AS LastRound) R
WHERE C.CertificationStatus IN (7, 17) AND CHARINDEX('_', C.ZedId) = 0 AND R.LastRound >= 1 AND C.NcCount > R.LastRound;
PRINT CONCAT(DB_NAME(), N': ', @@ROWCOUNT, N' partial rejection(s) moved back to their last NC round.');
GO
