-- V4 0305 (2026-12-29, the user on rule 31, asked whether the lower certificates still active or suspended although the unit already
-- holds a higher one should show Upgraded now instead of waiting for their last day: "Yes."). ZEDCS_V2_LIVE, after 0299.
--   As SP_V4_UPGRADE_LOWER_LEVELS does when a level is certified: UPGRADED, the higher level named, no surveillance dates of its own.
--   Only where the unit was certified higher while the certificate was valid (FN_V4_UPGRADED_TO, 0299). EXPIRED, WITHDRAWN, PENDING and
--   REJECTED records are not touched. Each change is kept in CertificationPhaseChangeHistory. Safe to re-run: a re-run finds nothing left.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50305, '0305 runs on ZEDCS_V2_LIVE.', 1;
IF OBJECT_ID(N'dbo.FN_V4_UPGRADED_TO', N'FN') IS NULL
    THROW 50305, 'Run 0299 first (dbo.FN_V4_UPGRADED_TO).', 1;
GO
SET XACT_ABORT ON;
DECLARE @Changed TABLE (ZedId varchar(50), Certification varchar(50), OldPhase varchar(50));

BEGIN TRANSACTION;

UPDATE C SET C.CertificationPhase = 'UPGRADED', C.RestrictMail = CONCAT(UP.Level, ' Certified'), C.FirstSurveDueDate = NULL, C.SecondSurveDueDate = NULL
OUTPUT inserted.ZedId, inserted.Certification, deleted.CertificationPhase INTO @Changed (ZedId, Certification, OldPhase)
FROM dbo.MsmeCertifications C
CROSS APPLY (SELECT dbo.FN_V4_UPGRADED_TO(C.ZedId, C.Certification, C.CertificationStatusDate) AS Level) UP
WHERE ((C.CertificationStatus = 16 AND C.SaCertificateNo IS NOT NULL) OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL))
  AND (CHARINDEX('_', C.ZedId) = 0 OR C.ZedId LIKE '%[_]R[_]%')
  AND UPPER(LTRIM(RTRIM(ISNULL(C.CertificationPhase, '')))) IN ('', 'ACTIVE', 'CERTIFIED', 'SUSPENDED')
  AND UP.Level IS NOT NULL;

INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason)
SELECT ZedId, Certification, OldPhase, 'UPGRADED', GETDATE(), N'The unit was certified at a higher level while this certificate was valid.'
FROM @Changed;

COMMIT;

DECLARE @n int = (SELECT COUNT(*) FROM @Changed);
PRINT CONCAT('Certificates still active or suspended under a higher certificate, now UPGRADED: ', @n);

IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.MsmeCertifications') AND minor_id = 0
               AND name = N'V4_0305_UpgradedNow')
    EXEC sys.sp_addextendedproperty @name = N'V4_0305_UpgradedNow', @value = N'2026-12-29',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeCertifications';
GO
