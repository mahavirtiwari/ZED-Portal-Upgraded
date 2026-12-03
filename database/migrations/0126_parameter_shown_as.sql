-- V4 0126 (2026-12-03, the product owner on Admin -> Masters -> Parameters: "I have added one parameter for an specific
-- sector... Currently it is showing 26."; then "do the same for other modules too"). Run on ZEDCS_V2_LIVE, ZED_CONSULTANT
-- (after 0113, which made its dbo.Sections) and ZED_SURVEILLANCE. Additive and safe to re-run.
--
-- Column on the legacy questionnaire table dbo.Sections of each of the three questionnaires the Admin edits (ZED
-- Certification, the Consultancy / handholding questionnaire, Surveillance):
--   ShownAs  the number a parameter is SHOWN as on every page, app and report of a unit (e.g. 1 for the sector-specific
--            Leadership parameter coded 26), its requirements then numbered {ShownAs}.{RequirementCode}, and the unit's
--            parameter lists sorted by it. NULL = shown as its code (every parameter today). Numbers only, like SectionCode.
-- Display only: the code stays the parameter's identity. The unit's answers, checkpoints, actions, evidence samples, videos
-- and texts are matched to the master questionnaire by SectionType + SectionCode, so codes are never duplicated or renamed.
-- The legacy procedures are not changed (SP_MASTER_GET_SECTIONS reads SELECT *, so the portal sees the column; legacy
-- INSERTs into dbo.Sections name their columns).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT', N'ZED_SURVEILLANCE')
    THROW 50126, '0126 runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE only.', 1;
GO
IF OBJECT_ID(N'dbo.Sections', N'U') IS NULL
    THROW 50126, '0126: dbo.Sections is missing (on ZED_CONSULTANT run 0113 first).', 1;
GO
IF COL_LENGTH('dbo.Sections', 'ShownAs') IS NULL
    ALTER TABLE dbo.Sections ADD ShownAs varchar(9) NULL;
GO
IF OBJECT_ID(N'dbo.CK_Sections_ShownAs', N'C') IS NULL
    EXEC (N'ALTER TABLE dbo.Sections WITH CHECK ADD CONSTRAINT CK_Sections_ShownAs CHECK (ShownAs IS NULL OR (LEN(ShownAs) BETWEEN 1 AND 9 AND ShownAs NOT LIKE ''%[^0-9]%''));');
GO
