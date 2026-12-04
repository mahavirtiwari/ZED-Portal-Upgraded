-- V4 0133 (2026-12-04, the product owner: "In assessor web login he can amend the conformance. Please restrict it to Yes only.
-- If yes selected then only he can change in web to partial or no. In case if partial or no selected he can not make it yes.").
-- Run on ZEDCS_V2_LIVE and ZED_SURVEILLANCE (the ZED SA app answers on both; after 0039). Additive and safe to re-run.
--
-- The site assessor's answers in the ZED SA app are kept as the reference the web review is checked against. The app and
-- the web review (Remote/RemoteAssessmentController.cs, onsite review after the closing meeting) write the same columns
-- (MsmeOptions.SaAnswer, MsmeRequirements.SaConformance), so the app's own answer is kept in one more column of each legacy
-- table (no V4 side table):
--   MsmeOptions.SaAppAnswer             'Yes' / 'Partial' / 'No': the checkpoint's answer as the ZED SA app last sent it
--   MsmeRequirements.SaAppConformance   'Yes' / 'No': the requirement's site conformance as the ZED SA app last sent it
-- Written by SA/SubmitParameter only (Zed.Main.MobileApi SAController, Zed.Core SiteAppAnswers); the web never writes them.
-- On the web review a checkpoint (or a requirement without checkpoints) the app answered Partial / No cannot be made Yes;
-- an app Yes can be lowered to Partial / No and raised back to Yes. NULL (no app answer: remote assessment, an NC round
-- answered on the web) leaves the web as before.
--
-- Cases already in the onsite review when this runs: the columns are filled once, when they are created, from the answers
-- stored then (SaAnswer / SaConformance of the first round, NcCount 0) of onsite cases (main: ModeOfAssessment
-- 'Onsite Assessment'; surveillance: AssessmentVisit 'Onsite', migration 0075). An answer the web review changed before this
-- migration is taken as the app's. A re-run does not fill them again (the web's later answers are never copied).
--
-- Checked on a migrated copy (2026-12-04): no trigger on either table; the procedures that insert into them name their columns.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID('dbo.MsmeOptions', 'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeOptions', 'SaAnswer') IS NOT NULL
   AND COL_LENGTH('dbo.MsmeOptions', 'SaAppAnswer') IS NULL
BEGIN
    ALTER TABLE dbo.MsmeOptions ADD SaAppAnswer varchar(10) NULL;
    -- Once, with the column (dynamic: the column is new in this batch).
    EXEC (N'UPDATE O SET O.SaAppAnswer = O.SaAnswer
        FROM dbo.MsmeOptions O
        JOIN dbo.MsmeCertifications C ON C.ZedId = O.ZedId AND C.Certification = O.SectionType
        WHERE O.SaAnswer IN (''Yes'', ''Partial'', ''No'') AND ISNULL(O.NcCount, 0) = 0
          AND LTRIM(RTRIM(C.ModeOfAssessment)) = ''Onsite Assessment'';');
    IF COL_LENGTH('dbo.MsmeCertifications', 'AssessmentVisit') IS NOT NULL
        -- Surveillance: only the onsite visits are reviewed after the app (the others are held on a meeting link).
        EXEC (N'UPDATE O SET O.SaAppAnswer = NULL
            FROM dbo.MsmeOptions O
            JOIN dbo.MsmeCertifications C ON C.ZedId = O.ZedId AND C.Certification = O.SectionType
            WHERE O.SaAppAnswer IS NOT NULL AND ISNULL(LTRIM(RTRIM(C.AssessmentVisit)), '''') <> ''Onsite'';');
END
GO
IF OBJECT_ID('dbo.MsmeRequirements', 'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeRequirements', 'SaAppConformance') IS NULL
BEGIN
    ALTER TABLE dbo.MsmeRequirements ADD SaAppConformance varchar(10) NULL;
    EXEC (N'UPDATE R SET R.SaAppConformance = LTRIM(RTRIM(R.SaConformance))
        FROM dbo.MsmeRequirements R
        JOIN dbo.MsmeCertifications C ON C.ZedId = R.ZedId AND C.Certification = R.SectionType
        WHERE LTRIM(RTRIM(R.SaConformance)) IN (''Yes'', ''No'') AND ISNULL(R.NcCount, 0) = 0
          AND LTRIM(RTRIM(C.ModeOfAssessment)) = ''Onsite Assessment'';');
    IF COL_LENGTH('dbo.MsmeCertifications', 'AssessmentVisit') IS NOT NULL
        EXEC (N'UPDATE R SET R.SaAppConformance = NULL
            FROM dbo.MsmeRequirements R
            JOIN dbo.MsmeCertifications C ON C.ZedId = R.ZedId AND C.Certification = R.SectionType
            WHERE R.SaAppConformance IS NOT NULL AND ISNULL(LTRIM(RTRIM(C.AssessmentVisit)), '''') <> ''Onsite'';');
END
GO
