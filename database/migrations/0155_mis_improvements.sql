-- V4 0155 (2026-12-09, the product owner reviewed the MIS dashboard and MIS Targets in the Admin login and approved four groups of
-- changes): lower-is-better indicators, figures that are averages or levels rather than monthly totals, action items linked to an
-- indicator, the new portal-counted indicators and programme cards. Run on ZEDCS_V2_LIVE only, after 0129 and 0141. Additive and
-- safe to re-run: every column and constraint is changed only when it is not as wanted yet, the starting rows are inserted only for
-- codes not there yet, and each change of the Admin's own data runs once (extended properties on dbo.MisIndicators / dbo.MisCards).
--
-- Columns on the existing MIS tables (no new tables):
--   dbo.MisIndicators.Direction   'Higher' (higher is better: green at or above GreenAt % of the target, amber at or above AmberAt,
--                                 red below) or 'Lower' (lower is better: green at or under GreenAt %, amber up to AmberAt %, red
--                                 beyond). CK_MisIndicators_Rag follows the direction (Lower: AmberAt above GreenAt).
--   dbo.MisIndicators.Unit        also 'Percent', 'Days' and 'Rating' (portal-counted averages and shares, Zed.Core/Mis/MisMeasures.cs).
--   dbo.MisSnapshotValues.Base    the frozen denominator of an average or share (the cases, answers or pledges it is taken over), so
--                                 a year or a quarter adds frozen months up correctly; NULL for a total.
--   dbo.MisActions.IndicatorId    the indicator an action item is about (optional): the scorecard shows its open items.
--
-- Data (each once, marker in brackets):
--   [V4_0155_LowerIsBetter]  NC raised, rejected and expenditure indicators become lower-is-better (green up to 100 %, amber up to
--                            120 % of the target, or the Admin's limits mirrored).
--   [V4_0155_CertsInZed]     "Silver / Gold certificates issued" move from "Scale certification" to the ZED goal, where their programme
--                            cards and pipeline are (one placement; nothing deleted).
--   [V4_0155_CardsSeeded]    the new programme cards' indicators (an indicator already on a card is left there).
-- New indicators (counted by the portal; blank targets): % of cases within TAT, average days from application to certificate, Bronze
-- conversion, surveillance cases pending, handholding milestones completed, average feedback rating, incentive amount pending.
-- New programme cards: ZED Bronze, Handholding, Surveillance, Incentives, Finance.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50155, '0155 runs on ZEDCS_V2_LIVE only.', 1;
GO
IF OBJECT_ID(N'dbo.MisIndicators', N'U') IS NULL OR OBJECT_ID(N'dbo.MisCards', N'U') IS NULL
    THROW 50155, '0155 needs 0129 and 0141 (the MIS tables) first.', 1;
GO

-- ---------------------------------------------------------------- columns
IF COL_LENGTH(N'dbo.MisIndicators', N'Direction') IS NULL
    ALTER TABLE dbo.MisIndicators ADD Direction varchar(6) NOT NULL CONSTRAINT DF_MisIndicators_Direction DEFAULT ('Higher');
GO
IF OBJECT_ID(N'dbo.CK_MisIndicators_Direction', N'C') IS NULL
    ALTER TABLE dbo.MisIndicators WITH CHECK ADD CONSTRAINT CK_MisIndicators_Direction CHECK (Direction IN ('Higher', 'Lower'));
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_MisIndicators_Rag' AND parent_object_id = OBJECT_ID(N'dbo.MisIndicators')
           AND definition NOT LIKE N'%Direction%')
    ALTER TABLE dbo.MisIndicators DROP CONSTRAINT CK_MisIndicators_Rag;
GO
IF OBJECT_ID(N'dbo.CK_MisIndicators_Rag', N'C') IS NULL
    ALTER TABLE dbo.MisIndicators WITH CHECK ADD CONSTRAINT CK_MisIndicators_Rag CHECK (
        (Direction = 'Higher' AND AmberAt > 0 AND AmberAt < GreenAt AND GreenAt <= 1000)
        OR (Direction = 'Lower' AND GreenAt > 0 AND AmberAt > GreenAt AND AmberAt <= 1000));
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_MisIndicators_Unit' AND parent_object_id = OBJECT_ID(N'dbo.MisIndicators')
           AND definition NOT LIKE N'%Percent%')
    ALTER TABLE dbo.MisIndicators DROP CONSTRAINT CK_MisIndicators_Unit;
GO
IF OBJECT_ID(N'dbo.CK_MisIndicators_Unit', N'C') IS NULL
    ALTER TABLE dbo.MisIndicators WITH CHECK ADD CONSTRAINT CK_MisIndicators_Unit CHECK (Unit IN ('Count', 'INR', 'Percent', 'Days', 'Rating'));
GO
IF COL_LENGTH(N'dbo.MisSnapshotValues', N'Base') IS NULL
    ALTER TABLE dbo.MisSnapshotValues ADD Base decimal(18, 2) NULL;
GO
IF COL_LENGTH(N'dbo.MisActions', N'IndicatorId') IS NULL
    ALTER TABLE dbo.MisActions ADD IndicatorId int NULL CONSTRAINT FK_MisActions_Indicator REFERENCES dbo.MisIndicators (IndicatorId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.MisActions') AND name = N'IX_MisActions_Indicator')
    CREATE INDEX IX_MisActions_Indicator ON dbo.MisActions (IndicatorId) WHERE IndicatorId IS NOT NULL;
GO

-- ---------------------------------------------------------------- lower is better (once)
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties p WHERE p.class = 1 AND p.major_id = OBJECT_ID(N'dbo.MisIndicators') AND p.minor_id = 0
               AND p.name = N'V4_0155_LowerIsBetter')
BEGIN
    -- The limits below the target become limits above it: the starting 100 / 80 becomes 100 / 120, an Admin's G / A becomes G / 2G - A.
    UPDATE dbo.MisIndicators
    SET Direction = 'Lower',
        AmberAt = CASE WHEN 2 * GreenAt - AmberAt > 1000 THEN 1000 ELSE 2 * GreenAt - AmberAt END,
        UpdatedBy = 'seed-0155', UpdatedOn = SYSDATETIME()
    WHERE Direction = 'Higher' AND GreenAt < 1000
      AND Measure IN ('nc-raised-silver', 'nc-raised-gold', 'nc-raised-zedx', 'rejected-silver', 'rejected-gold', 'rejected-zedx', 'expenditure');
    EXEC sys.sp_addextendedproperty @name = N'V4_0155_LowerIsBetter', @value = N'1', @level0type = N'SCHEMA', @level0name = N'dbo',
        @level1type = N'TABLE', @level1name = N'MisIndicators';
END
GO

-- ---------------------------------------------------------------- one placement for the Silver and Gold certificates (once)
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties p WHERE p.class = 1 AND p.major_id = OBJECT_ID(N'dbo.MisIndicators') AND p.minor_id = 0
               AND p.name = N'V4_0155_CertsInZed')
BEGIN
    UPDATE i SET GoalId = z.GoalId, SortOrder = CASE i.Code WHEN 'CERT_SILVER' THEN 5 ELSE 55 END, UpdatedBy = 'seed-0155', UpdatedOn = SYSDATETIME()
    FROM dbo.MisIndicators i
    INNER JOIN dbo.MisGoals c ON c.GoalId = i.GoalId AND c.Code = 'CERT'
    CROSS JOIN (SELECT GoalId FROM dbo.MisGoals WHERE Code = 'ZED') z
    WHERE i.Code IN ('CERT_SILVER', 'CERT_GOLD');
    EXEC sys.sp_addextendedproperty @name = N'V4_0155_CertsInZed', @value = N'1', @level0type = N'SCHEMA', @level0name = N'dbo',
        @level1type = N'TABLE', @level1name = N'MisIndicators';
END
GO

-- ---------------------------------------------------------------- the new portal-counted indicators (the Admin edits them)
MERGE dbo.MisIndicators AS t
USING (
    SELECT g.GoalId, s.Code, s.Name, s.Measure, s.Unit, s.Direction, s.SortOrder
    FROM (VALUES
        ('CERT',     'TAT_WITHIN',        N'Cases closed within TAT',                         'tat-within',               'Percent', 'Higher', 60),
        ('CERT',     'CERT_AVG_DAYS',     N'Average days from application to certificate',    'certificate-days',         'Days',    'Lower',  70),
        ('CERT',     'BRONZE_CONVERSION', N'Bronze conversion (certificates per pledge)',     'bronze-conversion',        'Percent', 'Higher', 15),
        ('SURV',     'SURV_PENDING',      N'Surveillance cases pending',                      'surveillance-pending',     'Count',   'Lower',  20),
        ('HH',       'HH_MILESTONES',     N'Handholding milestones completed',                'handholding-milestones',   'Count',   'Higher', 30),
        ('CUSTOMER', 'FEEDBACK_RATING',   N'Average feedback rating',                         'feedback-rating',          'Rating',  'Higher', 10),
        ('INC',      'INC_PENDING_INR',   N'Incentive amount pending (sanctioned, not paid)', 'incentive-pending-amount', 'INR',     'Lower',  60)
    ) AS s (GoalCode, Code, Name, Measure, Unit, Direction, SortOrder)
    INNER JOIN dbo.MisGoals g ON g.Code = s.GoalCode
) AS s
ON t.Code = s.Code
WHEN NOT MATCHED BY TARGET THEN INSERT (GoalId, Code, Name, Kind, Measure, Unit, TargetScope, Direction, GreenAt, AmberAt, SortOrder, CreatedBy)
    VALUES (s.GoalId, s.Code, s.Name, 'System', s.Measure, s.Unit, 'National', s.Direction, 100, CASE s.Direction WHEN 'Lower' THEN 120 ELSE 80 END,
            s.SortOrder, 'seed-0155');
GO

-- ---------------------------------------------------------------- programme cards for the other programmes
MERGE dbo.MisCards AS t
USING (
    SELECT g.GoalId, s.Code, s.Name, h.IndicatorId AS HeadlineIndicatorId, s.SortOrder
    FROM (VALUES
        ('ZED_BRONZE',   'CERT', N'ZED Bronze',   'CERT_BRONZE',        5),
        ('HANDHOLDING',  'HH',   N'Handholding',  'HH_DONE',           30),
        ('SURVEILLANCE', 'SURV', N'Surveillance', 'SURV_DONE',         40),
        ('INCENTIVES',   'INC',  N'Incentives',   'INC_SANCTIONED_INR', 50),
        ('FINANCE',      'FIN',  N'Finance',      'FEES_INR',          60)
    ) AS s (Code, GoalCode, Name, Headline, SortOrder)
    INNER JOIN dbo.MisGoals g ON g.Code = s.GoalCode
    LEFT JOIN dbo.MisIndicators h ON h.Code = s.Headline
) AS s
ON t.Code = s.Code
WHEN NOT MATCHED BY TARGET THEN INSERT (GoalId, Code, Name, HeadlineIndicatorId, SortOrder, CreatedBy)
    VALUES (s.GoalId, s.Code, s.Name, s.HeadlineIndicatorId, s.SortOrder, 'seed-0155');
GO
-- The new cards' indicators once, so a card the Admin emptied or changed later is never filled again.
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties p WHERE p.class = 1 AND p.major_id = OBJECT_ID(N'dbo.MisCards') AND p.minor_id = 0
               AND p.name = N'V4_0155_CardsSeeded')
BEGIN
    INSERT INTO dbo.MisCardIndicators (CardId, IndicatorId, SortOrder)
    SELECT c.CardId, i.IndicatorId, s.SortOrder
    FROM (VALUES
        ('ZED_BRONZE',   'CERT_BRONZE',  10), ('ZED_BRONZE',   'PLEDGE',             20), ('ZED_BRONZE',   'BRONZE_CONVERSION', 30),
        ('HANDHOLDING',  'HH_DONE',      10), ('HANDHOLDING',  'HH_ENROL',           20), ('HANDHOLDING',  'HH_MILESTONES',     30),
        ('SURVEILLANCE', 'SURV_DONE',    10), ('SURVEILLANCE', 'SURV_PENDING',       20),
        ('INCENTIVES',   'INC_SANCTIONED_INR', 10), ('INCENTIVES', 'INC_APPS', 20), ('INCENTIVES', 'INC_SANCTIONED', 30),
        ('INCENTIVES',   'INC_PAID',     40), ('INCENTIVES',   'INC_PAID_INR',       50), ('INCENTIVES',   'INC_PENDING_INR',   60),
        ('FINANCE',      'FEES_INR',     10), ('FINANCE',      'EXPENDITURE_INR',    20)
    ) AS s (Card, Indicator, SortOrder)
    INNER JOIN dbo.MisCards c ON c.Code = s.Card
    INNER JOIN dbo.MisIndicators i ON i.Code = s.Indicator
    WHERE NOT EXISTS (SELECT 1 FROM dbo.MisCardIndicators x WHERE x.IndicatorId = i.IndicatorId);
    EXEC sys.sp_addextendedproperty @name = N'V4_0155_CardsSeeded', @value = N'1', @level0type = N'SCHEMA', @level0name = N'dbo',
        @level1type = N'TABLE', @level1name = N'MisCards';
END
GO
PRINT CONCAT(DB_NAME(), N': 0155 MIS directions, averages, linked action items, new indicators and programme cards ready.');
GO
