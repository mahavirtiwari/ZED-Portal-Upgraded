-- database\migrations\0230_certificate_validity_rule.sql  (ZEDCS_V2_LIVE only; after 0196, 0205, 0208). Safe to re-run.
--
-- 2026-12-18 (Admin review V1 / V8 / N3: "one rule for valid / expired / suspended / withdrawn everywhere"). A certificate is
-- EXPIRED once the day after "certified on + the level's validity" (Administration -> Certification Levels, SectionTypes.
-- ValidityMonths) has come, by date, not by the time of day; WITHDRAWN and SUSPENDED come from the record's phase. Before, the
-- old 3-year job left CertificationPhase = 'EXPIRED' on certificates that are valid by the Admin's validity (60 months), and
-- payments, the lower-level lock, incentives and QR verify believed the flag while My Documents believed the date.
--   dbo.FN_V4_CERTIFICATE_STATUS(@Certification, @Phase, @CertifiedOn): the record's status by that rule, for a certified record:
--       WITHDRAWN (phase), EXPIRED (by date), SUSPENDED (phase), else the phase (ACTIVE, UPGRADED, ...; an EXPIRED flag on a
--       certificate still in its validity, or no phase, gives ACTIVE). PENDING / REJECTED come back as they are. No date: the
--       flag as it is. The C# twin: Zed.Portal Documents/CertificateValidity.cs.
--   dbo.SP_V4_CLEAR_STALE_EXPIRED: certified records flagged EXPIRED that are still valid by the rule get their phase back
--       (UPGRADED with RestrictMail '<level> Certified' when a higher level of the unit is certified, as SP_V4_UPGRADE_LOWER_LEVELS
--       does, else ACTIVE), a CertificationPhaseChangeHistory row each, and the unit's IsEligibleForBenefits /
--       IsEligibleForFinancial back to 1 when none of its certificates is suspended or withdrawn (only the expiry took them).
--       Only those rows are touched; it prints them (the deploy log lists them) and, with @List = 1, returns them.
--   SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED (Zed.Jobs "Certificate_Expiry"): the same rule. It first clears stale flags
--       (an Admin may lengthen a level's validity), then flags EXPIRED every certified record whose validity is over by the
--       rule (a lower level under a higher valid certificate too: it is past its validity), never a WITHDRAWN one, and adds a
--       history row; the unit's benefits stop only when no certificate of the unit still stands. Unchanged: a record without
--       a phase (NULL) is left as it was.
-- This migration runs SP_V4_CLEAR_STALE_EXPIRED once; a re-run finds nothing left to clear.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50230, '0230 runs on ZEDCS_V2_LIVE.', 1;
IF COL_LENGTH(N'dbo.CertificationPhaseChangeHistory', N'Reason') IS NULL
    THROW 50230, 'Run 0208 first (CertificationPhaseChangeHistory.Reason).', 1;
IF OBJECT_ID(N'dbo.fn_IsHandholdingInProgress', N'FN') IS NULL
    THROW 50230, 'Run 0184 first (dbo.fn_IsHandholdingInProgress).', 1;
GO

CREATE OR ALTER FUNCTION dbo.FN_V4_CERTIFICATE_STATUS (@Certification varchar(50), @Phase varchar(50), @CertifiedOn datetime)
RETURNS varchar(50)
AS
BEGIN
    -- V4 0230: the one validity rule (header of migration 0230). Valid through certified on + the level's months, by date.
    DECLARE @p varchar(50) = UPPER(LTRIM(RTRIM(ISNULL(@Phase, ''))));
    IF @p IN ('PENDING', 'REJECTED') RETURN @p;
    IF @p = 'WITHDRAWN' RETURN 'WITHDRAWN';
    IF @CertifiedOn IS NULL RETURN CASE WHEN @p = '' THEN 'ACTIVE' ELSE @p END;
    DECLARE @months int = (SELECT TOP (1) T.ValidityMonths FROM dbo.SectionTypes T
                           WHERE T.SectionType = LTRIM(RTRIM(@Certification)) AND T.IsCertificationLevel = 1);
    IF DATEADD(MONTH, ISNULL(@months, 36), CAST(@CertifiedOn AS date)) < CAST(GETDATE() AS date) RETURN 'EXPIRED';
    IF @p = 'SUSPENDED' RETURN 'SUSPENDED';
    IF @p IN ('', 'EXPIRED') RETURN 'ACTIVE';
    RETURN @p;
END;
GO

CREATE OR ALTER PROCEDURE dbo.SP_V4_CLEAR_STALE_EXPIRED
    @List bit = 1
AS
BEGIN
    -- V4 0230: an EXPIRED flag on a certificate still valid by the level's validity is cleared (header of migration 0230).
    SET NOCOUNT ON;
    DECLARE @Cleared TABLE (Id int PRIMARY KEY, ZedId varchar(50), Unit varchar(50), Certification varchar(50), CertifiedOn datetime);

    UPDATE C SET C.CertificationPhase = 'ACTIVE'
    OUTPUT inserted.Id, inserted.ZedId,
           CASE WHEN CHARINDEX('_', inserted.ZedId) > 0 THEN LEFT(inserted.ZedId, CHARINDEX('_', inserted.ZedId) - 1) ELSE inserted.ZedId END,
           inserted.Certification, inserted.CertificationStatusDate
    INTO @Cleared (Id, ZedId, Unit, Certification, CertifiedOn)
    FROM dbo.MsmeCertifications C
    WHERE UPPER(LTRIM(RTRIM(C.CertificationPhase))) = 'EXPIRED'
      AND C.CertificationStatus IN (6, 16)
      AND C.CertificationStatusDate IS NOT NULL
      AND dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate) <> 'EXPIRED';

    IF NOT EXISTS (SELECT 1 FROM @Cleared)
    BEGIN
        IF @List = 1
            SELECT CAST(NULL AS varchar(50)) AS ZedId, CAST(NULL AS varchar(50)) AS Certification, CAST(NULL AS date) AS CertifiedOn,
                   CAST(NULL AS date) AS ValidTill, CAST(NULL AS varchar(50)) AS Phase WHERE 1 = 0;
        RETURN;
    END

    -- A higher level of the unit certified (its order, Administration -> Certification Levels): the lower one is UPGRADED.
    UPDATE C
    SET C.CertificationPhase = 'UPGRADED', C.RestrictMail = CONCAT(H.Certification, ' Certified'), C.FirstSurveDueDate = NULL, C.SecondSurveDueDate = NULL
    FROM dbo.MsmeCertifications C
    JOIN @Cleared X ON X.Id = C.Id
    JOIN dbo.SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
    CROSS APPLY (SELECT TOP (1) O.Certification FROM dbo.MsmeCertifications O
                 JOIN dbo.SectionTypes TO1 ON TO1.SectionType = O.Certification AND TO1.IsCertificationLevel = 1
                 WHERE O.ZedId = X.Unit AND ISNULL(TO1.OrderNo, 0) > ISNULL(T.OrderNo, 0)
                   AND ((O.CertificationStatus = 16 AND O.SaCertificateNo IS NOT NULL) OR (O.CertificationStatus = 6 AND O.DaCertificateNo IS NOT NULL))
                   AND ISNULL(O.CertificationPhase, '') <> 'REJECTED'
                 ORDER BY TO1.OrderNo DESC) H;

    INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)
    SELECT X.ZedId, X.Certification, 'EXPIRED', C.CertificationPhase, GETDATE(),
           N'Still valid by the level''s validity: the EXPIRED flag of an earlier expiry rule was cleared.'
    FROM @Cleared X JOIN dbo.MsmeCertifications C ON C.Id = X.Id;

    UPDATE BI SET BI.IsEligibleForBenefits = 1, BI.IsEligibleForFinancial = 1
    FROM dbo.MsmeBasicInformation BI
    JOIN (SELECT DISTINCT Unit FROM @Cleared) U ON U.Unit = BI.ZedId
    WHERE (ISNULL(BI.IsEligibleForBenefits, 0) = 0 OR ISNULL(BI.IsEligibleForFinancial, 1) = 0)
      AND NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications S
                      WHERE (S.ZedId = BI.ZedId OR S.ZedId LIKE BI.ZedId + '[_]R[_]%')
                        AND UPPER(LTRIM(RTRIM(S.CertificationPhase))) IN ('SUSPENDED', 'WITHDRAWN'));

    DECLARE @line nvarchar(400);
    DECLARE r CURSOR LOCAL FAST_FORWARD FOR
        SELECT CONCAT(N'  cleared EXPIRED: ', X.ZedId, N' ', X.Certification, N' certified ', CONVERT(char(10), X.CertifiedOn, 120),
                      N' valid till ', CONVERT(char(10), DATEADD(MONTH, ISNULL(T.ValidityMonths, 36), CAST(X.CertifiedOn AS date)), 120),
                      N' -> ', C.CertificationPhase)
        FROM @Cleared X JOIN dbo.MsmeCertifications C ON C.Id = X.Id
        LEFT JOIN dbo.SectionTypes T ON T.SectionType = X.Certification AND T.IsCertificationLevel = 1
        ORDER BY X.ZedId, X.Certification;
    OPEN r;
    FETCH NEXT FROM r INTO @line;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        PRINT @line;
        FETCH NEXT FROM r INTO @line;
    END
    CLOSE r;
    DEALLOCATE r;

    IF @List = 1
        SELECT X.ZedId, X.Certification, CAST(X.CertifiedOn AS date) AS CertifiedOn,
               DATEADD(MONTH, ISNULL(T.ValidityMonths, 36), CAST(X.CertifiedOn AS date)) AS ValidTill, C.CertificationPhase AS Phase
        FROM @Cleared X JOIN dbo.MsmeCertifications C ON C.Id = X.Id
        LEFT JOIN dbo.SectionTypes T ON T.SectionType = X.Certification AND T.IsCertificationLevel = 1
        ORDER BY X.ZedId, X.Certification;
END;
GO

CREATE OR ALTER PROCEDURE dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED
(
    @ZedId varchar(50) = NULL,
    @Certification varchar(50) = NULL
)
AS
BEGIN
    -- V4 0230 (2026-12-18, Admin review V1 / V8): the one validity rule, dbo.FN_V4_CERTIFICATE_STATUS (header of migration
    -- 0230): every certification level on its own validity (T.ValidityMonths), by date, the renewal copy (ZedId_R_n) too.
    -- Earlier versions: V4 0205 (every level, a lower level kept while a higher certificate was valid), V4 0186 handholding
    -- (benefits stay while the unit's handholding runs), V4 0079 (the rule the job had for the three:
    -- (C.Certification = 'Bronze' AND (C.CertificationStatus = 16 ...), V4 0046 (validity from the level).
    -- Unchanged: a record without a phase (NULL) is left as it was.
    SET NOCOUNT ON;

    -- A flag left by an earlier rule, or a validity the Admin lengthened since: cleared first.
    EXEC dbo.SP_V4_CLEAR_STALE_EXPIRED @List = 0;

    DECLARE @Expired TABLE (ZedId varchar(50), Unit varchar(50), Certification varchar(50), OldPhase varchar(50));

    UPDATE C SET C.CertificationPhase = 'EXPIRED'
    OUTPUT inserted.ZedId, X.Unit, inserted.Certification, deleted.CertificationPhase INTO @Expired (ZedId, Unit, Certification, OldPhase)
    FROM MsmeCertifications C
    CROSS APPLY (SELECT CASE WHEN CHARINDEX('_', C.ZedId) > 0 THEN LEFT(C.ZedId, CHARINDEX('_', C.ZedId) - 1) ELSE C.ZedId END AS Unit) X
    INNER JOIN Msme M ON M.ZedId = X.Unit
    INNER JOIN Users U ON U.UserId = X.Unit
    WHERE (C.ZedId = X.Unit OR C.ZedId LIKE X.Unit + '[_]R[_]%')
      AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
      AND UPPER(LTRIM(RTRIM(C.CertificationPhase))) NOT IN ('EXPIRED', 'WITHDRAWN')
      AND dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate) = 'EXPIRED';

    INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)
    SELECT E.ZedId, E.Certification, E.OldPhase, 'EXPIRED', GETDATE(), N'The certificate''s validity is over.'
    FROM @Expired E;

    -- Syncing the benefits flag, only when no certificate of the unit still stands.
    UPDATE BI
    SET BI.IsEligibleForFinancial = 0,
        BI.IsEligibleForBenefits  = CASE WHEN dbo.fn_IsHandholdingInProgress(BI.ZedId) = 1 THEN 1 ELSE 0 END
    FROM MsmeBasicInformation BI
    INNER JOIN (SELECT DISTINCT Unit FROM @Expired) E ON BI.ZedId = E.Unit
    WHERE (BI.IsEligibleForBenefits = 1 OR BI.IsEligibleForFinancial = 1)
      AND NOT EXISTS (
          SELECT 1 FROM MsmeCertifications H
          WHERE (H.ZedId = BI.ZedId OR H.ZedId LIKE BI.ZedId + '[_]R[_]%')
            AND (H.CertificationStatus = 16 OR (H.CertificationStatus = 6 AND (H.DaCertificateNo IS NOT NULL OR ISNULL(H.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
            AND dbo.FN_V4_CERTIFICATE_STATUS(H.Certification, H.CertificationPhase, H.CertificationStatusDate) NOT IN ('EXPIRED', 'WITHDRAWN', 'SUSPENDED', 'PENDING', 'REJECTED'));
END
GO

-- Once: the certificates the earlier rule flagged EXPIRED that are valid by the Admin's validity.
PRINT CONCAT(DB_NAME(), N': certificates flagged EXPIRED but still valid by the level''s validity:');
EXEC dbo.SP_V4_CLEAR_STALE_EXPIRED @List = 0;
GO
