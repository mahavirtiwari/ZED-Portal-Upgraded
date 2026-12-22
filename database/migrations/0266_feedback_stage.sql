-- V4 0266 (2026-12-22). Run on ZEDCS_V2_LIVE (after 0128). Additive and safe to re-run.
--
-- The user (2026-12-22, the applicant's Feedback page): "Applicant submitted that feedback but he is not able to see the feedback
-- what he has given ... note at what stage he has given the feedback". The approved design lists every feedback the unit gave with
-- the stage it was asked at. A form is asked at more than one status (Assessment completed at 5, 6, 13, 15 or 16), so each item now
-- keeps the stage it was asked at, written when the item is recorded (the feedback sweep, the NEFT payment):
--
--   dbo.FeedbackDue  + StageStatus  the status code of the case when it was asked ('13'; a milestone's '100'; an incentive's 'Paid')
--                    + StageName    that status's name as the Admin had it then ("Assessment completed", "Milestone accepted")
--
-- Items recorded before this keep NULL: the pages name them by their form (and level, milestone or scheme).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50266, '0266 runs on ZEDCS_V2_LIVE.', 1;
IF OBJECT_ID(N'dbo.FeedbackDue', N'U') IS NULL
    THROW 50266, 'Run 0128 first.', 1;
GO
IF COL_LENGTH(N'dbo.FeedbackDue', N'StageStatus') IS NULL
    ALTER TABLE dbo.FeedbackDue ADD StageStatus varchar(30) NULL;
GO
IF COL_LENGTH(N'dbo.FeedbackDue', N'StageName') IS NULL
    ALTER TABLE dbo.FeedbackDue ADD StageName nvarchar(200) NULL;
GO
