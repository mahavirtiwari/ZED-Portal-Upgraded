-- V4 0138 (2026-12-05, the product owner after the Master Admin audit: "The Silver onsite TAT isn't set" - "please fix", with the
-- proposed days for Silver, Gold and ZED-X). Run on ZEDCS_V2_LIVE, after 0101 and 0127. Safe to re-run.
--
-- On zedv3 Administration -> TAT had days only for Bronze, so the Silver, Gold and ZED-X cases showed "No TAT set" on the
-- monitoring page. Once (marker: the extended property V4_0138_LevelTatDays on dbo.TatStatusDays), each of these levels that
-- has no days at all gets the agreed days per status (dbo.TatStatusDays; Module NULL = the assessment TAT):
--   1 payment done, documents pending 7 | 2 desktop scheduled 3 | 3 desktop in progress 7 | 4 desktop NC 30 | 5 desktop QC 3 |
--   6 desktop completed 3 | 8 site scheduled 7 | 9 parameters distributed 3 | 13 submitted through the app 3 | 14 site NC 60 |
--   15 site QC 5.
-- A level that already has a day for any status is left as the Admin set it. The Admin changes them in Administration -> TAT.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID(N'dbo.TatStatusDays', N'U') IS NULL OR COL_LENGTH('dbo.TatStatusDays', 'Module') IS NULL
    THROW 50138, '0138 needs dbo.TatStatusDays with its Module column (migrations 0101 and 0127, on ZEDCS_V2_LIVE).', 1;
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0
               AND major_id = OBJECT_ID(N'dbo.TatStatusDays') AND name = N'V4_0138_LevelTatDays')
BEGIN
    -- Module is NULL on every assessment row (0127's incentive rows carry 'Incentives').
    EXEC sp_executesql N'
        INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, UpdatedBy, UpdatedOn, Module)
        SELECT L.Certification, D.StatusCode, D.Days, ''V4 0138'', GETDATE(), NULL
        FROM (VALUES (''Silver''), (''Gold''), (''ZEDX'')) AS L (Certification)
        CROSS JOIN (VALUES (''1'', 7), (''2'', 3), (''3'', 7), (''4'', 30), (''5'', 3), (''6'', 3), (''8'', 7), (''9'', 3),
                           (''13'', 3), (''14'', 60), (''15'', 5)) AS D (StatusCode, Days)
        WHERE NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = L.Certification AND T.Module IS NULL)
          AND NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = L.Certification AND T.StatusCode = D.StatusCode);
        PRINT CONCAT(DB_NAME(), N'': '', @@ROWCOUNT, N'' TAT day(s) added for Silver, Gold and ZED-X.'');';
    EXEC sys.sp_addextendedproperty @name = N'V4_0138_LevelTatDays', @value = N'2026-12-05',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'TatStatusDays';
END
GO
