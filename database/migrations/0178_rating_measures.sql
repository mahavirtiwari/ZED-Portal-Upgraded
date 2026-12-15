-- V4 0178 (2026-12-15, the user approved the nine rating changes). Runs on ZEDCS_V2_LIVE (after 0130). Additive and safe to re-run:
-- every column and constraint has a guard, the measures are seeded only into missing rows.
--
-- dbo.RatingWeights.MinimumCases  per entity type: the cases (applications) a month needs before its score counts (0-50);
--                                 NULL = the portal's default, 3. Below it the month shows "Not enough data" and the allotments
--                                 (FN_V4_RATING_SKIP) do not use it, as its Overall stays NULL.
-- dbo.RatingScores.CaseCount      the cases the month's score is based on; NULL = a month stored before 0178 (shown as it was).
-- dbo.RatingMeasures: the new measure keys (CK_RatingMeasures_Key widened) and their standard weights:
--   ncreview      assessors: the unit's NC replies reviewed within the Admin's days (V4Settings Ratings.NcReviewDays, default 7)
--   ncoverturned  assessors: NC rounds the Master Admin withdrew (NC step back) against the NC rounds raised
--   acceptance    assessment agencies: units not accepted within the acceptance window (0136) against the allotments
--   punch         assessors and consultants: punches the face check flagged (0134) and punch-ins without a punch-out
--   waiting       operation admins: how long cases waited for them past the TAT
--   sentback      verification officers: applications sent back to them in the agency's QC
-- The old 'nc' rows (NCs raised per assessment) stay but no type uses them any more.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50178, '0178 runs on ZEDCS_V2_LIVE.', 1;
IF OBJECT_ID(N'dbo.RatingMeasures', N'U') IS NULL OR OBJECT_ID(N'dbo.RatingScores', N'U') IS NULL OR OBJECT_ID(N'dbo.RatingWeights', N'U') IS NULL
    THROW 50178, 'Run 0130 first.', 1;
GO
IF COL_LENGTH('dbo.RatingWeights', 'MinimumCases') IS NULL
    ALTER TABLE dbo.RatingWeights ADD MinimumCases int NULL;
IF COL_LENGTH('dbo.RatingScores', 'CaseCount') IS NULL
    ALTER TABLE dbo.RatingScores ADD CaseCount int NULL;
GO
IF OBJECT_ID(N'dbo.CK_RatingWeights_MinimumCases', N'C') IS NULL
    ALTER TABLE dbo.RatingWeights WITH CHECK ADD CONSTRAINT CK_RatingWeights_MinimumCases CHECK (MinimumCases IS NULL OR MinimumCases BETWEEN 0 AND 50);
GO
IF OBJECT_ID(N'dbo.CK_RatingMeasures_Key', N'C') IS NOT NULL
   AND OBJECT_DEFINITION(OBJECT_ID(N'dbo.CK_RatingMeasures_Key')) NOT LIKE '%waiting%'
    ALTER TABLE dbo.RatingMeasures DROP CONSTRAINT CK_RatingMeasures_Key;
GO
IF OBJECT_ID(N'dbo.CK_RatingMeasures_Key', N'C') IS NULL
    ALTER TABLE dbo.RatingMeasures WITH CHECK ADD CONSTRAINT CK_RatingMeasures_Key
        CHECK (MeasureKey IN ('tat', 'nc', 'rejection', 'sentback', 'quality', 'complaints', 'ncreview', 'ncoverturned', 'acceptance', 'punch', 'waiting'));
GO
MERGE dbo.RatingMeasures AS t
USING (VALUES
    ('AssessmentAgency', 'acceptance', 10),
    ('Assessor', 'ncreview', 15), ('Assessor', 'ncoverturned', 10), ('Assessor', 'punch', 10),
    ('Consultant', 'punch', 10),
    ('VerificationOfficer', 'sentback', 30),
    ('OperationAdmin', 'waiting', 30)
) AS s (EntityType, MeasureKey, Weight)
ON t.EntityType = s.EntityType AND t.MeasureKey = s.MeasureKey
WHEN NOT MATCHED THEN INSERT (EntityType, MeasureKey, Enabled, Weight) VALUES (s.EntityType, s.MeasureKey, 1, s.Weight);
GO
