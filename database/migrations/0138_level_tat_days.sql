-- V4 0138 (2026-12-05, the product owner after the Master Admin audit: "The Silver onsite TAT isn't set" - "please fix", then
-- "please set for all i will edit later"). Run on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT, after 0101 (and 0127 on
-- ZEDCS_V2_LIVE). Safe to re-run.
--
-- On zedv3 Administration -> TAT had days only for Bronze (main): Silver, Gold and ZED-X, every surveillance and handholding level
-- and every incentive scheme showed "No TAT set". Once per database (markers: extended properties on dbo.TatStatusDays), every
-- level / scheme that has no days at all gets starting days per status (dbo.TatStatusDays). A level or scheme that already has a
-- day for any status is left as the Admin set it. The Admin edits them in Administration -> TAT (and TAT -> Incentives).
--
-- ZED Certification (main; levels Bronze, Silver, Gold, ZEDX) and Surveillance (same levels), by status number:
--   main:         1 payment done, documents pending 7 | 2 desktop scheduled 3 | 3 desktop in progress 7 | 4 desktop NC 30 |
--                 5 desktop QC 3 | 6 desktop completed 3 | 8 site scheduled 7 | 9 parameters distributed 3 |
--                 13 submitted through the app 3 | 14 site NC 60 | 15 site QC 5
--   surveillance: 1 desktop scheduled 3 | 2 desktop started 3 | 3 desktop in progress 7 | 4 desktop NC 30 | 5 desktop QC 3 |
--                 6 desktop completed 3 | 8 site scheduled 7 | 9 parameters distributed 3 | 13 submitted 3 | 14 site NC 60 |
--                 15 site QC 5
-- Handholding (ZED_CONSULTANT; levels Silver, Gold, ZEDX): 1 milestone payment done 7 | 8 allotted to the consulting
--   organisation 7 | 9 consultants allotted 30 | 13 submitted by the consultant 7 | 15 quality check by the organisation 7
-- Incentives (main, Module 'Incentives', one set per scheme code of dbo.Incentives): Submitted 3 | WithAgency 3 |
--   WithAssessor 2 | Verifying 15 | Correction 15 | OnsiteAllot 3 | OnsiteWithAgency 3 | OnsiteWithAssessor 2 | OnsiteVisit 15 |
--   Qc 5 | Approved 30 | OnHold 30
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID(N'dbo.TatStatusDays', N'U') IS NULL
    THROW 50138, '0138 needs dbo.TatStatusDays (migration 0101; run it on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT).', 1;
GO
-- Levels of the assessment / surveillance / handholding TAT (Module NULL on main; no Module column on the other two).
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0
               AND major_id = OBJECT_ID(N'dbo.TatStatusDays') AND name = N'V4_0138_LevelTatDays')
BEGIN
    DECLARE @kind varchar(20) =
        CASE WHEN DB_NAME() LIKE N'%ZED_CONSULTANT' THEN 'handholding'
             WHEN DB_NAME() LIKE N'%ZED_SURVEILLANCE' THEN 'surveillance' ELSE 'main' END;
    IF OBJECT_ID(N'tempdb..#Days') IS NOT NULL DROP TABLE #Days;
    CREATE TABLE #Days (Certification varchar(20) NOT NULL, StatusCode varchar(30) NOT NULL, Days int NOT NULL);
    IF @kind = 'handholding'
        INSERT INTO #Days (Certification, StatusCode, Days)
        SELECT L.C, D.S, D.N
        FROM (VALUES ('Silver'), ('Gold'), ('ZEDX')) AS L (C)
        CROSS JOIN (VALUES ('1', 7), ('8', 7), ('9', 30), ('13', 7), ('15', 7)) AS D (S, N);
    ELSE
        INSERT INTO #Days (Certification, StatusCode, Days)
        SELECT L.C, D.S, D.N
        FROM (VALUES ('Bronze'), ('Silver'), ('Gold'), ('ZEDX')) AS L (C)
        CROSS JOIN (VALUES ('1', CASE WHEN @kind = 'main' THEN 7 ELSE 3 END), ('2', 3), ('3', 7), ('4', 30), ('5', 3), ('6', 3),
                           ('8', 7), ('9', 3), ('13', 3), ('14', 60), ('15', 5)) AS D (S, N);

    -- Only levels without any day of their own (main: Module NULL rows; the incentive rows carry 'Incentives').
    IF COL_LENGTH('dbo.TatStatusDays', 'Module') IS NOT NULL
        EXEC sp_executesql N'
            INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, UpdatedBy, UpdatedOn, Module)
            SELECT D.Certification, D.StatusCode, D.Days, ''V4 0138'', GETDATE(), NULL
            FROM #Days D
            WHERE NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = D.Certification AND T.Module IS NULL)
              AND NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = D.Certification AND T.StatusCode = D.StatusCode);
            PRINT CONCAT(DB_NAME(), N'': '', @@ROWCOUNT, N'' TAT day(s) added for the levels.'');';
    ELSE
    BEGIN
        INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, UpdatedBy, UpdatedOn)
        SELECT D.Certification, D.StatusCode, D.Days, 'V4 0138', GETDATE()
        FROM #Days D
        WHERE NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = D.Certification)
          AND NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = D.Certification AND T.StatusCode = D.StatusCode);
        PRINT CONCAT(DB_NAME(), N': ', @@ROWCOUNT, N' TAT day(s) added for the levels.');
    END
    DROP TABLE #Days;
    EXEC sys.sp_addextendedproperty @name = N'V4_0138_LevelTatDays', @value = N'2026-12-05',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'TatStatusDays';
END
GO
-- Incentive schemes (main only: the Module column of 0127 and dbo.Incentives): every scheme code without any day.
IF COL_LENGTH('dbo.TatStatusDays', 'Module') IS NOT NULL AND COL_LENGTH('dbo.Incentives', 'SchemeCode') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0
                   AND major_id = OBJECT_ID(N'dbo.TatStatusDays') AND name = N'V4_0138_IncentiveTatDays')
BEGIN
    EXEC sp_executesql N'
        INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, UpdatedBy, UpdatedOn, Module)
        SELECT S.SchemeCode, D.S, D.N, ''V4 0138'', GETDATE(), ''Incentives''
        FROM (SELECT DISTINCT CAST(LTRIM(RTRIM(SchemeCode)) AS varchar(50)) AS SchemeCode FROM dbo.Incentives
              WHERE NULLIF(LTRIM(RTRIM(SchemeCode)), '''') IS NOT NULL) S
        CROSS JOIN (VALUES (''Submitted'', 3), (''WithAgency'', 3), (''WithAssessor'', 2), (''Verifying'', 15), (''Correction'', 15),
                           (''OnsiteAllot'', 3), (''OnsiteWithAgency'', 3), (''OnsiteWithAssessor'', 2), (''OnsiteVisit'', 15), (''Qc'', 5),
                           (''Approved'', 30), (''OnHold'', 30)) AS D (S, N)
        WHERE NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = S.SchemeCode AND T.Module = ''Incentives'')
          AND NOT EXISTS (SELECT 1 FROM dbo.TatStatusDays T WHERE T.Certification = S.SchemeCode AND T.StatusCode = D.S);
        PRINT CONCAT(DB_NAME(), N'': '', @@ROWCOUNT, N'' incentive TAT day(s) added.'');';
    EXEC sys.sp_addextendedproperty @name = N'V4_0138_IncentiveTatDays', @value = N'2026-12-05',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'TatStatusDays';
END
GO
