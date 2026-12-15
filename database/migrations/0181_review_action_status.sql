-- V4 0181 (2026-12-15, the user: "the actionable items are not visible here. Consultant will select the actionable items accordingly,
-- whatever completed or pending"; approved design consultant-review-design.html). Run on ZED_CONSULTANT (after 0039).
-- Additive and safe to re-run.
--
-- The ZED Consultant app answers each checkpoint again at the progress reviews (milestones 2 and 3: HhReview1 / HhReview2, 0039)
-- and marks each action the baseline ticked for that checkpoint (HhActions, the Handholding Action Plan items) Completed or
-- Pending. The completed ones are kept, one per line, in new columns of that legacy table (no V4 side table); an action of
-- HhActions not listed is Pending:
--   MsmeOptions.HhReview1Done   the actions completed at progress review 1 (milestone 2)
--   MsmeOptions.HhReview2Done   the same at progress review 2 (milestone 3)
-- Written by the consultant app's save only (Zed.Core HandholdingCheckpoints.SaveAsync from Consultancy SA/SubmitProgressReview);
-- read by the app (SA/Login) and the milestone page. NULL: not answered at that review (as before this migration).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID('dbo.MsmeOptions', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.MsmeOptions', 'HhReview1Done') IS NULL ALTER TABLE dbo.MsmeOptions ADD HhReview1Done nvarchar(4000) NULL;
    IF COL_LENGTH('dbo.MsmeOptions', 'HhReview2Done') IS NULL ALTER TABLE dbo.MsmeOptions ADD HhReview2Done nvarchar(4000) NULL;
END
GO
