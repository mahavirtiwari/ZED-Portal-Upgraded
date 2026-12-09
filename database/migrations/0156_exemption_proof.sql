-- Run on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE. Additive and safe to re-run.
-- 2026-12-09 (the user: "When desktop assessor is exempting any parameter, he has to provide verification url and screenshot
-- for the same"): the proof of an exemption from the remote / site assessment, as columns of the existing table
-- dbo.MsmeSections (the row whose IsAssessmentExcempted the desktop assessor sets to Yes):
--   ExemptionUrl          where the assessor verified the certificate (http / https);
--   ExemptionRemarks      the assessor's optional remarks;
--   ExemptionScreenshots  the generated names of the uploaded screenshots, separated by '|' (stored like the evidence
--                         validation screenshots, under Uploads/DA/{ZedId}/{Level}/{SectionCode}.Exemption/);
--   ExemptedBy/On         who saved the exemption and when;
--   ExemptionWithdrawnBy/On  set when the exemption goes back to No (the assessor before the final submit, or the Master
--                         Admin's withdrawal at status 5, 6 or 8): the proof is kept for the record, marked withdrawn.
-- Consultancy and Surveillance get the same columns so the shared section reads find them on every portal.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE' AND DB_NAME() NOT LIKE N'%ZED_CONSULTANT' AND DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50156, '0156_exemption_proof runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE only.', 1;
GO
IF COL_LENGTH('dbo.MsmeSections', 'ExemptionUrl') IS NULL
    ALTER TABLE dbo.MsmeSections ADD ExemptionUrl nvarchar(500) NULL;
GO
IF COL_LENGTH('dbo.MsmeSections', 'ExemptionRemarks') IS NULL
    ALTER TABLE dbo.MsmeSections ADD ExemptionRemarks nvarchar(1000) NULL;
GO
IF COL_LENGTH('dbo.MsmeSections', 'ExemptionScreenshots') IS NULL
    ALTER TABLE dbo.MsmeSections ADD ExemptionScreenshots varchar(1000) NULL;
GO
IF COL_LENGTH('dbo.MsmeSections', 'ExemptedBy') IS NULL
    ALTER TABLE dbo.MsmeSections ADD ExemptedBy varchar(100) NULL;
GO
IF COL_LENGTH('dbo.MsmeSections', 'ExemptedOn') IS NULL
    ALTER TABLE dbo.MsmeSections ADD ExemptedOn datetime NULL;
GO
IF COL_LENGTH('dbo.MsmeSections', 'ExemptionWithdrawnBy') IS NULL
    ALTER TABLE dbo.MsmeSections ADD ExemptionWithdrawnBy varchar(100) NULL;
GO
IF COL_LENGTH('dbo.MsmeSections', 'ExemptionWithdrawnOn') IS NULL
    ALTER TABLE dbo.MsmeSections ADD ExemptionWithdrawnOn datetime NULL;
GO
