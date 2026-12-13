-- V4 0166 (2026-12-14, the user: "add one more radio button during the final submission. Whether MSME is eligible for higher level
-- certification, assessor will select yes and no. This information should be visible to master admin, operation admin, and
-- assessment agency."). The desktop assessor's answer at the desktop final submit, kept on the case's own row:
-- MsmeCertifications.EligibleForHigherLevel ('Yes' / 'No'; NULL = not asked, e.g. cases submitted before this, or Gold).
-- Run on all three databases (the desktop assessment runs on main and Surveillance; the column keeps the shared reads simple). Safe to re-run.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF COL_LENGTH(N'dbo.MsmeCertifications', N'EligibleForHigherLevel') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD EligibleForHigherLevel varchar(3) NULL;
GO
