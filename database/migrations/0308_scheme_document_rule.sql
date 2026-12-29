-- database\migrations\0308_scheme_document_rule.sql  (ZEDCS_V2_LIVE; after 0105). Safe to re-run.
--
-- 2026-12-30 (the user, old-versus-new rule 50: "Old rule should be implemented. When we click on document, then only the valid button
-- will be there"): incentive scheme claims, the assessor marks a document only after opening it, and the certificate marked valid needs
-- its source of validation and a screenshot.
--   dbo.FinancialAssistance.DocumentRule (JSON), written by the portal at the final submit:
--     certificates: the fields that were the certificate when the claim was sent; opened: which file, by whom, when.
--   NULL on a claim submitted before: the rule never applies to it, its corrections neither. The source, the remark and the names of the
--   screenshots are kept with the check itself (FormChecks). Nothing is changed in the existing claims.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50308, '0308 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH(N'dbo.FinancialAssistance', N'DocumentRule') IS NULL
    ALTER TABLE dbo.FinancialAssistance ADD DocumentRule nvarchar(max) NULL;
GO
DECLARE @open int = (SELECT COUNT(*) FROM dbo.FinancialAssistance WHERE SchemeCode IS NOT NULL AND DocumentRule IS NULL AND ISNULL(SchemeStatus, 'Draft') NOT IN ('Draft', 'Rejected') AND ISNULL(VerificationStatus, 0) <> 6);
PRINT CONCAT(N'0308: scheme claims already submitted, checked as before: ', @open);
GO
PRINT N'0308: done.';
