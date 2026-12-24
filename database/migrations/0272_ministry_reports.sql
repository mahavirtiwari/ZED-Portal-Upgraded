-- V4 0272: the three Ministry reports that were on the old page but whose procedures did not exist. Runs on ZEDCS_V2_LIVE.
-- Safe to re-run (CREATE OR ALTER).
-- 2026-12-24 (Admin audit; the user: "fix it"): "Master Report Of All Certified Units (All Years)", "Master Report Of Registered
-- Units (Up to 2025-26)" and "... (From 2026-27)" were left out of the Ministry's list, because running them could only fail.
-- They have the columns, the test units left out and the certified rule (0081) of SP_DYNAMIC_REPORT_LIST_OF_UNITS_STATUS_MINISTRY
-- (one row per unit and certification), and count every level, ZED-X included.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50272, '0272_ministry_reports runs on ZEDCS_V2_LIVE only.', 1;
GO
CREATE OR ALTER PROCEDURE dbo.SP_DYNAMIC_REPORT_LIST_OF_CERTIFIED_UNITS_MINISTRY
(
    @UlbCode varchar(100) = NULL,
    @Userid varchar(100) = NULL,
    @RoleId varchar(100) = NULL
)
AS
BEGIN
    -- V4 0272: every certified unit of all years.
    SET NOCOUNT ON;
    IF ISNULL(@RoleId, '') <> '11' RETURN;

    WITH UnitData AS (
        SELECT M.ZedId, M.PUnitName AS UnitName, M.PStateName AS StateName, M.PDistrictName AS DistrictName, M.PAddress,
               M.EnterpriseTypee AS EnterpriseType, M.CreatedDate, M.EmailId, M.MobileNo, B.UdyogAadharNo, M.TwoDigitActivity,
               B.Gender, B.SocialCategoryName, C.Certification, C.CertificationStatusDate,
               CASE WHEN C.CertificationStatus = 16
                      OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED')))
                    THEN 'Certified' ELSE 'Registered' END AS UnitStatus
        FROM dbo.Msme M
        INNER JOIN dbo.MsmeBasicInformation B ON M.ZedId = B.ZedId
        LEFT JOIN dbo.MsmeCertifications C ON M.ZedId = C.ZedId
        WHERE B.UdyogAadharNo NOT IN ('UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915')
    )
    SELECT U.ZedId, U.UnitName, U.StateName, U.DistrictName, U.PAddress, U.UnitStatus, U.Certification, U.EnterpriseType, U.Gender,
           U.SocialCategoryName, DATEDIFF(DAY, '18991230', U.CreatedDate) AS RegistrationDate,
           CASE WHEN U.UnitStatus = 'Certified' THEN DATEDIFF(DAY, '18991230', U.CertificationStatusDate) END AS CertificactionDate,
           U.EmailId, U.MobileNo, U.UdyogAadharNo, U.TwoDigitActivity
    FROM UnitData U
    WHERE U.UnitStatus = 'Certified'
    ORDER BY U.CertificationStatusDate, U.CreatedDate;
END
GO
CREATE OR ALTER PROCEDURE dbo.SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_UNITS_MINISTRY_UPTO_2025_26
(
    @UlbCode varchar(100) = NULL,
    @Userid varchar(100) = NULL,
    @RoleId varchar(100) = NULL
)
AS
BEGIN
    -- V4 0272: every unit registered up to 31-03-2026.
    SET NOCOUNT ON;
    IF ISNULL(@RoleId, '') <> '11' RETURN;

    WITH UnitData AS (
        SELECT M.ZedId, M.PUnitName AS UnitName, M.PStateName AS StateName, M.PDistrictName AS DistrictName, M.PAddress,
               M.EnterpriseTypee AS EnterpriseType, M.CreatedDate, M.EmailId, M.MobileNo, B.UdyogAadharNo, M.TwoDigitActivity,
               B.Gender, B.SocialCategoryName, C.Certification, C.CertificationStatusDate,
               CASE WHEN C.CertificationStatus = 16
                      OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED')))
                    THEN 'Certified' ELSE 'Registered' END AS UnitStatus
        FROM dbo.Msme M
        INNER JOIN dbo.MsmeBasicInformation B ON M.ZedId = B.ZedId
        LEFT JOIN dbo.MsmeCertifications C ON M.ZedId = C.ZedId
        WHERE B.UdyogAadharNo NOT IN ('UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915')
    )
    SELECT U.ZedId, U.UnitName, U.StateName, U.DistrictName, U.PAddress, U.UnitStatus, U.Certification, U.EnterpriseType, U.Gender,
           U.SocialCategoryName, DATEDIFF(DAY, '18991230', U.CreatedDate) AS RegistrationDate,
           CASE WHEN U.UnitStatus = 'Certified' THEN DATEDIFF(DAY, '18991230', U.CertificationStatusDate) END AS CertificactionDate,
           U.EmailId, U.MobileNo, U.UdyogAadharNo, U.TwoDigitActivity
    FROM UnitData U
    WHERE U.CreatedDate < '20260401'
    ORDER BY U.CreatedDate;
END
GO
CREATE OR ALTER PROCEDURE dbo.SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_UNITS_MINISTRY_FROM_2026_27
(
    @UlbCode varchar(100) = NULL,
    @Userid varchar(100) = NULL,
    @RoleId varchar(100) = NULL
)
AS
BEGIN
    -- V4 0272: every unit registered from 01-04-2026.
    SET NOCOUNT ON;
    IF ISNULL(@RoleId, '') <> '11' RETURN;

    WITH UnitData AS (
        SELECT M.ZedId, M.PUnitName AS UnitName, M.PStateName AS StateName, M.PDistrictName AS DistrictName, M.PAddress,
               M.EnterpriseTypee AS EnterpriseType, M.CreatedDate, M.EmailId, M.MobileNo, B.UdyogAadharNo, M.TwoDigitActivity,
               B.Gender, B.SocialCategoryName, C.Certification, C.CertificationStatusDate,
               CASE WHEN C.CertificationStatus = 16
                      OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED')))
                    THEN 'Certified' ELSE 'Registered' END AS UnitStatus
        FROM dbo.Msme M
        INNER JOIN dbo.MsmeBasicInformation B ON M.ZedId = B.ZedId
        LEFT JOIN dbo.MsmeCertifications C ON M.ZedId = C.ZedId
        WHERE B.UdyogAadharNo NOT IN ('UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915')
    )
    SELECT U.ZedId, U.UnitName, U.StateName, U.DistrictName, U.PAddress, U.UnitStatus, U.Certification, U.EnterpriseType, U.Gender,
           U.SocialCategoryName, DATEDIFF(DAY, '18991230', U.CreatedDate) AS RegistrationDate,
           CASE WHEN U.UnitStatus = 'Certified' THEN DATEDIFF(DAY, '18991230', U.CertificationStatusDate) END AS CertificactionDate,
           U.EmailId, U.MobileNo, U.UdyogAadharNo, U.TwoDigitActivity
    FROM UnitData U
    WHERE U.CreatedDate >= '20260401'
    ORDER BY U.CreatedDate;
END
GO
