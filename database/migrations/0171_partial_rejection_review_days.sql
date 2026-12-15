-- V4 0171 (2026-12-15, the user: "Please make 15 days editable in admin"): the days the agency has to review a partial rejection
-- (status 7 / 17) before the portal rejects the case and mails the report (PartialRejectionSweepService), per level. One column
-- of the legacy levels table:
--   dbo.SectionTypes.PartialRejectDays  int NULL  1 to 365; NULL = 15 (the old ZED_Auto_Reject_Expired_NC job's days)
-- Set in Administration -> Certification Levels, "Non-conformities". Main only: the sweep rejects main's cases only.
-- Run on ZEDCS_V2_LIVE. Additive and safe to re-run.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50171, '0171 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH('dbo.SectionTypes', 'PartialRejectDays') IS NULL
    ALTER TABLE dbo.SectionTypes ADD PartialRejectDays int NULL;
GO
