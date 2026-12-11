-- V4 0162 (2026-12-11, the user after the Consultancy Master Admin audit: "Please set default 10 days at all stages. Admin will
-- amend the same"). Run on ZED_CONSULTANT after 0101 and 0138 (others: nothing). Safe to re-run.
--
-- On zedv3 Handholding monitoring showed "No TAT set" at every stage but "Submitted by the consultant": 0138 filled only levels
-- with no day at all, and those levels already had that one. Once per database (marker: extended property V4_0162_HandholdingTatDays
-- on dbo.TatStatusDays), every handholding level (Silver, Gold, ZEDX) gets 10 days at each timed stage that has no days yet:
--   1 milestone payment done | 8 allotted to the consulting organisation | 9 consultants allotted |
--   13 submitted by the consultant (closing meeting done) | 15 quality check by the consulting organisation | 16 milestone completed
-- A stage the Admin already set keeps its days; one the Admin clears later stays cleared (the marker stops a second run).
-- The Admin edits them in Administration -> TAT (Handholding).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() LIKE N'%ZED_CONSULTANT' AND OBJECT_ID(N'dbo.TatStatusDays', N'U') IS NULL
    THROW 50162, '0162 needs dbo.TatStatusDays (migration 0101) on ZED_CONSULTANT.', 1;
GO
IF DB_NAME() LIKE N'%ZED_CONSULTANT'
   AND NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0
                   AND major_id = OBJECT_ID(N'dbo.TatStatusDays') AND name = N'V4_0162_HandholdingTatDays')
BEGIN
    INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, UpdatedBy, UpdatedOn)
    SELECT L.C, S.S, 10, 'V4 0162', GETDATE()
    FROM (VALUES ('Silver'), ('Gold'), ('ZEDX')) AS L (C)
    CROSS JOIN (VALUES ('1'), ('8'), ('9'), ('13'), ('15'), ('16')) AS S (S)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = L.C AND T.StatusCode = S.S);
    PRINT CONCAT(DB_NAME(), N': ', @@ROWCOUNT, N' handholding TAT day(s) set to 10.');
    EXEC sys.sp_addextendedproperty @name = N'V4_0162_HandholdingTatDays', @value = N'2026-12-11 default 10 days per stage',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'TatStatusDays';
END
GO
