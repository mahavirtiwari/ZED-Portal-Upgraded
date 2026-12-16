-- V4 0184 (2026-12-16, the user: "From the live database schema, In main system (certification) what validations are missing in
-- main (ZEDV4)? ... suggest how to incorporate now", then "Yes, start ... for main"; decisions: a TAN is corrected only where one
-- already existed, as on live; the suspension and expiry jobs stay off until this is in). Runs on ZEDCS_V2_LIVE; safe to re-run.
--
-- The old portal (loginzed, schema of 15-12-2026) added, after our legacy export of 19-09-2026, what the rules of 0185 / 0186 read:
--   MsmeBasicInformation.IsEligibleForFinancial      int NULL, default 1 (DF_IsEligibleForFinancial_Default, the live name).
--       0 = financial assistance stopped (a suspended, withdrawn or expired certificate) while IsEligibleForBenefits may stay 1
--       for a unit whose handholding is still running. V4's scheme rules already read it (SchemeEligibility "financialBlocked",
--       SchemeUnit.EligibleForFinancial; empty = allowed). Filled once from IsEligibleForBenefits (a unit without benefits has no
--       financial assistance either); only the rows still empty are filled, so a re-run changes nothing.
--   ManualUpdatePaymentDetails.OldTanNumber          varchar(50) NULL: the TAN before a manual correction (0186).
--   dbo.fn_IsHandholdingInProgress(@ZedId)           1 while the unit's handholding is running: a milestone started (status 6
--       or more) and milestone 3 of that level not accepted (100), or milestone 3 accepted and the level's Technology Upgradation
--       not closed (16 paid / 17 closed). The live text, reading ZED_CONSULTANT.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50184, '0184 runs on ZEDCS_V2_LIVE.', 1;
GO

IF COL_LENGTH('dbo.MsmeBasicInformation', 'IsEligibleForFinancial') IS NULL
    ALTER TABLE dbo.MsmeBasicInformation ADD IsEligibleForFinancial int NULL
        CONSTRAINT DF_IsEligibleForFinancial_Default DEFAULT ((1));
GO
UPDATE dbo.MsmeBasicInformation
SET IsEligibleForFinancial = CASE WHEN IsEligibleForBenefits = 0 THEN 0 ELSE 1 END
WHERE IsEligibleForFinancial IS NULL;
GO

IF COL_LENGTH('dbo.ManualUpdatePaymentDetails', 'OldTanNumber') IS NULL
    ALTER TABLE dbo.ManualUpdatePaymentDetails ADD OldTanNumber varchar(50) NULL;
GO

CREATE OR ALTER FUNCTION dbo.fn_IsHandholdingInProgress (@ZedId varchar(50))
RETURNS bit
AS
BEGIN
    DECLARE @Result bit = 0;

    -- 1. A milestone started (status 6 or more) and milestone 3 of that level not accepted yet.
    IF EXISTS (
        SELECT 1
        FROM ZED_CONSULTANT.dbo.MsmeCertifications C1
        WHERE C1.ZedId = @ZedId
          AND C1.NcCount IN (1, 2, 3)
          AND C1.CertificationStatus >= 6
          AND NOT EXISTS (
              SELECT 1
              FROM ZED_CONSULTANT.dbo.MsmeCertifications C2
              WHERE C2.ZedId = C1.ZedId
                AND C2.Certification = C1.Certification
                AND C2.NcCount = 3
                AND C2.CertificationStatus = 100
          )
    )
        SET @Result = 1;

    -- 2. Milestone 3 accepted (100), but the level's Technology Upgradation not closed (16 paid / 17 closed).
    ELSE IF EXISTS (
        SELECT 1
        FROM ZED_CONSULTANT.dbo.MsmeCertifications C3
        WHERE C3.ZedId = @ZedId
          AND C3.NcCount = 3
          AND C3.CertificationStatus = 100
          AND NOT EXISTS (
              SELECT 1
              FROM ZED_CONSULTANT.dbo.FinancialAssistance FA
              WHERE FA.ZedId = C3.ZedId
                AND FA.CertificationType = C3.Certification
                AND FA.TechUpgradeStatus IN (16, 17)
          )
    )
        SET @Result = 1;

    RETURN @Result;
END
GO
