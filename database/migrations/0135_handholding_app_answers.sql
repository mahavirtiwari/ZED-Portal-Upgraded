-- V4 0135 (2026-12-04, the user: "In consultant web login, also after submission of case to mobile app, he can change the
-- conformant only from yes to lower, means partial or no. He can't change from partial to yes or no to yes. Same logic as
-- site assessment."). Run on ZED_CONSULTANT (after 0039). Additive and safe to re-run.
--
-- The handholding consultant's checkpoint answers in the ZED Consultant app are kept as the reference the milestone page is
-- checked against (as 0133 did for the ZED SA app). The app and the milestone page write the same columns of dbo.MsmeOptions
-- (HhAnswer at the baseline, HhReview1 / HhReview2 at the progress reviews; 0039), so the app's own answer is kept in one
-- more column per stage of that legacy table (no V4 side table):
--   MsmeOptions.HhAppAnswer    'Yes' / 'Partial' / 'No': the baseline answer (milestone 1) as the consultant app last sent it
--   MsmeOptions.HhAppReview1   the same for progress review 1 (milestone 2)
--   MsmeOptions.HhAppReview2   the same for progress review 2 (milestone 3)
-- Written by the consultant app's save only (Zed.Core HandholdingCheckpoints.SaveAsync from Consultancy SA/SubmitBaselineDiagnostic
-- and SA/SubmitProgressReview; Zed.Core HandholdingAppAnswers); the milestone page never writes them. On the page a checkpoint the
-- app answered Partial / No cannot be made Yes (Partial and No can be swapped); an app Yes can be lowered and raised back. NULL
-- (no app answer yet) leaves the page as before. The requirement's conformance (SaConformance, IsProposedActivityCompleted /
-- IsProposedActivityCompleted2) is the app's only: the page never edits it.
--
-- Cases already under way when this runs: the columns are filled once, when they are created, from the answers stored then,
-- where the app has sent the requirement (its plan row, NcCount 1, has the app's conformance of that stage: SaConformance for
-- the baseline, IsProposedActivityCompleted / IsProposedActivityCompleted2 for the reviews; the page writes none of them). An
-- answer the page changed after the app's is taken as the app's. A re-run does not fill them again.
--
-- Checked on a migrated copy (2026-12-04): no trigger on dbo.MsmeOptions; the procedures that insert into it name their columns.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID('dbo.MsmeOptions', 'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeOptions', 'HhAnswer') IS NOT NULL
   AND COL_LENGTH('dbo.MsmeOptions', 'HhAppAnswer') IS NULL
BEGIN
    ALTER TABLE dbo.MsmeOptions ADD HhAppAnswer varchar(10) NULL;
    -- Once, with the column (dynamic: the column is new in this batch).
    EXEC (N'UPDATE O SET O.HhAppAnswer = O.HhAnswer
        FROM dbo.MsmeOptions O
        WHERE O.HhAnswer IN (''Yes'', ''Partial'', ''No'')
          AND EXISTS (SELECT 1 FROM dbo.MsmeRequirements R
              WHERE R.ZedId = O.ZedId AND R.SectionType = O.SectionType AND R.NcCount = 1
                AND LTRIM(RTRIM(R.SectionCode)) = LTRIM(RTRIM(O.SectionCode)) AND LTRIM(RTRIM(R.RequirementCode)) = LTRIM(RTRIM(O.RequirementCode))
                AND NULLIF(LTRIM(RTRIM(R.SaConformance)), '''') IS NOT NULL);');
END
GO
IF OBJECT_ID('dbo.MsmeOptions', 'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeOptions', 'HhReview1') IS NOT NULL
   AND COL_LENGTH('dbo.MsmeOptions', 'HhAppReview1') IS NULL
BEGIN
    ALTER TABLE dbo.MsmeOptions ADD HhAppReview1 varchar(10) NULL;
    EXEC (N'UPDATE O SET O.HhAppReview1 = O.HhReview1
        FROM dbo.MsmeOptions O
        WHERE O.HhReview1 IN (''Yes'', ''Partial'', ''No'')
          AND EXISTS (SELECT 1 FROM dbo.MsmeRequirements R
              WHERE R.ZedId = O.ZedId AND R.SectionType = O.SectionType AND R.NcCount = 1
                AND LTRIM(RTRIM(R.SectionCode)) = LTRIM(RTRIM(O.SectionCode)) AND LTRIM(RTRIM(R.RequirementCode)) = LTRIM(RTRIM(O.RequirementCode))
                AND NULLIF(LTRIM(RTRIM(R.IsProposedActivityCompleted)), '''') IS NOT NULL);');
END
GO
IF OBJECT_ID('dbo.MsmeOptions', 'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeOptions', 'HhReview2') IS NOT NULL
   AND COL_LENGTH('dbo.MsmeOptions', 'HhAppReview2') IS NULL
BEGIN
    ALTER TABLE dbo.MsmeOptions ADD HhAppReview2 varchar(10) NULL;
    EXEC (N'UPDATE O SET O.HhAppReview2 = O.HhReview2
        FROM dbo.MsmeOptions O
        WHERE O.HhReview2 IN (''Yes'', ''Partial'', ''No'')
          AND EXISTS (SELECT 1 FROM dbo.MsmeRequirements R
              WHERE R.ZedId = O.ZedId AND R.SectionType = O.SectionType AND R.NcCount = 1
                AND LTRIM(RTRIM(R.SectionCode)) = LTRIM(RTRIM(O.SectionCode)) AND LTRIM(RTRIM(R.RequirementCode)) = LTRIM(RTRIM(O.RequirementCode))
                AND NULLIF(LTRIM(RTRIM(R.IsProposedActivityCompleted2)), '''') IS NOT NULL);');
END
GO
