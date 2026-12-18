-- database\migrations\0208_certificate_status_reason.sql  (ZEDCS_V2_LIVE, then ZED_SURVEILLANCE). Safe to re-run.
--
-- 2026-12-18 (the user, certificate verification page): "if suspension is there, reason should also be clear why it is
-- suspended. Withdrawal also reason should be there." The public page of a certificate's QR code (/Verify/{BC|SC|GC|XC}/{code})
-- shows the reason and the date of a suspension or withdrawal. Before, no writer kept a reason: the V4 schedule wrote a
-- MsmeHistory line, the legacy Silver / Gold jobs only a mail row, the surveillance rejection a line in ZED_SURVEILLANCE.
--
-- ZEDCS_V2_LIVE:
--   dbo.CertificationPhaseChangeHistory (the legacy table of phase changes: ZedId, Certification, OldPhase, NewPhase, ChangeDate)
--       gets Reason nvarchar(500). Every writer of a SUSPENDED / WITHDRAWN phase adds a row with the reason; the page reads the
--       newest row of the record's current phase.
--   SP_V4_LEVEL_SURVEILLANCE_SCHEDULE (every level's surveillance, 0037): the suspension ("Surveillance n was due by <date> and
--       was not applied for.") and the withdrawal ("Surveillance n was not completed within <d> days of the suspension.").
--   The legacy jobs SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION / _WITHDRAW and SP_JOB_FOR_SUSPENDING_ZEDIDS_IN_SURVEILLANCE
--       (switched off by Zed.Jobs, kept in step): the same reasons without the date. Edited only where their text is the
--       reviewed one (else left as they are, with a message).
--   The certificates suspended or withdrawn before this get their row once, from the mails sent (SurveillanceAutoMailHistory)
--       or the surveillance rejection (ZED_SURVEILLANCE.dbo.MsmeHistory, 'Unit Rejected due to NCs'), whichever is newer.
-- ZED_SURVEILLANCE:
--   SP_MONITORING_REJECT_FINAL_SUBMIT (a surveillance rejected because its non-conformities were not closed withdraws main's
--       certificate): the row "The surveillance assessment was rejected: its non-conformities were not closed in time."
-- Pattern edits of the live definitions (the marker "V4 0208").
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50208, '0208 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO

IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
BEGIN
    IF OBJECT_ID(N'dbo.CertificationPhaseChangeHistory', N'U') IS NULL
        CREATE TABLE dbo.CertificationPhaseChangeHistory (
            Id int IDENTITY(1,1) NOT NULL PRIMARY KEY,
            ZedId varchar(50) NULL,
            Certification varchar(50) NULL,
            OldPhase varchar(50) NULL,
            NewPhase varchar(50) NULL,
            ChangeDate datetime NULL CONSTRAINT DF_CertificationPhaseChangeHistory_ChangeDate DEFAULT (GETDATE()));
    IF COL_LENGTH(N'dbo.CertificationPhaseChangeHistory', N'Reason') IS NULL
        ALTER TABLE dbo.CertificationPhaseChangeHistory ADD Reason nvarchar(500) NULL;
END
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

-- Each text is one line of the definition; the phase update stays as it was, the history row comes with it.
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 1,
 N'UPDATE dbo.MsmeCertifications SET CertificationPhase = ''SUSPENDED'' WHERE ZedId = @ZedId AND Certification = @Cert;',
 N'INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)   /* V4 0208: the reason of the suspension */
                    VALUES (@ZedId, @Cert, @Phase, ''SUSPENDED'', @now, CONCAT(N''Surveillance '', @r, N'' was due by '', FORMAT(@due, ''d MMMM yyyy''), N'' and was not applied for.''));
                    UPDATE dbo.MsmeCertifications SET CertificationPhase = ''SUSPENDED'' WHERE ZedId = @ZedId AND Certification = @Cert;', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 2,
 N'UPDATE dbo.MsmeCertifications SET CertificationPhase = ''WITHDRAWN'' WHERE ZedId = @ZedId AND Certification = @Cert;',
 N'INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)   /* V4 0208: the reason of the withdrawal */
                    VALUES (@ZedId, @Cert, @Phase, ''WITHDRAWN'', @now, CONCAT(N''Surveillance '', @r, N'' was not completed within '', @Withdraw, N'' days of the suspension.''));
                    UPDATE dbo.MsmeCertifications SET CertificationPhase = ''WITHDRAWN'' WHERE ZedId = @ZedId AND Certification = @Cert;', 1),
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION', 1,
 N'UPDATE MsmeCertifications SET CertificationPhase=''SUSPENDED''  WHERE ZedId = @ZedId AND Certification = @Certification',
 N'INSERT INTO CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)   /* V4 0208: the reason of the suspension */
		SELECT ZedId, Certification, CertificationPhase, ''SUSPENDED'', GETDATE(), CONCAT(N''Surveillance '', ISNULL(@DetectedSurvNo, 1), N'' was not applied for by its due date.'')
		FROM MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification
		UPDATE MsmeCertifications SET CertificationPhase=''SUSPENDED''  WHERE ZedId = @ZedId AND Certification = @Certification', 1),
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_WITHDRAW', 1,
 N'UPDATE MsmeCertifications SET CertificationPhase=''WITHDRAWN''  WHERE ZedId = @ZedId AND Certification = @Certification',
 N'INSERT INTO CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)   /* V4 0208: the reason of the withdrawal */
		SELECT ZedId, Certification, CertificationPhase, ''WITHDRAWN'', GETDATE(), CONCAT(N''Surveillance '', ISNULL(@DetectedSurvNo, 1), N'' was not completed after the suspension.'')
		FROM MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification
		UPDATE MsmeCertifications SET CertificationPhase=''WITHDRAWN''  WHERE ZedId = @ZedId AND Certification = @Certification', 1),
(N'dbo.SP_JOB_FOR_SUSPENDING_ZEDIDS_IN_SURVEILLANCE', 1,
 N'SELECT ZedId, Certification, OldPhase, ''SUSPENDED/WITHDRAWN'' FROM @Updated;',
 N'SELECT ZedId, Certification, OldPhase, ''SUSPENDED/WITHDRAWN'' FROM @Updated WHERE 1 = 0;
	INSERT INTO CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, Reason)   /* V4 0208: the phase and its reason (the row above adds none) */
	SELECT ZedId, Certification, OldPhase, CASE WHEN OldPhase = ''SUSPENDED'' THEN ''WITHDRAWN'' ELSE ''SUSPENDED'' END,
	       CASE WHEN OldPhase = ''SUSPENDED'' THEN N''The surveillance was not completed after the suspension.'' ELSE N''The surveillance was not applied for by its due date.'' END
	FROM @Updated;', 1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 1,
 N'update ZEDCS_V2_LIVE.dbo.MsmeCertifications set CertificationPhase = ''WITHDRAWN'' where  ZedId=@ZedId and Certification=@CertificationType',
 N'insert into ZEDCS_V2_LIVE.dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)   /* V4 0208: the reason of the withdrawal */
				select ZedId, Certification, CertificationPhase, ''WITHDRAWN'', getdate(), N''The surveillance assessment was rejected: its non-conformities were not closed in time.''
				from ZEDCS_V2_LIVE.dbo.MsmeCertifications where ZedId=@ZedId and Certification=@CertificationType
				update ZEDCS_V2_LIVE.dbo.MsmeCertifications set CertificationPhase = ''WITHDRAWN'' where  ZedId=@ZedId and Certification=@CertificationType', 1);
GO

IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
BEGIN
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', @Marker = N'V4 0208';
    -- The legacy jobs (switched off): kept in step where their text is the reviewed one.
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION', @Marker = N'V4 0208', @Optional = 1;
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_WITHDRAW', @Marker = N'V4 0208', @Optional = 1;
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_FOR_SUSPENDING_ZEDIDS_IN_SURVEILLANCE', @Marker = N'V4 0208', @Optional = 1;
END
ELSE
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', @Marker = N'V4 0208';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO

-- The certificates already suspended or withdrawn: one row each with the reason found (once; a re-run adds none).
IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)
    SELECT C.ZedId, C.Certification, NULL, P.Phase,
           CASE WHEN R.On_ IS NOT NULL AND (M.On_ IS NULL OR R.On_ >= M.On_) THEN R.On_ ELSE M.On_ END,
           CASE WHEN R.On_ IS NOT NULL AND (M.On_ IS NULL OR R.On_ >= M.On_)
                THEN N''The surveillance assessment was rejected: its non-conformities were not closed in time.''
                WHEN P.Phase = ''SUSPENDED'' THEN CONCAT(N''Surveillance '', ISNULL(M.Round, 1), N'' was not applied for by its due date.'')
                ELSE CONCAT(N''Surveillance '', ISNULL(M.Round, 1), N'' was not completed after the suspension.'') END
    FROM dbo.MsmeCertifications C
    CROSS APPLY (SELECT UPPER(LTRIM(RTRIM(C.CertificationPhase))) AS Phase) P
    OUTER APPLY (SELECT TOP (1) H.CreatedDate AS On_, H.SurveillanceNo AS Round FROM dbo.SurveillanceAutoMailHistory H
                 WHERE H.ZedId = C.ZedId AND H.Certification = C.Certification
                   AND H.MailType IN (CASE WHEN P.Phase = ''SUSPENDED'' THEN ''SUSPENSION'' ELSE ''WITHDRAWAL'' END,
                                      CASE WHEN P.Phase = ''SUSPENDED'' THEN ''SUSPENDED'' ELSE ''WITHDRAWN'' END)
                 ORDER BY H.CreatedDate DESC, H.Id DESC) M
    OUTER APPLY (SELECT TOP (1) S.CreatedDate AS On_ FROM ZED_SURVEILLANCE.dbo.MsmeHistory S
                 WHERE P.Phase = ''WITHDRAWN'' AND S.ZedId = C.ZedId AND S.CertificationType = C.Certification
                   AND S.StatusType = ''Unit Rejected due to NCs''
                 ORDER BY S.CreatedDate DESC) R
    WHERE P.Phase IN (''SUSPENDED'', ''WITHDRAWN'') AND (M.On_ IS NOT NULL OR R.On_ IS NOT NULL)
      AND NOT EXISTS (SELECT 1 FROM dbo.CertificationPhaseChangeHistory X
                      WHERE X.ZedId = C.ZedId AND X.Certification = C.Certification AND X.NewPhase = P.Phase AND X.Reason IS NOT NULL);';
GO
