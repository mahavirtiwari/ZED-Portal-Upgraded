-- Run on ZED_CONSULTANT. Additive and safe to re-run.
--
-- 2026-12-16 (the user: "For the acceptance and rejection, click will route to the new screen where applicant have to enter OTP
-- ... Applicant reject the case, it will go to consultant organization in quality check with his remark. Please provide multiple
-- checkbox for the rejection regions. The rejection region can be configured in admin login."): a unit may reject a handholding
-- milestone that waits for its acceptance (status 16), with the OTP mailed to its contact e-mail, one or more reasons from the
-- Admin's list (main dbo.V4Settings, Handholding.MilestoneRejectionReasons) and a remark. The milestone goes back to the
-- Consultant Organisation's quality check (status 15); the last rejection is kept on the milestone's row:
--   dbo.MsmeCertifications.ApplicantRejectedOn       when the unit rejected the milestone
--   dbo.MsmeCertifications.ApplicantRejectReasonIds  the reasons' keys, comma separated
--   dbo.MsmeCertifications.ApplicantRejectReasons    the reasons' wording as the unit saw it, "; " separated
--   dbo.MsmeCertifications.ApplicantRejectRemarks    the unit's remark
-- (a history line "ApplicantRejectedOn" in dbo.MsmeHistory keeps every rejection). dbo.MsmeCertifications_Moveback (when it
-- exists) gets the same columns in the same order: a legacy procedure copies MsmeCertifications there with INSERT ... SELECT *
-- (as 0098, 0111, 0122 and 0123).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50192, '0192 runs on ZED_CONSULTANT.', 1;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'ApplicantRejectedOn') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD ApplicantRejectedOn datetime NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'ApplicantRejectedOn') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD ApplicantRejectedOn datetime NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'ApplicantRejectReasonIds') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD ApplicantRejectReasonIds varchar(400) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'ApplicantRejectReasonIds') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD ApplicantRejectReasonIds varchar(400) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'ApplicantRejectReasons') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD ApplicantRejectReasons nvarchar(2000) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'ApplicantRejectReasons') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD ApplicantRejectReasons nvarchar(2000) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'ApplicantRejectRemarks') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD ApplicantRejectRemarks nvarchar(1000) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'ApplicantRejectRemarks') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD ApplicantRejectRemarks nvarchar(1000) NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0192 applicant rejection columns are in place.');
GO
