-- V4 0210 (2026-12-18, Admin review S1): the surveillance NC deadline follows Admin -> Certification Levels. ZED_SURVEILLANCE only.
-- Safe to re-run: the function is CREATE OR ALTER, each procedure is edited once (marker 'V4 0210'), the repair touches only the
-- records it was written for (rejected before this migration first ran, by the fixed deadline) and changes nothing the second time.
--
-- Before: the payment procedures (gateway, manual, manual with info) gave a paid surveillance round the "scheme deadline"
-- certification + 19 months (round 1, and every round after 2) or + 31 months (round 2), and SP_ASSESSMENT_DA_AUTO_REJECT (the
-- portal's hourly sweep) moved ANY record of Silver / Gold / site levels at status 14 or below past that date to 17 (partial
-- rejection). With Admin's first surveillance 20 months and interval 20, a paid round was past its deadline on the day it was paid
-- and was rejected before any visit (Silver certified 2025-05-02, paid 2026-12-18: deadline 2026-12-02, status 8 -> 17).
-- Now:
--   dbo.FN_V4_SURVEILLANCE_NC_CAP(level, certification date, round)  the round's latest NC closure date from the Admin values:
--       the next round's due date (the last round: the certificate's expiry, ValidityMonths), never earlier than the level's
--       NC days (FN_V4_NC_DAYS) after the round's due date or today, whichever is later. Due dates as the schedule
--       (SP_V4_LEVEL_SURVEILLANCE_SCHEDULE): certification + first + (round - 1) x interval. The NC rounds stay FN_V4_NC_ROUNDS
--       (SP_ASSESSMENT_RA_FINAL_SUBMIT, 0086); the days of each NC stay "NC raised + NC days", within this date.
--   the three payment procedures                 the record's NcFinalClosureDt from that function (round = main's EnableSurveillance1)
--   SP_ASSESSMENT_RA_FINAL_SUBMIT                a round with no scheme deadline (NULL, the zero-amount path) gets NC raised + NC days
--                                                (before: NULL, so the NC never had a date)
--   SP_ASSESSMENT_DA_AUTO_REJECT                 only an open NC past its date is partially rejected, as on main (0116): status 4 -> 7,
--                                                14 -> 17, every level. A record waiting for its visit (8, 9, 13) is never rejected.
-- Repair: a surveillance record still partially rejected (7 / 17, IsAutoReject, NcCount 6) whose NcFinalClosureDt is exactly the old
-- certification + 19 / + 31 months goes back to the status it had, with its NC round and a new date; each is written to its history
-- (StatusType 'V4SurveillanceRejectionUndone') and listed in this script's output.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50210, '0210_surveillance_nc_deadline runs on ZED_SURVEILLANCE only.', 1;
IF OBJECT_ID(N'dbo.FN_V4_NC_DAYS') IS NULL
    THROW 50210, 'Run 0086 first.', 1;
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_SURVEILLANCE_NC_CAP (@Level varchar(50), @CertDate datetime, @Round int)
RETURNS datetime
AS
BEGIN
    -- V4 0210: the latest NC closure date of a surveillance round, from Admin -> Certification Levels (main's SectionTypes, as the
    -- schedule reads them, with its defaults). See the header of 0210.
    IF @CertDate IS NULL RETURN NULL;
    DECLARE @First int, @Interval int, @Cnt int, @Validity int;
    SELECT TOP (1) @First = ISNULL(FirstSurveillanceMonths, 15), @Interval = ISNULL(SurveillanceIntervalMonths, 12),
           @Cnt = ISNULL(SurveillanceCount, 2), @Validity = CASE WHEN ValidityMonths >= 1 THEN ValidityMonths ELSE 36 END
    FROM ZEDCS_V2_LIVE.dbo.SectionTypes WHERE SectionType = LTRIM(RTRIM(@Level)) AND IsCertificationLevel = 1;
    SELECT @First = ISNULL(@First, 15), @Interval = ISNULL(@Interval, 12), @Cnt = ISNULL(@Cnt, 2), @Validity = ISNULL(@Validity, 36);
    DECLARE @r int = CASE WHEN ISNULL(@Round, 0) < 1 THEN 1 ELSE @Round END;
    DECLARE @Due datetime = DATEADD(MONTH, @First + (@r - 1) * @Interval, @CertDate);
    DECLARE @End datetime = CASE WHEN @r < @Cnt THEN DATEADD(MONTH, @First + @r * @Interval, @CertDate) ELSE DATEADD(MONTH, @Validity, @CertDate) END;
    DECLARE @Floor datetime = DATEADD(DAY, dbo.FN_V4_NC_DAYS(@Level, 'SA'), CASE WHEN @Due > GETDATE() THEN @Due ELSE GETDATE() END);
    RETURN CASE WHEN @End > @Floor THEN @End ELSE @Floor END;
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

-- The payment procedures: the round's deadline from the Admin values (main's record: its certification date and open round).
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect)
SELECT p.Obj, e.Seq, e.Find, e.Replacement, 1
FROM (VALUES (N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS'), (N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS'),
             (N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO')) AS p (Obj)
CROSS JOIN (VALUES
    (1, N'DATEADD(MONTH, 31, CertificationStatusDate)', N'dbo.FN_V4_SURVEILLANCE_NC_CAP(@Certification, CertificationStatusDate, EnableSurveillance1) /* V4 0210 */'),
    (2, N'DATEADD(MONTH, 19, CertificationStatusDate)', N'dbo.FN_V4_SURVEILLANCE_NC_CAP(@Certification, CertificationStatusDate, EnableSurveillance1) /* V4 0210 */')
) AS e (Seq, Find, Replacement);

-- NC 1 of a round without a scheme deadline: the level's NC days (was NULL).
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1,
 N'ELSE @MaxSchemeDeadline END where ZedId=@ZedId AND Certification=@CertificationType',
 N'ELSE ISNULL(@MaxSchemeDeadline, DATEADD(DAY, @NcDays, GETDATE())) END /* V4 0210 */ where ZedId=@ZedId AND Certification=@CertificationType', 1);

-- Partial rejection only for an open NC past its date (4 -> 7, 14 -> 17), every level. 0174's text for the site levels stays as it is
-- (its re-run finds it in place); the levels it leaves out get their own statement.
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 1,
 N'from MsmeCertifications where certificationstatus=4 and NcFinalClosureDt<GETDATE() and Certification=''Bronze''',
 N'from MsmeCertifications where certificationstatus=4 and NcFinalClosureDt<GETDATE() /* V4 0210: an open desktop NC, every level */', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 2,
 N'where certificationstatus<=4 and NcFinalClosureDt<GETDATE() and Certification=''Bronze''',
 N'where certificationstatus=4 and NcFinalClosureDt<GETDATE()', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 3,
 N'IsAutoReject=1 where certificationstatus<=14 and NcFinalClosureDt<GETDATE()',
 N'IsAutoReject=1 where certificationstatus=14 and NcFinalClosureDt<GETDATE()', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 4,
 N'IsAutoReject=1 where certificationstatus=14 and NcFinalClosureDt<GETDATE() and (Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site'')',
 N'IsAutoReject=1 where certificationstatus=14 and NcFinalClosureDt<GETDATE() and (Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site'')

			-- V4 0210: an open visit NC of the other levels (Bronze with a visit, a V4 desktop level), as on main.
			insert into MsmeHistory(ZedId,Descrip,CreatedDate,CertificationType,StatusType)
			select ZedId,concat(''Auto Rejected On '',FORMAT(getdate(), ''MMMM d, yyyy'')),getdate(),Certification,''Certification auto Rejected due to NC closure time is exceeded'' from MsmeCertifications where certificationstatus=14 and NcFinalClosureDt<GETDATE() and Certification NOT IN (''Silver'',''Gold'') and ISNULL(dbo.FN_V4_LEVEL_MODE(Certification), '''') <> ''Site''
			UPDATE MsmeCertifications set PreviousCertificationStatus = CertificationStatus, NcCount=6, CertificationStatus=17,CertificationStatusDate=getdate(),IsAutoReject=1 where certificationstatus=14 and NcFinalClosureDt<GETDATE() and Certification NOT IN (''Silver'',''Gold'') and ISNULL(dbo.FN_V4_LEVEL_MODE(Certification), '''') <> ''Site''', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4 0210';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4 0210';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', @Marker = N'V4 0210';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', @Marker = N'V4 0210';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', @Marker = N'V4 0210';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO

-- ---------------------------------------------------------------------------------------------------------
-- Repair: the records the fixed deadline partially rejected. Only those rejected before this migration first ran (the time is
-- kept on the database as V4_0210_RepairBefore), so a later run never touches a rejection made under the new rule.
-- ---------------------------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = N'V4_0210_RepairBefore')
BEGIN
    DECLARE @first sql_variant = CONVERT(varchar(19), GETDATE(), 120);
    EXEC sys.sp_addextendedproperty @name = N'V4_0210_RepairBefore', @value = @first;
END
GO
SET XACT_ABORT ON;
DECLARE @Before datetime = CONVERT(datetime, CAST((SELECT value FROM sys.extended_properties WHERE class = 0 AND name = N'V4_0210_RepairBefore') AS varchar(19)), 120);
DECLARE @Fix TABLE (Id int PRIMARY KEY, ZedId varchar(50), Certification varchar(50), WasStatus int, BackTo int, NcRound int,
                    OldDate datetime, RejectedOn datetime, NewDate datetime);
INSERT @Fix (Id, ZedId, Certification, WasStatus, BackTo, NcRound, OldDate, RejectedOn, NewDate)
SELECT S.Id, S.ZedId, S.Certification, S.CertificationStatus,
       CASE WHEN S.PreviousCertificationStatus BETWEEN 1 AND 16 AND S.PreviousCertificationStatus NOT IN (7) THEN S.PreviousCertificationStatus
            WHEN S.CertificationStatus = 7 THEN 4 ELSE 8 END,
       ISNULL((SELECT MAX(R.NcCount) FROM dbo.MsmeRequirements R
               WHERE R.ZedId = S.ZedId AND R.SectionType = S.Certification AND R.NcCount BETWEEN 1 AND 5), 0),
       S.NcFinalClosureDt, S.CertificationStatusDate, NULL
FROM dbo.MsmeCertifications S
JOIN ZEDCS_V2_LIVE.dbo.MsmeCertifications M ON M.ZedId = S.ZedId AND M.Certification = S.Certification
WHERE S.CertificationStatus IN (7, 17) AND S.IsAutoReject = 1 AND S.NcCount = 6
  AND S.CertificationStatusDate < @Before
  AND S.Id = (SELECT MAX(X.Id) FROM dbo.MsmeCertifications X WHERE X.ZedId = S.ZedId AND X.Certification = S.Certification)
  AND M.CertificationStatusDate IS NOT NULL
  AND S.NcFinalClosureDt IN (DATEADD(MONTH, 19, M.CertificationStatusDate), DATEADD(MONTH, 31, M.CertificationStatusDate));

-- A record that was waiting for its visit (no NC open) gets the round's deadline; one with an open NC gets the level's NC days from today.
UPDATE F SET NcRound = CASE WHEN F.BackTo IN (4, 14) THEN CASE WHEN F.NcRound BETWEEN 1 AND 5 THEN F.NcRound ELSE 1 END ELSE 0 END,
    NewDate = CASE WHEN F.BackTo IN (4, 14) THEN DATEADD(DAY, dbo.FN_V4_NC_DAYS(F.Certification, CASE WHEN F.BackTo = 4 THEN 'DA' ELSE 'SA' END), GETDATE())
                   ELSE dbo.FN_V4_SURVEILLANCE_NC_CAP(F.Certification, M.CertificationStatusDate, M.EnableSurveillance1) END
FROM @Fix F JOIN ZEDCS_V2_LIVE.dbo.MsmeCertifications M ON M.ZedId = F.ZedId AND M.Certification = F.Certification;

BEGIN TRANSACTION;
UPDATE S SET CertificationStatus = F.BackTo, NcCount = F.NcRound, NcFinalClosureDt = F.NewDate, IsAutoReject = NULL,
    PreviousCertificationStatus = F.WasStatus, CertificationStatusDate = GETDATE()
FROM dbo.MsmeCertifications S JOIN @Fix F ON F.Id = S.Id;
INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
SELECT ZedId, CONCAT(N'Partial rejection of ', FORMAT(RejectedOn, 'MMMM d, yyyy'), N' undone on ', FORMAT(GETDATE(), 'MMMM d, yyyy'),
           N': it came from the old fixed surveillance deadline (', FORMAT(OldDate, 'MMMM d, yyyy'),
           N'), not from the Admin''s NC days. New closure date: ', FORMAT(NewDate, 'MMMM d, yyyy'), N'.'),
       GETDATE(), Certification, 'V4SurveillanceRejectionUndone'
FROM @Fix;
COMMIT;

DECLARE @n int = (SELECT COUNT(*) FROM @Fix);
PRINT CONCAT(DB_NAME(), N': 0210 repair, ', @n, N' surveillance record(s) put back from partial rejection.');
IF @n > 0
    SELECT ZedId, Certification, WasStatus AS [Was], BackTo AS [Now], NcRound, FORMAT(RejectedOn, 'yyyy-MM-dd') AS RejectedOn,
           FORMAT(OldDate, 'yyyy-MM-dd') AS OldDeadline, FORMAT(NewDate, 'yyyy-MM-dd') AS NewDeadline
    FROM @Fix ORDER BY Certification, ZedId;
GO
PRINT CONCAT(DB_NAME(), N': 0210 surveillance NC deadline from Admin is in place.');
GO
