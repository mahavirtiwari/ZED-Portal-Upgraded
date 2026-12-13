-- Run on ZEDCS_V2_LIVE (after 0051). Additive and safe to re-run.
--
-- 2026-12-13 (Admin audit follow-up): dbo.V4Settings.SettingValue was nvarchar(2000) on main (0051), while the Admin's lists
-- kept there as JSON outgrew it: the ten standard site tour sections already take about 1,500 characters (the page allows 30
-- sections), and observation reasons and submission checklists do the same with longer lists. Saving them failed ("String or
-- binary data would be truncated"). ZED_CONSULTANT and ZED_SURVEILLANCE became nvarchar(max) in 0158; main follows here
-- (no index uses the column). 0051 now only grows the column, so its re-run keeps this width.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50164, '0164 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH(N'dbo.V4Settings', N'SettingValue') <> -1
    ALTER TABLE dbo.V4Settings ALTER COLUMN SettingValue nvarchar(max) NOT NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0164 dbo.V4Settings.SettingValue is nvarchar(max).');
GO
