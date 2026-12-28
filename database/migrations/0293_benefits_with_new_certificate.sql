-- V4 0293 (2026-12-29, the user: "in case of renewal, all the benefits will also be applicable after getting the certificate
-- renewed. Means certificate should also be active."). Run on ZEDCS_V2_LIVE only, after 0196 and 0230. Safe to re-run.
--
-- The suspension, withdrawal and expiry jobs set MsmeBasicInformation.IsEligibleForBenefits / IsEligibleForFinancial to 0. A new
-- certificate gives both back in SP_MONITORING_RA_FINAL_SUBMIT, SP_V4_RA_FINAL_SUBMIT and SP_V4_DA_FINAL_SUBMIT (0186), but a
-- level certified at the desktop by SP_MONITORING_DA_FINAL_SUBMIT (Bronze, ZED-X, a level the Admin added), or ZED-X in
-- SP_V4_DA_FINAL_SUBMIT, never did: an expired Bronze renewed at the desktop stayed "not eligible for benefits".
--   1. dbo.SP_V4_UPGRADE_LOWER_LEVELS, which both final submits call after certifying: also gives both flags back when the
--      level's certificate is now active (as 0186 does on the other paths). Its rule for the lower levels is that of 0196.
--   2. Once (extended property V4_0293_BenefitsWithNewCertificate on dbo.MsmeBasicInformation): the units left at 0 that way: a
--      certificate was suspended, withdrawn or expired (CertificationPhaseChangeHistory) and the unit was certified after that,
--      with its highest certificate active now. A unit without such a history is left as it is (blocked by the ZED team).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50293, '0293 runs on ZEDCS_V2_LIVE.', 1;
IF OBJECT_ID(N'dbo.SP_V4_UPGRADE_LOWER_LEVELS', N'P') IS NULL OR OBJECT_ID(N'dbo.FN_V4_CERTIFICATE_STATUS', N'FN') IS NULL
    OR COL_LENGTH('dbo.MsmeBasicInformation', 'IsEligibleForFinancial') IS NULL
    THROW 50293, 'Run 0184, 0196 and 0230 first.', 1;
GO

CREATE OR ALTER PROCEDURE dbo.SP_V4_UPGRADE_LOWER_LEVELS
    @ZedId varchar(50),
    @CertificationType varchar(50)
AS
BEGIN
    -- V4 0196: a certified level ends the lower levels' certificates (header of migration 0196).
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications
                   WHERE ZedId = @ZedId AND Certification = @CertificationType
                     AND ((CertificationStatus = 16 AND SaCertificateNo IS NOT NULL) OR (CertificationStatus = 6 AND DaCertificateNo IS NOT NULL)))
        RETURN;

    -- V4 0293: the benefits come back with the certificate, whichever way the level was certified (header of migration 0293).
    UPDATE BI SET BI.IsEligibleForBenefits = 1, BI.IsEligibleForFinancial = 1
    FROM dbo.MsmeBasicInformation BI
    WHERE BI.ZedId = @ZedId AND (BI.IsEligibleForBenefits = 0 OR BI.IsEligibleForFinancial = 0)
      AND EXISTS (SELECT 1 FROM dbo.MsmeCertifications C
                  WHERE C.ZedId = @ZedId AND C.Certification = @CertificationType AND C.CertificationStatus IN (6, 16)
                    AND dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate) NOT IN ('SUSPENDED', 'WITHDRAWN', 'EXPIRED'));

    DECLARE @order int = (SELECT TOP (1) ISNULL(OrderNo, 0) FROM dbo.SectionTypes WHERE SectionType = @CertificationType AND IsCertificationLevel = 1);
    IF @order IS NULL RETURN;

    UPDATE C
    SET CertificationPhase = 'UPGRADED', RestrictMail = CONCAT(@CertificationType, ' Certified'), FirstSurveDueDate = NULL, SecondSurveDueDate = NULL
    FROM dbo.MsmeCertifications C
    JOIN dbo.SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
    WHERE C.ZedId = @ZedId AND C.Certification <> @CertificationType AND ISNULL(T.OrderNo, 0) < @order
      AND ((C.CertificationStatus = 16 AND C.SaCertificateNo IS NOT NULL) OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL))
      AND ISNULL(C.CertificationPhase, '') NOT IN ('UPGRADED', 'WITHDRAWN', 'EXPIRED', 'REJECTED');
END;
GO

IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.MsmeBasicInformation') AND minor_id = 0
           AND name = N'V4_0293_BenefitsWithNewCertificate')
BEGIN
    PRINT 'Benefits of units certified again: already given back (0293 ran before).';
    RETURN;
END

BEGIN TRANSACTION;

DECLARE @Units TABLE (ZedId varchar(50));

UPDATE BI SET BI.IsEligibleForBenefits = 1, BI.IsEligibleForFinancial = 1
OUTPUT inserted.ZedId INTO @Units (ZedId)
FROM dbo.MsmeBasicInformation BI
CROSS APPLY (
    -- The unit's current certificate (Zed.Portal Documents/CurrentCertificate): the highest level, its own record first.
    SELECT TOP (1) C.CertificationStatusDate AS CertifiedOn,
           dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate) AS Status
    FROM dbo.MsmeCertifications C
    JOIN dbo.SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
    WHERE (C.ZedId = BI.ZedId OR C.ZedId LIKE BI.ZedId + '[_]R[_]%')
      AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
    ORDER BY T.OrderNo DESC, CASE WHEN C.ZedId = BI.ZedId THEN 0 ELSE 1 END, C.CertificationStatusDate DESC, C.Id DESC) K
WHERE (BI.IsEligibleForBenefits = 0 OR BI.IsEligibleForFinancial = 0) AND K.Status NOT IN ('SUSPENDED', 'WITHDRAWN', 'EXPIRED')
  AND EXISTS (SELECT 1 FROM dbo.CertificationPhaseChangeHistory H
              WHERE (H.ZedId = BI.ZedId OR H.ZedId LIKE BI.ZedId + '[_]R[_]%')
                AND UPPER(LTRIM(RTRIM(H.NewPhase))) IN ('SUSPENDED', 'WITHDRAWN', 'EXPIRED') AND H.ChangeDate <= K.CertifiedOn);

INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, StatusType)
SELECT ZedId, 'Benefits open again: the unit was certified again after its certificate was suspended, withdrawn or expired', GETDATE(), 'V4BenefitsRestored'
FROM @Units;

EXEC sys.sp_addextendedproperty @name = N'V4_0293_BenefitsWithNewCertificate', @value = N'2026-12-29',
    @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeBasicInformation';

COMMIT;

DECLARE @n int = (SELECT COUNT(*) FROM @Units);
PRINT CONCAT('Benefits given back to units certified again: ', @n);
GO
