-- V4 0299 (2026-12-29, the user's rule 31): one certificate status everywhere: Upgraded, Expired, Suspended, Withdrawn.
-- "Suppose I am the bronze certified unit, and before expiry, I have upgraded to next level. My old certificate will discontinue
-- since I have upgraded, and it will show upgraded. Expiry rule is correct. You have to show the expired one, but for the
-- upgradation also you have to show the same. Suspension also you have to show the same."
--   * A certificate whose unit was certified at a higher level while it was still valid is UPGRADED for good, also after its own
--     last day (the nightly expiry job turned it into EXPIRED).
--   * A certificate already expired when the higher level was certified stays EXPIRED, and a withdrawn one WITHDRAWN (the final
--     submits turned both into UPGRADED).
--   * Nothing else opens or closes: dbo.FN_V4_CERTIFICATE_STATUS (0230) stays the rule of the DECISIONS (payments, renewal,
--     surveillance, benefits, the lower-level lock): an upgraded certificate past its last day still counts as EXPIRED there. Shown
--     is the stored phase, in the portal Zed.Portal CertificateValidity.Status.
-- Runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Safe to re-run (marker 'V4 0299').
--   ZEDCS_V2_LIVE
--     FN_V4_UPGRADED_TO                            the highest level the unit was certified at while the certificate was valid.
--     SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED UPGRADED is never overwritten; at the last day a certificate whose unit went
--                                                  higher in time becomes UPGRADED, not EXPIRED. The benefits stop as before.
--     SP_V4_LEVEL_SURVEILLANCE_SCHEDULE            the same for the levels other than Bronze, Silver and Gold.
--     SP_V4_UPGRADE_LOWER_LEVELS, SP_MONITORING_RA_FINAL_SUBMIT, SP_V4_RA_FINAL_SUBMIT, SP_V4_DA_FINAL_SUBMIT
--                                                  an expired or withdrawn lower certificate keeps its status; the copy kept while
--                                                  a level is renewed (ZedId_R_n) is upgraded with the level.
--     SP_V4_PAID_APPLICATION, SP_MSME_GET_DETAILS  read the rule of 0230, so an upgraded certificate past its last day decides
--                                                  exactly as the EXPIRED it was until now.
--     SP_DASHBOARD_REGISTERED_MSME, SP_MONITORING_GET_LIST_PAGINATION, SP_VERIFY_QR_CODE
--                                                  a Silver upgraded to Gold is listed UPGRADED (was "Gold Certified", which also
--                                                  hid Expired and Withdrawn).
--     The records: EXPIRED ones whose unit was certified higher while they were valid become UPGRADED (counts printed).
--   ZED_SURVEILLANCE
--     SP_MONITORING_REJECT_FINAL_SUBMIT            the surveillance of an UPGRADED certificate rejected: the certificate stays UPGRADED,
--                                                  the benefits stay with the higher certificate, no re-certification opens.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50299, '0299 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE' AND OBJECT_ID(N'dbo.FN_V4_CERTIFICATE_STATUS', N'FN') IS NULL
    THROW 50299, 'Run 0230 first (dbo.FN_V4_CERTIFICATE_STATUS).', 1;
GO

IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
EXEC (N'CREATE OR ALTER FUNCTION dbo.FN_V4_UPGRADED_TO (@ZedId varchar(50), @Certification varchar(50), @CertifiedOn datetime)
RETURNS varchar(50)
AS
BEGIN
    -- V4 0299: the highest level the unit was certified at from the day this certificate was given through its last valid day
    -- (certified on + the level''s months, as 0230), the copies kept while a level is renewed (ZedId_R_n) too; NULL when none.
    IF @CertifiedOn IS NULL RETURN NULL;
    DECLARE @Unit varchar(50) = CASE WHEN CHARINDEX(''_'', @ZedId) > 0 THEN LEFT(@ZedId, CHARINDEX(''_'', @ZedId) - 1) ELSE @ZedId END;
    DECLARE @Order int, @Months int;
    SELECT TOP (1) @Order = ISNULL(T.OrderNo, 0), @Months = ISNULL(T.ValidityMonths, 36) FROM dbo.SectionTypes T
    WHERE T.SectionType = LTRIM(RTRIM(@Certification)) AND T.IsCertificationLevel = 1;
    IF @Order IS NULL RETURN NULL;
    RETURN (SELECT TOP (1) O.Certification
            FROM dbo.MsmeCertifications O
            JOIN dbo.SectionTypes T ON T.SectionType = O.Certification AND T.IsCertificationLevel = 1
            WHERE (O.ZedId = @Unit OR O.ZedId LIKE @Unit + ''[_]R[_]%'') AND ISNULL(T.OrderNo, 0) > @Order
              AND ((O.CertificationStatus = 16 AND O.SaCertificateNo IS NOT NULL) OR (O.CertificationStatus = 6 AND O.DaCertificateNo IS NOT NULL))
              AND ISNULL(O.CertificationPhase, '''') <> ''REJECTED''
              AND CAST(O.CertificationStatusDate AS date) BETWEEN CAST(@CertifiedOn AS date) AND DATEADD(MONTH, @Months, CAST(@CertifiedOn AS date))
            ORDER BY T.OrderNo DESC, O.CertificationStatusDate);
END;');
GO
-- ---------------------------------------------------------------------------------------------------------
-- The pattern-edit helper of 0214 (temporary, dropped at the end): each text must be found as reviewed, else nothing changes.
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
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 1,
 N'UPDATE C SET C.CertificationPhase = ''EXPIRED''',
 N'-- V4 0299: UPGRADED is never overwritten; a certificate whose unit was certified higher while it was valid becomes UPGRADED.
    UPDATE C SET C.CertificationPhase = CASE WHEN UP.Level IS NULL THEN ''EXPIRED'' ELSE ''UPGRADED'' END,
                 C.RestrictMail = CASE WHEN UP.Level IS NULL OR C.RestrictMail LIKE ''% Certified'' THEN C.RestrictMail ELSE CONCAT(UP.Level, '' Certified'') END', 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 2,
 N'OUTPUT inserted.ZedId, X.Unit, inserted.Certification, deleted.CertificationPhase INTO @Expired (ZedId, Unit, Certification, OldPhase)',
 N'OUTPUT inserted.ZedId, X.Unit, inserted.Certification, deleted.CertificationPhase, inserted.CertificationPhase INTO @Expired (ZedId, Unit, Certification, OldPhase, NewPhase)', 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 3,
 N'Certification varchar(50), OldPhase varchar(50));',
 N'Certification varchar(50), OldPhase varchar(50), NewPhase varchar(50));', 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 4,
 N'INNER JOIN Users U ON U.UserId = X.Unit',
 N'INNER JOIN Users U ON U.UserId = X.Unit
    CROSS APPLY (SELECT CASE WHEN dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate) = ''EXPIRED'' THEN dbo.FN_V4_UPGRADED_TO(C.ZedId, C.Certification, C.CertificationStatusDate) END AS Level) UP', 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 5,
 N'AND UPPER(LTRIM(RTRIM(C.CertificationPhase))) NOT IN (''EXPIRED'', ''WITHDRAWN'')',
 N'AND UPPER(LTRIM(RTRIM(C.CertificationPhase))) NOT IN (''EXPIRED'', ''WITHDRAWN'', ''UPGRADED'', ''GOLD CERTIFIED'', ''SILVER CERTIFIED'')', 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 6,
 N'E.OldPhase, ''EXPIRED'', GETDATE(), N''The certificate''''s validity is over.''',
 N'E.OldPhase, E.NewPhase, GETDATE(),
           CASE WHEN E.NewPhase = ''UPGRADED'' THEN N''The unit was certified at a higher level while this certificate was valid.'' ELSE N''The certificate''''s validity is over.'' END', 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 7,
 N'-- Syncing the benefits flag, only when no certificate of the unit still stands.',
 N'-- V4 0299: an upgraded certificate whose last day passed this week (its status stays UPGRADED) counts for the benefits as before.
    INSERT INTO @Expired (ZedId, Unit, Certification)
    SELECT C.ZedId, X.Unit, C.Certification
    FROM MsmeCertifications C
    CROSS APPLY (SELECT CASE WHEN CHARINDEX(''_'', C.ZedId) > 0 THEN LEFT(C.ZedId, CHARINDEX(''_'', C.ZedId) - 1) ELSE C.ZedId END AS Unit) X
    INNER JOIN SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
    WHERE (C.ZedId = X.Unit OR C.ZedId LIKE X.Unit + ''[_]R[_]%'') AND C.CertificationStatus IN (6, 16) AND UPPER(LTRIM(RTRIM(C.CertificationPhase))) = ''UPGRADED''
      AND DATEADD(MONTH, ISNULL(T.ValidityMonths, 36), CAST(C.CertificationStatusDate AS date)) BETWEEN DATEADD(DAY, -7, CAST(GETDATE() AS date)) AND DATEADD(DAY, -1, CAST(GETDATE() AS date));

    -- Syncing the benefits flag, only when no certificate of the unit still stands.', 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 1,
 N'AND ISNULL(C.CertificationPhase, ''ACTIVE'') NOT IN (''EXPIRED'', ''WITHDRAWN'') AND C.ZedId NOT LIKE ''%[_]%'';',
 N'AND ISNULL(C.CertificationPhase, ''ACTIVE'') NOT IN (''EXPIRED'', ''WITHDRAWN'', ''UPGRADED'') AND C.ZedId NOT LIKE ''%[_]%''
          AND dbo.FN_V4_UPGRADED_TO(C.ZedId, C.Certification, C.CertificationStatusDate) IS NULL;   -- V4 0299: upgraded in time: UPGRADED (the expiry job)', 1),
(N'dbo.SP_V4_UPGRADE_LOWER_LEVELS', 1,
 N'WHERE C.ZedId = @ZedId AND C.Certification <> @CertificationType AND',
 N'WHERE (C.ZedId = @ZedId OR C.ZedId LIKE @ZedId + ''[_]R[_]%'') AND C.Certification <> @CertificationType AND', 1),
(N'dbo.SP_V4_UPGRADE_LOWER_LEVELS', 2,
 N'NOT IN (''UPGRADED'', ''WITHDRAWN'', ''EXPIRED'', ''REJECTED'');',
 N'NOT IN (''UPGRADED'', ''WITHDRAWN'', ''EXPIRED'', ''REJECTED'')
      AND dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate) <> ''EXPIRED'';   -- V4 0299: past its last day it stays expired', 1),
(N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', 1,
 N'SET CertificationPhase=''UPGRADED'',',
 N'SET CertificationPhase=CASE WHEN dbo.FN_V4_CERTIFICATE_STATUS(Certification, CertificationPhase, CertificationStatusDate) IN (''EXPIRED'', ''WITHDRAWN'') THEN CertificationPhase ELSE ''UPGRADED'' END /* V4 0299 */,', 3),
(N'dbo.SP_V4_RA_FINAL_SUBMIT', 1,
 N'AND ISNULL(CertificationPhase, '''') <> ''UPGRADED'';',
 N'AND ISNULL(CertificationPhase, '''') <> ''UPGRADED''
          AND dbo.FN_V4_CERTIFICATE_STATUS(Certification, CertificationPhase, CertificationStatusDate) NOT IN (''EXPIRED'', ''WITHDRAWN'');   -- V4 0299', 1),
(N'dbo.SP_V4_DA_FINAL_SUBMIT', 1,
 N'AND ((CertificationStatus = 6 AND DaCertificateNo IS NOT NULL) OR (CertificationStatus = 16 AND SaCertificateNo IS NOT NULL));',
 N'AND ((CertificationStatus = 6 AND DaCertificateNo IS NOT NULL) OR (CertificationStatus = 16 AND SaCertificateNo IS NOT NULL))
          AND dbo.FN_V4_CERTIFICATE_STATUS(Certification, CertificationPhase, CertificationStatusDate) NOT IN (''EXPIRED'', ''WITHDRAWN'');   -- V4 0299', 1),
(N'dbo.SP_V4_PAID_APPLICATION', 1,
 N'AND ISNULL(LTRIM(RTRIM(H.CertificationPhase)), '''') NOT IN (''EXPIRED'', ''WITHDRAWN''))',
 N'AND ISNULL(LTRIM(RTRIM(H.CertificationPhase)), '''') NOT IN (''EXPIRED'', ''WITHDRAWN'')
                 AND dbo.FN_V4_CERTIFICATE_STATUS(H.Certification, H.CertificationPhase, H.CertificationStatusDate) <> ''EXPIRED'' /* V4 0299 */)', 1),
(N'dbo.SP_MSME_GET_DETAILS', 1,
 N'AND CertificationPhase NOT IN (''EXPIRED'', ''WITHDRAWN''))',
 N'AND CertificationPhase NOT IN (''EXPIRED'', ''WITHDRAWN'') AND dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate) <> ''EXPIRED'' /* V4 0299 */)', 3),
(N'dbo.SP_DASHBOARD_REGISTERED_MSME', 1,
 N'case when Certification=''Silver'' and RestrictMail=''Gold Certified'' then ''Gold Certified'' else CertificationPhase end as CertificationPhase',
 N'case when CertificationPhase in (''Gold Certified'', ''Silver Certified'') then ''UPGRADED'' else CertificationPhase end /* V4 0299 */ as CertificationPhase', 4),
(N'dbo.SP_MONITORING_GET_LIST_PAGINATION', 1,
 N'case when Certification=''Silver'' and RestrictMail=''Gold Certified'' then ''Gold Certified'' else CertificationPhase end as CertificationPhase',
 N'case when CertificationPhase in (''Gold Certified'', ''Silver Certified'') then ''UPGRADED'' else CertificationPhase end /* V4 0299 */ as CertificationPhase', 4),
(N'dbo.SP_VERIFY_QR_CODE', 1,
 N'case when Certification=''Silver'' and RestrictMail=''Gold Certified'' then ''Gold Certified'' else CertificationPhase end as CertificationPhase',
 N'case when CertificationPhase in (''Gold Certified'', ''Silver Certified'') then ''UPGRADED'' else CertificationPhase end /* V4 0299 */ as CertificationPhase', 1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 1,
 N'UPDATE MsmeCertifications SET CertificationStatusDate=getdate(),CertificationStatus=99 where  ZedId=@ZedId and Certification=@CertificationType',
 N'-- V4 0299: an upgraded certificate stays UPGRADED; the benefits follow the higher certificate and no re-certification opens.
				DECLARE @V4Upgraded bit = CASE WHEN EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications WHERE Certification=@CertificationType AND ZedId=@ZedId AND UPPER(LTRIM(RTRIM(CertificationPhase))) = ''UPGRADED'') THEN 1 ELSE 0 END;
				UPDATE MsmeCertifications SET CertificationStatusDate=getdate(),CertificationStatus=99 where  ZedId=@ZedId and Certification=@CertificationType', 1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 2,
 N'from ZEDCS_V2_LIVE.dbo.MsmeCertifications where ZedId=@ZedId and Certification=@CertificationType',
 N'from ZEDCS_V2_LIVE.dbo.MsmeCertifications where ZedId=@ZedId and Certification=@CertificationType and @V4Upgraded=0', 1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 3,
 N'set CertificationPhase = ''WITHDRAWN'' where  ZedId=@ZedId and Certification=@CertificationType',
 N'set CertificationPhase = ''WITHDRAWN'' where  ZedId=@ZedId and Certification=@CertificationType and @V4Upgraded=0', 1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 4,
 N'WHERE ZedId = @ZedId AND (IsEligibleForBenefits = 1 OR IsEligibleForFinancial = 1);',
 N'WHERE @V4Upgraded = 0 AND ZedId = @ZedId AND (IsEligibleForBenefits = 1 OR IsEligibleForFinancial = 1);', 1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 5,
 N'-- ENABLE RECERTIFICATION BUTTON FOR SILVER AND GOLD',
 N'IF @V4Upgraded = 1 RETURN;   -- V4 0299: no re-certification of its own
				-- ENABLE RECERTIFICATION BUTTON FOR SILVER AND GOLD', 1);
GO
IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
BEGIN
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_UPGRADE_LOWER_LEVELS', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_RA_FINAL_SUBMIT', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_DA_FINAL_SUBMIT', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_PAID_APPLICATION', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_GET_DETAILS', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_DASHBOARD_REGISTERED_MSME', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_GET_LIST_PAGINATION', @Marker = N'V4 0299';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_VERIFY_QR_CODE', @Marker = N'V4 0299';
END
ELSE
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', @Marker = N'V4 0299';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO

-- ---------------------------------------------------------------------------------------------------------
-- The records (ZEDCS_V2_LIVE). Only where the certification dates prove it; no row is deleted, every change is kept in
-- CertificationPhaseChangeHistory, WITHDRAWN / SUSPENDED / PENDING / REJECTED records are not touched. A re-run finds nothing left.
-- ---------------------------------------------------------------------------------------------------------
-- As one statement text: ZED_SURVEILLANCE's own MsmeCertifications has no CertificationPhase, so this is compiled on main only.
IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'
SET XACT_ABORT ON;
DECLARE @Changed TABLE (ZedId varchar(50), Certification varchar(50), OldPhase varchar(50), NewPhase varchar(50));

BEGIN TRANSACTION;

-- 1. EXPIRED (or an old "<level> Certified" mark) though the unit was certified higher while the certificate was valid: UPGRADED.
UPDATE C SET C.CertificationPhase = ''UPGRADED'',
             C.RestrictMail = CASE WHEN C.RestrictMail LIKE ''% Certified'' THEN C.RestrictMail ELSE CONCAT(UP.Level, '' Certified'') END
OUTPUT inserted.ZedId, inserted.Certification, deleted.CertificationPhase, ''UPGRADED'' INTO @Changed (ZedId, Certification, OldPhase, NewPhase)
FROM dbo.MsmeCertifications C
CROSS APPLY (SELECT UPPER(LTRIM(RTRIM(ISNULL(C.CertificationPhase, '''')))) AS Phase) P
CROSS APPLY (SELECT dbo.FN_V4_UPGRADED_TO(C.ZedId, C.Certification, C.CertificationStatusDate) AS Level) UP
WHERE ((C.CertificationStatus = 16 AND C.SaCertificateNo IS NOT NULL) OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL))
  AND (CHARINDEX(''_'', C.ZedId) = 0 OR C.ZedId LIKE ''%[_]R[_]%'')
  AND (P.Phase IN (''EXPIRED'', ''GOLD CERTIFIED'', ''SILVER CERTIFIED'') OR (P.Phase IN ('''', ''ACTIVE'', ''CERTIFIED'') AND C.RestrictMail LIKE ''% Certified''))
  AND UP.Level IS NOT NULL;
DECLARE @toUpgraded int = @@ROWCOUNT, @toExpired int = 0;

-- 2. Once: UPGRADED though every higher certificate came after its last valid day (the final submits before this script): EXPIRED.
--    Only once, so a validity the Admin shortens later never takes UPGRADED away.
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N''dbo.MsmeCertifications'') AND minor_id = 0
               AND name = N''V4_0299_UpgradedStatus'')
BEGIN
    UPDATE C SET C.CertificationPhase = ''EXPIRED''
    OUTPUT inserted.ZedId, inserted.Certification, deleted.CertificationPhase, ''EXPIRED'' INTO @Changed (ZedId, Certification, OldPhase, NewPhase)
    FROM dbo.MsmeCertifications C
    JOIN dbo.SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
    CROSS APPLY (SELECT CASE WHEN CHARINDEX(''_'', C.ZedId) > 0 THEN LEFT(C.ZedId, CHARINDEX(''_'', C.ZedId) - 1) ELSE C.ZedId END AS Unit) X
    CROSS APPLY (SELECT MIN(CAST(O.CertificationStatusDate AS date)) AS FirstOn FROM dbo.MsmeCertifications O
                 JOIN dbo.SectionTypes TO1 ON TO1.SectionType = O.Certification AND TO1.IsCertificationLevel = 1
                 WHERE (O.ZedId = X.Unit OR O.ZedId LIKE X.Unit + ''[_]R[_]%'') AND ISNULL(TO1.OrderNo, 0) > ISNULL(T.OrderNo, 0)
                   AND ((O.CertificationStatus = 16 AND O.SaCertificateNo IS NOT NULL) OR (O.CertificationStatus = 6 AND O.DaCertificateNo IS NOT NULL))
                   AND ISNULL(O.CertificationPhase, '''') <> ''REJECTED'') H
    WHERE UPPER(LTRIM(RTRIM(C.CertificationPhase))) = ''UPGRADED'' AND C.CertificationStatus IN (6, 16)
      AND (C.ZedId = X.Unit OR C.ZedId LIKE X.Unit + ''[_]R[_]%'')
      AND H.FirstOn > DATEADD(MONTH, ISNULL(T.ValidityMonths, 36), CAST(C.CertificationStatusDate AS date));
    SET @toExpired = @@ROWCOUNT;
    EXEC sys.sp_addextendedproperty @name = N''V4_0299_UpgradedStatus'', @value = N''2026-12-29'',
        @level0type = N''SCHEMA'', @level0name = N''dbo'', @level1type = N''TABLE'', @level1name = N''MsmeCertifications'';
END

INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)
SELECT ZedId, Certification, OldPhase, NewPhase, GETDATE(),
       CASE WHEN NewPhase = ''UPGRADED'' THEN N''Status corrected: the unit was certified at a higher level while this certificate was valid.''
            ELSE N''Status corrected: this certificate had expired before the unit was certified at a higher level.'' END
FROM @Changed;

COMMIT;

DECLARE @left int = (SELECT COUNT(*) FROM dbo.MsmeCertifications C
    WHERE ((C.CertificationStatus = 16 AND C.SaCertificateNo IS NOT NULL) OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL))
      AND (CHARINDEX(''_'', C.ZedId) = 0 OR C.ZedId LIKE ''%[_]R[_]%'')
      AND UPPER(LTRIM(RTRIM(ISNULL(C.CertificationPhase, '''')))) IN ('''', ''ACTIVE'', ''CERTIFIED'', ''SUSPENDED'')
      AND dbo.FN_V4_UPGRADED_TO(C.ZedId, C.Certification, C.CertificationStatusDate) IS NOT NULL);
PRINT CONCAT(''Certificates set back to UPGRADED (certified higher while they were valid): '', @toUpgraded);
PRINT CONCAT(''Certificates set back to EXPIRED (certified higher only after their last day): '', @toExpired);
PRINT CONCAT(''Left as they are: certificates still active or suspended under a higher certificate: '', @left);
';
GO
