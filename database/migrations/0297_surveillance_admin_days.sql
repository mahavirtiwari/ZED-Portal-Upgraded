-- V4 0297 (2026-12-29, the user's rule 18: "Please follow the admin setting. If we have added 30 days for NC closure, you follow
-- that date ... If they have not paid in the defined time period, application will be suspended, and the last limit it will be
-- withdrawn. If he applied on last date, give him 30 or 60 days, whatever listed in admin accordingly. ... If applicant has not
-- completed first surveillance, there will be no option for second surveillance. Automatically the certificate will be withdrawn
-- and he has to apply for the recertification."). ZEDCS_V2_LIVE and ZED_SURVEILLANCE, after 0210 and 0214. Safe to re-run: each
-- procedure is edited once (marker 'V4 0297') and the repair changes nothing the second time.
--
-- ZED_SURVEILLANCE
--   SP_ASSESSMENT_RA_FINAL_SUBMIT      an NC raised in a surveillance visit is due "raised + the Admin's NC days", in full. Before,
--                                      0210's limit (the next round's due date, or the certificate's end in the last round) cut the
--                                      days short, and an NC raised after it was past its date at once. NCs already raised keep
--                                      their date. (The desktop's NC, SP_ASSESSMENT_DA_FINAL_SUBMIT, had no limit.)
--   SP_MONITORING_REJECT_FINAL_SUBMIT  a rejected surveillance withdraws the certificate (as before) and opens the re-certification
--                                      for a level certified at the desktop only too (Bronze had none), unless the unit holds
--                                      a higher certificate, whose own renewal the flag belongs to.
-- ZEDCS_V2_LIVE
--   SP_V4_LEVEL_SURVEILLANCE_SCHEDULE  the withdrawal comes the day after the last day of the Admin's days: the unit may still apply
--                                      on that last day (the job runs at night, so the last day was lost). The re-certification
--                                      opens for every level (ZED-X and the levels the Admin adds had none), and the mail says so.
--                                      The suspension mail asks to apply in the days, no longer to complete the assessment in them.
--   Repair: units whose current certificate was withdrawn for its surveillance and that got no re-certification.
--   Unchanged: the second surveillance opens only once the first is completed; a unit that paid is never suspended or withdrawn
--   by the schedule while its assessment runs; the months, days and "Suspension" choice are the Admin's.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50297, '0297 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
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
(N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1,
 N'NcFinalClosureDt = CASE WHEN DATEADD(DAY, @NcDays, GETDATE()) < @MaxSchemeDeadline THEN DATEADD(DAY, @NcDays, GETDATE()) ELSE ISNULL(@MaxSchemeDeadline, DATEADD(DAY, @NcDays, GETDATE())) END /* V4 0210 */',
 N'NcFinalClosureDt = DATEADD(DAY, @NcDays, GETDATE()) /* V4 0210; V4 0297: the Admin''s NC days in full */', 1),

-- (Put before the old line, which stays as it is: 0174 looks for it on every run.)
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 1,
 N'IF (@CertificationType IN (''Silver'', ''Gold'') OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')',
 N'IF NOT (@CertificationType IN (''Silver'', ''Gold'') OR ISNULL(dbo.FN_V4_LEVEL_MODE(@CertificationType), '''') = ''Site'')   /* V4 0297: the other levels (Bronze at the desktop) too, not under a higher certificate */
					AND NOT EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications X
						JOIN ZEDCS_V2_LIVE.dbo.SectionTypes TX ON TX.SectionType = X.Certification AND TX.IsCertificationLevel = 1
						WHERE X.ZedId = @ZedId AND (X.CertificationStatus = 16 OR (X.CertificationStatus = 6 AND X.DaCertificateNo IS NOT NULL))
							AND ISNULL(TX.OrderNo, 0) > (SELECT ISNULL(MAX(T.OrderNo), 0) FROM ZEDCS_V2_LIVE.dbo.SectionTypes T WHERE T.SectionType = @CertificationType AND T.IsCertificationLevel = 1))
					EXEC ZEDCS_V2_LIVE.[dbo].[SP_JOB_ENABLE_FOR_RE_CERTIFICATION] @ZedId, @CertificationType, ''ReCertification Enabled due to Surveillance Rejection (NC Docs)'';

				IF (@CertificationType IN (''Silver'', ''Gold'') OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')', 1),

(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 1,
 N'IF @stepDate IS NOT NULL AND @stepDate <= @d SET @step = 4;     -- withdrawal',
 N'IF @stepDate IS NOT NULL AND @stepDate < @d SET @step = 4;     -- withdrawal (V4 0297: the unit may still apply on the last day)', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 2,
 N'IF @Legacy = 1 AND OBJECT_ID(''dbo.SP_JOB_ENABLE_FOR_RE_CERTIFICATION'', ''P'') IS NOT NULL',
 N'IF OBJECT_ID(''dbo.SP_JOB_ENABLE_FOR_RE_CERTIFICATION'', ''P'') IS NOT NULL   -- V4 0297: every level', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 3,
 N'N'' certification has not been completed after the suspension. Your certification is therefore <b>withdrawn</b>.</p>'',',
 N'N'' certification was not applied for in the time given after the suspension. Your certification is therefore <b>withdrawn</b>.</p>'',
                        N''<p>To be certified again, please sign in to the ZED portal and apply for re-certification from your dashboard.</p>'',', 1),
-- Applying (paying) by the last day is enough; the assessment then has its own days.
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 4,
 N'<p>To revoke the suspension, apply for and complete the surveillance assessment within '',',
 N'<p>To revoke the suspension, apply for the surveillance assessment within '',', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 5,
 N'N'' days. Failure to do so will lead to withdrawal of the certification.</p>',
 N'N'' days and complete it. If you do not apply in this time, the certification will be withdrawn.</p>', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 6,
 N'N'' was not completed within '', @Withdraw,',
 N'N'' was not applied for within '', @Withdraw,', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 7,
 N'+ N'' not completed'' END',
 N'+ N'' not applied for'' END', 1);
GO
IF DB_NAME() = N'ZED_SURVEILLANCE'
BEGIN
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', @Marker = N'V4 0297';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', @Marker = N'V4 0297';
END
ELSE
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', @Marker = N'V4 0297';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
-- The repair: the unit's own record (not a copy kept as ZedId_x), certified, withdrawn with a history line, nothing higher certified, and
-- no re-certification of any level open. SP_JOB_ENABLE_FOR_RE_CERTIFICATION writes the unit's history itself.
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'   -- dynamic: ZED_SURVEILLANCE has no such columns to compile it with
    DECLARE @Unit varchar(50), @Level varchar(50), @n int = 0;
    DECLARE w CURSOR LOCAL STATIC FOR
        SELECT C.ZedId, C.Certification
        FROM dbo.MsmeCertifications C
        JOIN dbo.SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
        JOIN dbo.MsmeBasicInformation B ON B.ZedId = C.ZedId
        WHERE C.CertificationPhase = ''WITHDRAWN'' AND CHARINDEX(''_'', C.ZedId) = 0 AND ISNULL(B.ReCertification, 0) = 0
          AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL))
          AND EXISTS (SELECT 1 FROM dbo.CertificationPhaseChangeHistory H WHERE H.ZedId = C.ZedId AND H.Certification = C.Certification AND H.NewPhase = ''WITHDRAWN'')
          AND NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications X JOIN dbo.SectionTypes TX ON TX.SectionType = X.Certification AND TX.IsCertificationLevel = 1
                          WHERE X.ZedId = C.ZedId AND ISNULL(TX.OrderNo, 0) > ISNULL(T.OrderNo, 0)
                            AND (X.CertificationStatus = 16 OR (X.CertificationStatus = 6 AND X.DaCertificateNo IS NOT NULL)));
    OPEN w; FETCH NEXT FROM w INTO @Unit, @Level;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        EXEC dbo.SP_JOB_ENABLE_FOR_RE_CERTIFICATION @Unit, @Level, ''ReCertification Enabled due to Certificate Withdrawal'';
        SET @n += 1;
        FETCH NEXT FROM w INTO @Unit, @Level;
    END
    CLOSE w; DEALLOCATE w;
    PRINT CONCAT(DB_NAME(), N'': 0297 re-certification opened for '', @n, N'' withdrawn unit(s) that had none.'');';
PRINT CONCAT(DB_NAME(), N': 0297 surveillance on the Admin''s days is in place.');
GO
