-- V4 0131 (2026-12-03, the product owner approved "Contact person details" in MSME registration). Run on ZEDCS_V2_LIVE.
-- Additive and safe to re-run.
--
-- Columns on the legacy unit table dbo.Msme (new fields about an existing record; no V4 side table):
--   ContactPersonName         the contact person the unit gave at registration (web step 2 pop-up, ZED MSME app e-mail screen)
--   ContactPersonDesignation  that person's designation
--   ContactPersonMobile       10 digits, as the Udyam step checks a mobile
--   ContactPersonEmail        the e-mail verified by OTP at registration (the same address as PledgeEmailId at that moment;
--                             PledgeEmailId changes later with the profile's Change e-mail, this stays as given)
-- All NULL for units registered before 0131 and for registrations from app builds that do not send them. The portal writes
-- them with an UPDATE by ZedId right after SP_MSME_INSERT_UDYAM_DETAILS (the procedure is not changed).
--
-- Checked on a migrated copy (2026-12-03): no trigger on dbo.Msme; the procedures that copy Msme rows
-- (SP_MSME_DISABLE_PLANT -> MsmeDeletedRecords, SP_MSME_REVERT_DISABLED_PLANT -> Msme, SP_MSME_UPDATE_PROFILE and
-- SP_MSME_UPDATE_UDYAM_DETAILS -> MsmeUpdatedRecords) and SP_MSME_INSERT_UDYAM_DETAILS name their columns, so the new
-- columns do not break them; MsmeDeletedRecords / MsmeUpdatedRecords are not changed.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50131, '0131 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonName') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonName nvarchar(150) NULL;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonDesignation') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonDesignation nvarchar(150) NULL;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonMobile') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonMobile varchar(10) NULL;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonEmail') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonEmail varchar(200) NULL;
GO
