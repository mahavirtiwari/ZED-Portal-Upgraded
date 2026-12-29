-- database\migrations\0296_benefit_dates_after_registration.sql  (ZEDCS_V2_LIVE; after 0016 and 0105). Safe to re-run.
--
-- 2026-12-29 (the user, rule 19: "certification date, testing date, quality date, and invoice dates will only be after the date of
-- registration of the unit. Put the checkbox"): Financial Assistance.
--   1. dbo.FinancialAssistance.RegistrationDatesConfirmedOn: when the unit ticked, at the final submit, that the certificate and invoice
--      dates are after its registration in ZED. NULL on a claim submitted before: the rule never applies to it, its corrections neither.
--   2. The disclaimers the Admin saved (Texts): the standard sentence on the certificate's date is replaced where it still stands word
--      for word; a sentence the Admin changed is left as it is and listed below. The scheme's own disclaimer and its two date fields
--      (dbo.Incentives.SchemeJson) are brought up to date by the portal itself (SchemeTemplates.Upgrade, version 5).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50296, '0296 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH(N'dbo.FinancialAssistance', N'RegistrationDatesConfirmedOn') IS NULL
    ALTER TABLE dbo.FinancialAssistance ADD RegistrationDatesConfirmedOn datetime NULL;
GO
IF OBJECT_ID(N'dbo.V4ContentBlocks', N'U') IS NOT NULL
BEGIN
    DECLARE @old nvarchar(600) = N'The date of product/systems/testing Certification, for which the financial assistance is being claimed, must be after the date of ZED Certification. Claim for Certifications which have been procured earlier from the date of ZED Certification will not be entertained.';
    DECLARE @new nvarchar(600) = N'The date of product/systems/testing Certification, for which the financial assistance is being claimed, and the date of its invoice/bill must be after the date of the unit''s registration in ZED. Claims with a Certification or an invoice/bill dated on or before the date of registration in ZED will not be entertained.';

    UPDATE dbo.V4ContentBlocks SET BodyHtml = REPLACE(BodyHtml, @old, @new), UpdatedOn = SYSUTCDATETIME()
    WHERE BlockKey IN ('msme.schemes.disclaimer', 'msme.scheme.disclaimer', 'app.msme.schemes.fa.disclaimer') AND CHARINDEX(@old, BodyHtml) > 0;
    PRINT CONCAT(N'0296: saved disclaimers brought up to date: ', @@ROWCOUNT);

    DECLARE @own nvarchar(400) = (SELECT STRING_AGG(BlockKey, ', ') FROM dbo.V4ContentBlocks
        WHERE BlockKey IN ('msme.schemes.disclaimer', 'msme.scheme.disclaimer', 'app.msme.schemes.fa.disclaimer') AND BodyHtml IS NOT NULL AND CHARINDEX(@new, BodyHtml) = 0);
    IF @own IS NOT NULL PRINT CONCAT(N'0296: the Admin''s own wording kept; please check the sentence on the dates in Texts: ', @own);
END
GO
PRINT N'0296: done.';
