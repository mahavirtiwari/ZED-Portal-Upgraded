-- Run on ZED_CONSULTANT. Additive and safe to re-run.
--
-- 2026-12-01 (the user: "The cases rejected by consultant organisation should be reflected in allot. Put the same flow of
-- allocation as in certification. Rejected reason in dropdown ... configured in admin similar to certification"): a Consultant
-- Organisation rejects a handholding milestone allotted to it by picking a reason the Admin lists (Admin -> Rejection Reasons,
-- portal Consultancy, kept in this database's dbo.V4Settings 'Allotment.RejectionReasons') with optional remarks; the reason
-- decides whether the milestone is re-allotted at once by round robin (never to an organisation that rejected it) or waits on
-- the Master Admin's Allot Consultancy (To re-allot). The columns of 0103 (main and Surveillance), on the milestone's row:
--   dbo.MsmeCertifications.RejectionReasonId  the key of the reason picked at the last rejection
--   dbo.MsmeCertifications.RejectionRemarks   the organisation's remarks (ReasonForRejection keeps "reason - remarks", 100 characters)
--   dbo.MsmeCertifications.RejectedAgencies   the organisations that rejected the milestone, comma-separated (left out of the re-allotment)
-- dbo.MsmeCertifications_Moveback (when it exists) gets the same columns in the same order: a legacy procedure copies
-- MsmeCertifications there with INSERT ... SELECT * (as 0098 and 0111).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50122, '0122 runs on ZED_CONSULTANT.', 1;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'RejectionReasonId') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD RejectionReasonId varchar(40) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'RejectionReasonId') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD RejectionReasonId varchar(40) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'RejectionRemarks') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD RejectionRemarks nvarchar(1000) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'RejectionRemarks') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD RejectionRemarks nvarchar(1000) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'RejectedAgencies') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD RejectedAgencies varchar(2000) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'RejectedAgencies') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD RejectedAgencies varchar(2000) NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0122 handholding rejection reason columns are in place.');
GO
