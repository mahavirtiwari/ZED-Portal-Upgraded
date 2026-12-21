-- V4 0264 (2026-12-22, the user's approved NC review design "nc-review-view-first-design.html": the conformance buttons of an NC
-- reply stay locked until the assessor has opened the unit's reply; the user then: "In a particular checkpoint, till all
-- evidences are not being opened, their respective conformance level should not be visible").
-- Runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE (a surveillance round's NC is reviewed on its own database). Additive and safe to
-- re-run: two nullable columns on each of three existing legacy tables, nothing else.
--
-- Which file of the unit's NC reply the reviewing assessor opened, kept per file (the last assessor who opened it, and when):
--   dbo.MsmeEvidences.NcViewedBy / NcViewedOn         the round's reply document (the evidence PDF) of the requirement
--   dbo.MsmePhotos.NcViewedBy / NcViewedOn            Bronze: a reply photo of a checkpoint (OptionCode, migration 0263)
--   dbo.SaRequirementPhotos.NcViewedBy / NcViewedOn   other levels: the same
-- Written only by the staff pages' "viewed" call of the assessor who answers the round (desktop or site); a file another user
-- opened counts as not opened for this assessor. NULL everywhere else; the legacy procedures name their columns, so none changes.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50264, '0264 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO
IF OBJECT_ID(N'dbo.MsmeEvidences', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.MsmeEvidences', N'NcViewedBy') IS NULL ALTER TABLE dbo.MsmeEvidences ADD NcViewedBy varchar(50) NULL;
    IF COL_LENGTH(N'dbo.MsmeEvidences', N'NcViewedOn') IS NULL ALTER TABLE dbo.MsmeEvidences ADD NcViewedOn datetime NULL;
END
GO
IF OBJECT_ID(N'dbo.MsmePhotos', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.MsmePhotos', N'NcViewedBy') IS NULL ALTER TABLE dbo.MsmePhotos ADD NcViewedBy varchar(50) NULL;
    IF COL_LENGTH(N'dbo.MsmePhotos', N'NcViewedOn') IS NULL ALTER TABLE dbo.MsmePhotos ADD NcViewedOn datetime NULL;
END
GO
IF OBJECT_ID(N'dbo.SaRequirementPhotos', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.SaRequirementPhotos', N'NcViewedBy') IS NULL ALTER TABLE dbo.SaRequirementPhotos ADD NcViewedBy varchar(50) NULL;
    IF COL_LENGTH(N'dbo.SaRequirementPhotos', N'NcViewedOn') IS NULL ALTER TABLE dbo.SaRequirementPhotos ADD NcViewedOn datetime NULL;
END
GO
