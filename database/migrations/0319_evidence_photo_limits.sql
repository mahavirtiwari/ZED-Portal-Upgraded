-- V4 0319 (2027-01-02, the user on rule 77: "3 picture restriction ... To be flexible in the system. Admin can control the same"):
-- the Admin sets how many photos a listed evidence and a checkpoint without one take (V4Settings 'Evidence.PhotoLimits', written by
-- the page; none = 3 and 5 as before). An evidence keeps the ids of its photos in MsmeEvidences.SaPhotoIds, up to 50 characters
-- each: varchar(200) held only three of them, so it is widened for up to 10.
-- Run on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Safe to re-run; no value changes.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE' AND DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50319, '0319 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
IF COL_LENGTH('dbo.MsmeEvidences', 'SaPhotoIds') IS NULL
    THROW 50319, 'Run 0043 first.', 1;
GO
IF COL_LENGTH('dbo.MsmeEvidences', 'SaPhotoIds') BETWEEN 1 AND 999
    ALTER TABLE dbo.MsmeEvidences ALTER COLUMN SaPhotoIds varchar(1000) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE major_id = OBJECT_ID(N'dbo.MsmeEvidences') AND name = N'V4_0319_PhotoLimits')
    EXEC sys.sp_addextendedproperty @name = N'V4_0319_PhotoLimits', @value = N'2027-01-02',
         @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeEvidences';
GO
PRINT CONCAT(DB_NAME(), N': 0319 evidence photo limits ready.');
GO
