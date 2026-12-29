-- V4 0310 (2026-12-30, the user: an onsite visit whose closing picture carried a wrong phone time): the least hours an onsite
-- visit of a level takes, from the opening to the closing meeting, set by the Admin (Administration -> Certification Levels).
-- A shorter visit is marked on the agency's page; nothing is refused.
-- Run on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Additive and safe to re-run.
--
-- Columns on the legacy levels table dbo.SectionTypes (as ManDays / SurveillanceManDays of 0101):
--   LeastSiteHours              the site assessment (NULL = no mark)
--   SurveillanceLeastSiteHours  the surveillance visit (the surveillance portal reads its own database's copy)
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50310, '0310 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO
IF COL_LENGTH('dbo.SectionTypes', 'LeastSiteHours') IS NULL
    ALTER TABLE dbo.SectionTypes ADD LeastSiteHours decimal(5, 1) NULL
        CONSTRAINT CK_SectionTypes_LeastSiteHours CHECK (LeastSiteHours BETWEEN 0.5 AND 100);
GO
IF COL_LENGTH('dbo.SectionTypes', 'SurveillanceLeastSiteHours') IS NULL
    ALTER TABLE dbo.SectionTypes ADD SurveillanceLeastSiteHours decimal(5, 1) NULL
        CONSTRAINT CK_SectionTypes_SurveillanceLeastSiteHours CHECK (SurveillanceLeastSiteHours BETWEEN 0.5 AND 100);
GO
PRINT CONCAT(DB_NAME(), N': 0310 least hours on site ready.');
GO
