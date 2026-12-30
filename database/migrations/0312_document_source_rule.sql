-- V4 0312 (2026-12-30, the user on rules 51 and 52: "Okay, please go ahead."): a document marked "Validation required" is checked
-- at its source by the desktop assessor: Valid with the source and a proof file, Not valid with remarks. For applications paid from
-- now on; the earlier ones go on as they were. ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Safe to re-run.
--   V4Settings 'Evidence.SourceRuleFrom'   when the rule came in (written once), compared with MsmeCertifications.CreatedDate.
-- The verdict, the source and the files are kept where the old portal kept them (MsmeEvidences, ScreenshotPhotos).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50312, '0312 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO
IF NOT EXISTS (SELECT 1 FROM dbo.V4Settings WHERE SettingKey = 'Evidence.SourceRuleFrom')
    INSERT dbo.V4Settings (SettingKey, SettingValue, UpdatedBy) VALUES ('Evidence.SourceRuleFrom', CONVERT(varchar(19), GETDATE(), 126), 'system');
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'dbo.MsmeEvidences')
               AND name = N'V4_0312_SourceRule')
    EXEC sys.sp_addextendedproperty @name = N'V4_0312_SourceRule', @value = N'2026-12-30',
         @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeEvidences';
GO
PRINT CONCAT(DB_NAME(), N': 0312 document source rule ready.');
GO
