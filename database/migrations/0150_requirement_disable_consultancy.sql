-- Run on ZED_CONSULTANT (after 0113, which gave it the questionnaire tables). Additive and safe to re-run.
-- 2026-12-09 (the user: "keep option to disable requirements also"): the Consultancy questionnaire's requirements can be
-- disabled (dbo.Requirements.IsDisabled: 1 = disabled; NULL or 0 = in use). A disabled requirement is left out of the
-- handholding copy made at a milestone payment from then on (Zed.Portal ConsultancyParameters, as for disabled parameters);
-- copies already made keep it.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_CONSULTANT'
    THROW 50150, '0150_requirement_disable_consultancy runs on ZED_CONSULTANT only.', 1;
GO
IF COL_LENGTH('dbo.Requirements', 'IsDisabled') IS NULL
    ALTER TABLE dbo.Requirements ADD IsDisabled bit NULL;
GO
