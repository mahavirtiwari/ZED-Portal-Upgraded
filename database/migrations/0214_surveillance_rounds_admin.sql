-- V4 0214 (2026-12-18, Admin review S2 / S3 / S6 / S9 / S10): the surveillance rounds follow Admin -> Certification Levels.
-- ZEDCS_V2_LIVE only. Safe to re-run: each procedure is edited once (marker 'V4 0214'); nothing else is changed by the script.
--   SP_MSME_GET_DETAILS ({Level}DashboardSurStatus)  a round 3 to 5 (Admin's count) can be applied and paid on the web and in
--       the app, as rounds 1 and 2 (S2: EnableSurveillance1 1 or 2 only).
--   SP_V4_LEVEL_SURVEILLANCE_SCHEDULE
--     * the next round opens once the round before is certified as the level's surveillance ends: 16 (site, remote) or 6 with
--       its desktop certificate (S3: Bronze rounds end at 6 and never got round 2), with no fixed "3 months after" (S10);
--     * the notice writes the round's due date from the Admin values for every level (the legacy levels kept the date stored
--       at certification), and every run brings the stored due dates of the rounds not opened yet in line with the Admin
--       values (S6: shown on the lists, Verify and the reports; the staff "Edit surveillance date" is removed, see the
--       Registered MSMEs page);
--     * a reminder or a suspension comes no sooner than the reminder interval after the round's last mail, so a unit whose
--       steps are late (a level switched on again, a level with no start date: S9) is not sent its notice, reminders and
--       suspension on following days.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50214, '0214_surveillance_rounds_admin runs on ZEDCS_V2_LIVE only.', 1;
IF OBJECT_ID(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE') IS NULL
    THROW 50214, 'Run 0042 first.', 1;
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
(N'dbo.SP_MSME_GET_DETAILS', 1, N'(EnableSurveillance1=1 OR EnableSurveillance1=2)', N'(EnableSurveillance1 BETWEEN 1 AND 5 /* V4 0214 */)', 3),

(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 1,
 N'-- (and, from the second round on, the earlier round was certified at least 3 months before, as the legacy job).',
 N'-- (and, from the second round on, the earlier round was certified: 16, or 6 with its desktop certificate. V4 0214).', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 2,
 N'SELECT TOP (1) S.CertificationStatus, S.CertificationStatusDate FROM',
 N'SELECT TOP (1) S.CertificationStatus, S.CertificationStatusDate, S.DaCertificateNo FROM', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 3,
 N'WHERE L.CertificationStatus = 16 AND L.CertificationStatusDate <= DATEADD(MONTH, -3, @now))',
 N'WHERE L.CertificationStatus = 16 OR (L.CertificationStatus = 6 AND L.DaCertificateNo IS NOT NULL))', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 4,
 N'SET @due = DATEADD(MONTH, @First + (@r - 1) * @Interval, @CertDate);',
 N'SET @due = DATEADD(MONTH, @First + (@r - 1) * @Interval, @CertDate);
            -- V4 0214 (S9): the round''s last notice or reminder actually sent; the next mail or the suspension not sooner than
            -- the reminder interval after it.
            SET @lastMail = (SELECT CAST(MAX(H.CreatedDate) AS date) FROM dbo.SurveillanceAutoMailHistory H
                             WHERE H.ZedId = @ZedId AND H.Certification = @Cert AND ISNULL(H.SurveillanceNo, 1) = @r AND H.MailType IN (''APPLY'', ''REMINDER''));', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 5,
 N'IF @k >= 1 AND @k <= @Rem AND @d >= DATEADD(MONTH, @k * @RemEvery, DATEADD(MONTH, -@Notice, @due))',
 N'IF @k >= 1 AND @k <= @Rem AND @d >= DATEADD(MONTH, @k * @RemEvery, DATEADD(MONTH, -@Notice, @due))
                       AND (@lastMail IS NULL OR @d >= DATEADD(MONTH, CASE WHEN @RemEvery >= 1 THEN @RemEvery ELSE 1 END, @lastMail))', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 6,
 N'ELSE IF @Phase = ''ACTIVE'' AND @d >= DATEADD(MONTH, @Suspend, @due) AND (@SuspendRounds IS NULL OR @r <= @SuspendRounds)',
 N'ELSE IF @Phase = ''ACTIVE'' AND @d >= DATEADD(MONTH, @Suspend, @due) AND (@SuspendRounds IS NULL OR @r <= @SuspendRounds)
                         AND (@lastMail IS NULL OR @d >= DATEADD(MONTH, CASE WHEN @RemEvery >= 1 THEN @RemEvery ELSE 1 END, @lastMail))', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 7,
 N'-- The legacy levels keep the due dates set when they were certified.',
 N'-- V4 0214 (S6): the due date from the Admin values, every level.', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 8,
 N'FirstSurveDueDate = CASE WHEN @r = 1 AND (@Legacy = 0 OR FirstSurveDueDate IS NULL) THEN @due ELSE FirstSurveDueDate END,',
 N'FirstSurveDueDate = CASE WHEN @r = 1 THEN @due ELSE FirstSurveDueDate END,', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 9,
 N'SecondSurveDueDate = CASE WHEN @r = 2 AND (@Legacy = 0 OR SecondSurveDueDate IS NULL) THEN @due ELSE SecondSurveDueDate END',
 N'SecondSurveDueDate = CASE WHEN @r = 2 THEN @due ELSE SecondSurveDueDate END', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 10,
 N'CLOSE lv; DEALLOCATE lv;',
 N'CLOSE lv; DEALLOCATE lv;
    DECLARE @lastMail date;   -- V4 0214

    -- V4 0214 (S6): the stored due dates of the rounds not opened yet follow the Admin values (lists, Verify, reports).
    IF @DryRun = 0
        UPDATE C SET
            FirstSurveDueDate = CASE WHEN ISNULL(C.EnableSurveillance1, 0) < 1 THEN DATEADD(MONTH, L.First, CAST(W.CertDate AS datetime)) ELSE C.FirstSurveDueDate END,
            SecondSurveDueDate = CASE WHEN ISNULL(C.EnableSurveillance1, 0) < 2 THEN CASE WHEN L.Cnt >= 2 THEN DATEADD(MONTH, L.First + L.Interval, CAST(W.CertDate AS datetime)) END
                                      ELSE C.SecondSurveDueDate END
        FROM dbo.MsmeCertifications C
        JOIN @Work W ON W.ZedId = C.ZedId AND W.Certification = C.Certification
        JOIN @Levels L ON L.Code = W.Certification
        WHERE C.CertificationStatusDate IS NOT NULL AND CAST(C.CertificationStatusDate AS date) = W.CertDate
          AND ((ISNULL(C.EnableSurveillance1, 0) < 1 AND (C.FirstSurveDueDate IS NULL OR C.FirstSurveDueDate <> DATEADD(MONTH, L.First, CAST(W.CertDate AS datetime))))
            OR (ISNULL(C.EnableSurveillance1, 0) < 2 AND ISNULL(C.SecondSurveDueDate, ''19000101'')
                    <> ISNULL(CASE WHEN L.Cnt >= 2 THEN DATEADD(MONTH, L.First + L.Interval, CAST(W.CertDate AS datetime)) END, ''19000101'')));', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_GET_DETAILS', @Marker = N'V4 0214';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', @Marker = N'V4 0214';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0214 surveillance rounds from the Admin values are in place.');
GO
