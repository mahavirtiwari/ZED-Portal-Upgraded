-- V4 0149 (2026-12-08, the product owner: STATUS-NAMESv2, "please implement" for the Excel reports and the agency status
-- mail). Run on ZEDCS_V2_LIVE only. Safe to re-run.
--
-- 1. dbo.FN_V4_STATUS_NAME: the name of a main certification case's status, as the staff pages show it since 8bee89ad
--    (CaseStatusNames.KeyOf / case-status.ts): by status code and the case's flow (dbo.FN_V4_FLOW_OF: the case's stored
--    flow, else its level's). The Admin's wording (Administration -> Texts, page "Case status": dbo.V4ContentBlocks, key
--    staff.caseStatus.<name>.label) comes first, else the standard wording below (kept equal to PageTexts.json by
--    CaseStatusNamesDbTests). A status 6 with a certificate record (DaCertificateNo, or a phase other than PENDING /
--    REJECTED: 0079) is Certified. No status: Registered, or Payment done when the unit paid (@Paid not NULL).
--    Codes no flow uses: "Status <code>".
-- 2. The Excel reports and the agency status mail name the statuses with it. Each edit keeps the procedure's old text:
--    the old CASE gets a first branch that always answers (WHEN 1 = 1 THEN dbo.FN_V4_STATUS_NAME(...)), or the old
--    status text becomes the fallback (ISNULL(dbo.FN_V4_STATUS_NAME(...), old)). So the markers of 0081 and 0117 in
--    these procedures stay, and their re-runs still find them.
--    A procedure whose live definition differs from the reviewed one, or whose new definition does not compile, is
--    left as it is and listed (PRINT); the deploy goes on.
-- Surveillance reports (names to come) and the Registered MSMEs page's procedure (the page names the statuses itself)
-- are not changed.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50149, '0149 runs on ZEDCS_V2_LIVE only.', 1;
GO
-- ---------------------------------------------------------------------------------------------------------
-- 1. The name of a status.
-- ---------------------------------------------------------------------------------------------------------
CREATE OR ALTER FUNCTION dbo.FN_V4_STATUS_NAME
(
    @Status int,                    -- MsmeCertifications.CertificationStatus (NULL: no case yet)
    @CaseFlow varchar(20),          -- MsmeCertifications.AssessmentFlow (NULL: the level's flow)
    @Code varchar(50),              -- MsmeCertifications.Certification (the level)
    @DaCertificateNo varchar(50),   -- MsmeCertifications.DaCertificateNo
    @Phase varchar(50),             -- MsmeCertifications.CertificationPhase
    @Paid int                       -- not NULL: the unit paid (Msme.Is...PaymentDone)
)
RETURNS nvarchar(400)
AS
BEGIN
    -- V4 0149: keep in step with CaseStatusNames.KeyOf (backend) and case-status.ts (staff pages).
    DECLARE @f varchar(20) = dbo.FN_V4_FLOW_OF(@CaseFlow, @Code);
    DECLARE @remote bit = CASE WHEN @f IN ('Remote', 'DesktopRemote') THEN 1 ELSE 0 END;
    DECLARE @desk bit = CASE WHEN @f IN ('Desktop', 'DesktopOnsite', 'DesktopRemote') THEN 1 ELSE 0 END;
    DECLARE @name varchar(40) = CASE
        WHEN @Status IS NULL THEN CASE WHEN @Paid IS NULL THEN 'registered' ELSE 'paymentDone' END
        WHEN @Status = 6 AND (@DaCertificateNo IS NOT NULL OR ISNULL(@Phase, 'PENDING') NOT IN ('PENDING', 'REJECTED')) THEN 'certified'
        WHEN @Status = 0 THEN 'registered'
        WHEN @Status = 1 THEN 'paymentDone'
        WHEN @Status = 2 THEN CASE WHEN @desk = 1 THEN 'documentsSubmitted' ELSE 'allottedToAgency' END
        WHEN @Status = 3 THEN 'desktopVerification'
        WHEN @Status = 4 THEN 'desktopNc'
        WHEN @Status = 5 THEN CASE WHEN @f = 'Desktop' THEN 'desktopDone' ELSE 'desktopQualityCheck' END
        WHEN @Status = 6 THEN CASE @f WHEN 'Desktop' THEN 'certified' WHEN 'DesktopRemote' THEN 'desktopApprovedRemote'
            WHEN 'Onsite' THEN 'onsiteSchedulePending' WHEN 'Remote' THEN 'remoteSchedulePending' ELSE 'desktopApprovedOnsite' END
        WHEN @Status IN (7, 17) THEN 'partialRejected'
        WHEN @Status = 8 THEN CASE WHEN @remote = 1 THEN 'remoteScheduled' ELSE 'onsiteScheduled' END
        WHEN @Status = 9 THEN CASE WHEN @remote = 1 THEN 'remoteInProgress' ELSE 'onsiteInProgress' END
        WHEN @Status = 13 THEN CASE WHEN @remote = 1 THEN 'remoteSubmitted' ELSE 'onsiteSubmitted' END
        WHEN @Status = 14 THEN CASE WHEN @remote = 1 THEN 'remoteNc' ELSE 'onsiteNc' END
        WHEN @Status = 15 THEN CASE WHEN @remote = 1 THEN 'remoteQualityCheck' ELSE 'onsiteQualityCheck' END
        WHEN @Status = 16 THEN 'certified'
        WHEN @Status = 99 THEN 'finalRejected'
        ELSE 'other'
    END;
    DECLARE @own nvarchar(400) = (SELECT TOP (1) LEFT(LTRIM(RTRIM(BodyHtml)), 400) FROM dbo.V4ContentBlocks
        WHERE BlockKey = 'staff.caseStatus.' + @name + '.label' AND LEN(LTRIM(RTRIM(ISNULL(BodyHtml, N'')))) > 0);
    DECLARE @text nvarchar(400) = COALESCE(@own, CASE @name
        WHEN 'registered' THEN N'Registered'
        WHEN 'paymentDone' THEN N'Payment done'
        WHEN 'documentsSubmitted' THEN N'Documents submitted'
        WHEN 'allottedToAgency' THEN N'Allocated to AA'
        WHEN 'desktopVerification' THEN N'Desktop verification in progress'
        WHEN 'desktopNc' THEN N'NC raised'
        WHEN 'desktopDone' THEN N'Desktop assessment done'
        WHEN 'desktopQualityCheck' THEN N'Quality check (DV) pending'
        WHEN 'certified' THEN N'Certified'
        WHEN 'desktopApprovedOnsite' THEN N'QC Completed (DV) ' + NCHAR(8211) + N' SA schedule is pending'
        WHEN 'desktopApprovedRemote' THEN N'QC Completed (DV) ' + NCHAR(8211) + N' RA schedule is pending'
        WHEN 'onsiteSchedulePending' THEN N'SA schedule is pending'
        WHEN 'remoteSchedulePending' THEN N'RA schedule is pending'
        WHEN 'partialRejected' THEN N'Partial Rejected'
        WHEN 'onsiteScheduled' THEN N'SA scheduled'
        WHEN 'remoteScheduled' THEN N'RA scheduled'
        WHEN 'onsiteInProgress' THEN N'SA in progress (parameter distributed)'
        WHEN 'remoteInProgress' THEN N'RA in progress (parameter distributed)'
        WHEN 'onsiteSubmitted' THEN N'SA submitted through mobile app'
        WHEN 'remoteSubmitted' THEN N'RA submitted'
        WHEN 'onsiteNc' THEN N'NC raised (SA)'
        WHEN 'remoteNc' THEN N'NC raised (RA)'
        WHEN 'onsiteQualityCheck' THEN N'Quality check (SA) pending'
        WHEN 'remoteQualityCheck' THEN N'Quality check (RA) pending'
        WHEN 'finalRejected' THEN N'Final Rejected'
        ELSE N'Status {code}'
    END);
    RETURN REPLACE(@text, N'{code}', ISNULL(CAST(@Status AS nvarchar(10)), N''));
END
GO
-- ---------------------------------------------------------------------------------------------------------
-- Helper (temporary, dropped at the end): 0044's #V4_EDIT_PROCEDURE, except that a definition differing from the
-- reviewed one (a Find not found the expected number of times) or a new definition that does not compile leaves the
-- procedure as it is and is listed, instead of stopping the run. A definition that already contains @Marker is left alone.
-- ---------------------------------------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P');
    IF @id IS NULL BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': not in this database, skipped.'); RETURN; END;
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id);
    IF CHARINDEX(@Marker, @def) > 0 BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.'); RETURN; END;

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int, @bad nvarchar(400) = NULL;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0 AND @bad IS NULL
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        IF (@expect IS NULL AND @count = 0) OR (@expect IS NOT NULL AND @count <> @expect)
            SET @bad = CONCAT(N'replacement ', @seq, N' found ', @count, N' time(s), expected ', ISNULL(CAST(@expect AS nvarchar(10)), N'at least 1'));
        ELSE
            SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @bad IS NOT NULL
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': NOT EDITED, the live definition differs from the reviewed one (', @bad, N'); the old status names stay.');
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
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': NOT EDITED, the definition does not start with CREATE.');
        RETURN;
    END
    SET @def = STUFF(@def, @i, 6, N'ALTER');
    SET @j = @i + 5;
    WHILE SUBSTRING(@def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
    IF UPPER(SUBSTRING(@def, @j, 3)) IN (N'OR ', N'OR' + NCHAR(9), N'OR' + NCHAR(10), N'OR' + NCHAR(13))
    BEGIN
        DECLARE @k int = CHARINDEX(N'ALTER', @def, @j);
        SET @def = STUFF(@def, @j, @k + 5 - @j, N'');
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsAnsiNullsOn') = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsQuotedIdentOn') = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    BEGIN TRY
        EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @def;
    END TRY
    BEGIN CATCH
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': NOT EDITED, the new definition was refused (', ERROR_MESSAGE(), N'); the old status names stay.');
        RETURN;
    END CATCH
    IF CHARINDEX(@Marker, OBJECT_DEFINITION(@id)) = 0
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': NOT EDITED as expected.');
    ELSE
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO
-- ---------------------------------------------------------------------------------------------------------
-- 2. The edits. The payment flags of dbo.Msme: COALESCE(...) is NULL only when the unit never paid.
-- ---------------------------------------------------------------------------------------------------------
-- List of registered MSMEs (three branches), ZED ID status: the old CASE (alias P / C on dbo.MsmeCertifications, M on dbo.Msme).
INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME', 1,
 N'case when (IsBronzePaymentDone is null and IsSilverPaymentDone is null and IsGoldPaymentDone is null) then ''Registered''',
 N'case when 1 = 1 then dbo.FN_V4_STATUS_NAME(P.CertificationStatus, P.AssessmentFlow, P.Certification, P.DaCertificateNo, P.CertificationPhase, COALESCE(M.IsBronzePaymentDone, M.IsSilverPaymentDone, M.IsGoldPaymentDone, M.IsZEDXPaymentDone)) when (IsBronzePaymentDone is null and IsSilverPaymentDone is null and IsGoldPaymentDone is null) then ''Registered''',
 NULL),
(N'dbo.SP_DYNAMIC_REPORT_ZEDID_STATUS', 1,
 N'case when (IsBronzePaymentDone is null and IsSilverPaymentDone is null and IsGoldPaymentDone is null) then ''Registered''',
 N'case when 1 = 1 then dbo.FN_V4_STATUS_NAME(C.CertificationStatus, C.AssessmentFlow, C.Certification, C.DaCertificateNo, C.CertificationPhase, COALESCE(M.IsBronzePaymentDone, M.IsSilverPaymentDone, M.IsGoldPaymentDone, M.IsZEDXPaymentDone)) when (IsBronzePaymentDone is null and IsSilverPaymentDone is null and IsGoldPaymentDone is null) then ''Registered''',
 NULL),
-- List of rejected MSMEs (two branches).
(N'dbo.SP_DYNAMIC_REPORT_LIST_OF_REJECTED_MSME', 1,
 N'case when (IsBronzePaymentDone is null and IsSilverPaymentDone is null and IsGoldPaymentDone is null) then ''Payment Pending By MSME''',
 N'case when 1 = 1 then dbo.FN_V4_STATUS_NAME(P.CertificationStatus, P.AssessmentFlow, P.Certification, P.DaCertificateNo, P.CertificationPhase, COALESCE(M.IsBronzePaymentDone, M.IsSilverPaymentDone, M.IsGoldPaymentDone, M.IsZEDXPaymentDone)) when (IsBronzePaymentDone is null and IsSilverPaymentDone is null and IsGoldPaymentDone is null) then ''Payment Pending By MSME''',
 NULL),
-- Assessor comments (statuses 14 to 99; the pivot's rows carry ZedId, Certification, Certificationstatus).
(N'dbo.SP_DYNAMIC_REPORT_ASSESSOR_COMMENTS', 1,
 N'case when Certificationstatus=16 then ''Certified''',
 N'case when 1 = 1 then dbo.FN_V4_STATUS_NAME(Certificationstatus, dbo.FN_V4_CASE_FLOW(ZedId, Certification), Certification, NULL, NULL, 1) when Certificationstatus=16 then ''Certified''',
 1),
-- Agency status mail: the status columns (the plain query and the dynamic one), one column per name.
(N'dbo.SP_SEND_MAIL_STATUS_COUNTS_AGENCY', 1,
 N'ELSE S.TrainingGetList',
 N'ELSE UPPER(dbo.FN_V4_STATUS_NAME(C.CertificationStatus, C.AssessmentFlow, C.Certification, C.DaCertificateNo, C.CertificationPhase, 1))',
 2),
(N'dbo.SP_SEND_MAIL_STATUS_COUNTS_AGENCY', 2,
 N'ORDER BY SortOrder;',
 N'GROUP BY StatusLabel ORDER BY MIN(SortOrder);',
 1);

-- ZED ID all dates, Bronze (one per year; c = #BaseCerts, without the flow column: the case's flow by FN_V4_CASE_FLOW).
INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect)
SELECT N'dbo.SP_DYNAMIC_REPORT_ZEDID_ALL_DATES_BRONZE_' + y, 1,
 N'WHEN c.CertificationStatus = 1 THEN ''Payment Received''',
 N'WHEN 1 = 1 THEN dbo.FN_V4_STATUS_NAME(c.CertificationStatus, dbo.FN_V4_CASE_FLOW(c.ZedId, c.Certification), c.Certification, c.DaCertificateNo, c.CertificationPhase, COALESCE(M.IsBronzePaymentDone, M.IsSilverPaymentDone, M.IsGoldPaymentDone, M.IsZEDXPaymentDone)) WHEN c.CertificationStatus = 1 THEN ''Payment Received''',
 1
FROM (VALUES (N'2022_23'), (N'2023_24'), (N'2024_25'), (N'2025_26'), (N'2026_27')) AS Y (y);

-- Financial support lists and ZED ID all dates Silver / Gold: "<LEVEL> - <status>" for a case not certified or rejected.
INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect)
SELECT N'dbo.' + p, 1,
 N'ISNULL(S.MonitoringGetList, ''Active'')',
 N'ISNULL(dbo.FN_V4_STATUS_NAME(C.CertificationStatus, ' + f + N', C.Certification, C.DaCertificateNo, C.CertificationPhase, 1), ISNULL(S.MonitoringGetList, ''Active''))',
 1
FROM (VALUES
    (N'SP_DYNAMIC_REPORT_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS_2022_23', N'C.AssessmentFlow'),
    (N'SP_DYNAMIC_REPORT_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS_2023_24', N'C.AssessmentFlow'),
    (N'SP_DYNAMIC_REPORT_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS_2024_25', N'C.AssessmentFlow'),
    (N'SP_DYNAMIC_REPORT_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS_2025_26', N'C.AssessmentFlow'),
    (N'SP_DYNAMIC_REPORT_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS_2026_27', N'C.AssessmentFlow'),
    (N'SP_DYNAMIC_REPORT_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS_CERT_SILVER', N'C.AssessmentFlow'),
    (N'SP_DYNAMIC_REPORT_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS_CERT_GOLD', N'C.AssessmentFlow'),
    (N'SP_DYNAMIC_REPORT_ZEDID_ALL_DATES_SILVER', N'dbo.FN_V4_CASE_FLOW(C.ZedId, C.Certification)'),
    (N'SP_DYNAMIC_REPORT_ZEDID_ALL_DATES_GOLD', N'dbo.FN_V4_CASE_FLOW(C.ZedId, C.Certification)')) AS P (p, f);
GO
DECLARE @o nvarchar(300);
DECLARE o CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT Obj FROM #V4_EDITS ORDER BY Obj;
OPEN o;
FETCH NEXT FROM o INTO @o;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC #V4_EDIT_PROCEDURE @Object = @o, @Marker = N'FN_V4_STATUS_NAME';
    FETCH NEXT FROM o INTO @o;
END
CLOSE o;
DEALLOCATE o;
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
