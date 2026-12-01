-- Run on ZED_CONSULTANT. Additive and safe to re-run.
--
-- 2026-12-01 (the user's milestone 3 list and the approved Consultant app designs, "Owner Video Byte"): at the end of
-- handholding (milestone 3) the lead consultant records the unit owner (at most 1 minute) with one geo-tagged photograph
-- of the owner, the owner's name and designation. The ZED Consultant app sends it during Sync Data (Consultancy Mobile API
-- SA/SubmitOwnerVideo); the closing meeting of milestone 3 waits for it. The files go where the milestone's other files
-- go (SaPhotos/{zed}/{level}/OwnerVideo and .../OwnerPhoto, rows of dbo.SaPhotos with PhotoType 'OwnerVideo' and
-- 'OwnerPhoto', NcCount = the milestone); the owner's details are columns of the milestone's row:
--   dbo.MsmeCertifications.OwnerName         the owner's name, as the lead typed it
--   dbo.MsmeCertifications.OwnerDesignation  the owner's designation (e.g. Proprietor)
-- dbo.MsmeCertifications_Moveback (when it exists) gets the same columns in the same order: a legacy procedure copies
-- MsmeCertifications there with INSERT ... SELECT * (as 0098, 0111 and 0122).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50123, '0123 runs on ZED_CONSULTANT.', 1;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'OwnerName') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD OwnerName nvarchar(200) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'OwnerName') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD OwnerName nvarchar(200) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'OwnerDesignation') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD OwnerDesignation nvarchar(200) NULL;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications_Moveback', N'U') IS NOT NULL AND COL_LENGTH('dbo.MsmeCertifications_Moveback', 'OwnerDesignation') IS NULL
    ALTER TABLE dbo.MsmeCertifications_Moveback ADD OwnerDesignation nvarchar(200) NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0123 owner video byte columns are in place.');
GO
