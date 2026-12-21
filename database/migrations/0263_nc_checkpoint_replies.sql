-- V4 0263 (2026-12-21, the user's approved design "ZED MSME app – closing NCs, one checkpoint at a time": "only show those
-- checkpoints where NC is raised and applicant will upload the relevant document and provide the comment against the same").
-- Runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE (a surveillance round's NC is answered on its own database). Additive and safe to
-- re-run: four nullable columns on existing legacy tables, nothing else.
--
-- The unit now replies to an NC round per raised checkpoint (No / Partial) in the ZED MSME app: live camera photos and a comment.
--   dbo.MsmeOptions.MsmeReply          the unit's comment on the round's own checkpoint row (NcCount = the round; up to 500)
--   dbo.MsmeOptions.MsmeRepliedOn      when that reply was complete (photos stored and the evidence PDF written)
--   dbo.MsmePhotos.OptionCode          Bronze: the checkpoint (MsmeOptions.OptionCode of the round) a reply photo answers
--   dbo.SaRequirementPhotos.OptionCode other levels: the same
-- NULL everywhere else: a requirement-level reply of an older app, the assessors' own photos and every earlier row. The legacy
-- procedures name their columns (inserts) or read by name, so they are not changed; the requirement's own reply (MsmeRequirements.
-- MsmeRemarks, MsmeEvidences.SyncedDate, the evidence PDF) is still written, by the server (Zed.Core NcCheckpointReplies).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50263, '0263 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO
IF OBJECT_ID(N'dbo.MsmeOptions', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.MsmeOptions', N'MsmeReply') IS NULL ALTER TABLE dbo.MsmeOptions ADD MsmeReply nvarchar(500) NULL;
    IF COL_LENGTH(N'dbo.MsmeOptions', N'MsmeRepliedOn') IS NULL ALTER TABLE dbo.MsmeOptions ADD MsmeRepliedOn datetime NULL;
END
GO
IF OBJECT_ID(N'dbo.MsmePhotos', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.MsmePhotos', N'OptionCode') IS NULL
    ALTER TABLE dbo.MsmePhotos ADD OptionCode varchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.SaRequirementPhotos', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.SaRequirementPhotos', N'OptionCode') IS NULL
    ALTER TABLE dbo.SaRequirementPhotos ADD OptionCode varchar(50) NULL;
GO
