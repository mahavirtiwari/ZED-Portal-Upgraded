-- V4 0315 (2026-12-30, the user on rule 59: "if yes is selected, evidence upload will be mandatory ... in case of yes, remark is
-- optional. Make it mandatory, and it will be in bullet form."): at the final stage of a case a Yes needs its evidence and, in
-- certification and surveillance, at least one remark. For applications paid from now on; the earlier ones go on as they were.
-- ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT. Safe to re-run.
--   V4Settings 'Evidence.YesRuleFrom'   when the rule came in (written once), compared with MsmeCertifications.CreatedDate.
-- The pictures are kept where they were (SaRequirementPhotos with its OptionCode, MsmeEvidences.SaPhotoIds).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE', N'ZED_CONSULTANT')
    THROW 50315, '0315 runs on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT.', 1;
GO
IF NOT EXISTS (SELECT 1 FROM dbo.V4Settings WHERE SettingKey = 'Evidence.YesRuleFrom')
    INSERT dbo.V4Settings (SettingKey, SettingValue, UpdatedBy) VALUES ('Evidence.YesRuleFrom', CONVERT(varchar(19), GETDATE(), 126), 'system');
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'dbo.SaRequirementPhotos')
               AND name = N'V4_0315_YesRule')
    EXEC sys.sp_addextendedproperty @name = N'V4_0315_YesRule', @value = N'2026-12-30',
         @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'SaRequirementPhotos';
GO
PRINT CONCAT(DB_NAME(), N': 0315 evidence for Yes ready.');
GO
