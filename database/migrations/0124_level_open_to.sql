-- V4 0124 (2026-12-03, the product owner on Administration -> Certification Levels: "How I can decide the certification
-- level is not visible for particular sector (Manufacturing or service)"). Run on ZEDCS_V2_LIVE. Additive and safe to re-run.
--
-- Column on the legacy levels table dbo.SectionTypes (a new field about an existing record):
--   OpenTo  which units may apply for the level: 'Manufacturing', 'Services', or NULL = both (every level today).
-- The unit's category is its sector's type (dbo.Sectors.SectorType, migration 0025; Master -> Sectors). The MSME dashboard
-- does not offer a level to a unit of the other category and the payment step refuses it; a unit that already paid or
-- started the level keeps it. Legacy INSERTs into dbo.SectionTypes name their columns (0028, 0065, 0086, 0101 added columns).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50124, '0124 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH('dbo.SectionTypes', 'OpenTo') IS NULL
    ALTER TABLE dbo.SectionTypes ADD OpenTo varchar(20) NULL;
GO
IF OBJECT_ID(N'dbo.CK_SectionTypes_OpenTo', N'C') IS NULL
    EXEC (N'ALTER TABLE dbo.SectionTypes WITH CHECK ADD CONSTRAINT CK_SectionTypes_OpenTo CHECK (OpenTo IS NULL OR OpenTo IN (''Manufacturing'', ''Services''));');
GO
