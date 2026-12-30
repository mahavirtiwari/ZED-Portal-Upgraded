-- V4 0318 (2026-12-30, the user: "Yes." to letting the site exterior picture through after three tries without any sign of a
-- screen, marked for the agency): the mark "Not confirmed as real" of an outside picture of the unit.
-- Run on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT. Additive and safe to re-run.
--
-- A column on the pictures' own legacy tables; NULL = nothing to say (an earlier picture, or one accepted as real):
--   dbo.SaPhotos.NotConfirmedReal                    the site exterior pictures of an assessment, a surveillance or a milestone
--   dbo.FinancialAssistancePhotos.NotConfirmedReal   the unit from outside on the onsite visit of an incentive scheme (main only)
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE', N'ZED_CONSULTANT')
    THROW 50318, '0318 runs on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT.', 1;
GO
IF COL_LENGTH('dbo.SaPhotos', 'NotConfirmedReal') IS NULL
    ALTER TABLE dbo.SaPhotos ADD NotConfirmedReal bit NULL;
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE' AND COL_LENGTH('dbo.FinancialAssistancePhotos', 'NotConfirmedReal') IS NULL
    ALTER TABLE dbo.FinancialAssistancePhotos ADD NotConfirmedReal bit NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0318 mark of the outside pictures ready.');
GO
