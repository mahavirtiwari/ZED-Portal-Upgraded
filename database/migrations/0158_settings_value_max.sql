-- Run on ZED_CONSULTANT and ZED_SURVEILLANCE. Additive and safe to re-run.
--
-- 2026-12-10 (the user: rejection reasons "can be configured in admin"): dbo.V4Settings.SettingValue was nvarchar(400) on
-- ZED_CONSULTANT and ZED_SURVEILLANCE (0011; only main grew, to nvarchar(2000), in 0051). The Admin's lists kept there as JSON
-- (Admin -> Rejection reasons of the Consultant Organisations and the surveillance agencies, observation reasons and the like)
-- are longer than 400 characters, so saving them failed ("String or binary data would be truncated") and the standard list
-- stayed. The value becomes nvarchar(max) there (no index uses it). Main keeps 0051's nvarchar(2000) (0051 would shrink a
-- wider column again on its re-run); a reason list is kept to 2000 characters on every portal (RejectionReasons.MaxStored).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZED_CONSULTANT', N'ZED_SURVEILLANCE')
    THROW 50158, '0158 runs on ZED_CONSULTANT and ZED_SURVEILLANCE.', 1;
GO
IF COL_LENGTH(N'dbo.V4Settings', N'SettingValue') <> -1
    ALTER TABLE dbo.V4Settings ALTER COLUMN SettingValue nvarchar(max) NOT NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0158 dbo.V4Settings.SettingValue is nvarchar(max).');
GO
