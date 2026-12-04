-- Run on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Additive and safe to re-run.
--
-- 2026-12-04 (the product owner, approved): the agency acceptance window. An assessment agency must accept (allot its desktop / site
-- assessor) or reject a unit allotted to it within N calendar days (default 3; Admin -> TAT -> "Agency acceptance window", per level).
-- The agency is reminded after day 1 and on the last day; when the window lapses the unit is taken back as an agency rejection with the
-- system reason "Not accepted within the time limit" and re-allotted by the round robin of 0103 / 0116 (never to the lapsed agency),
-- when the Admin's automatic re-allotment switch is on. Columns of the legacy tables (no V4 side table):
--   dbo.MsmeCertifications.AgencyWindowAgency     the agency whose window is running (cleared once the unit is accepted or rejected)
--   dbo.MsmeCertifications.AgencyWindowFrom       when that agency's window started (its allotment)
--   dbo.MsmeCertifications.AgencyWindowAuto       1 = allotted after the feature started: re-allotted automatically on expiry;
--                                                 0 = allotted before: listed for the Master Admin's "Re-allot now" only
--   dbo.MsmeCertifications.AgencyWindowReminders  the reminders sent to the agency in this window (1 after day 1, 2 on the last day)
--   dbo.MsmeCertifications.AgencyLapsedOn         the last time a window of the unit lapsed
--   dbo.MsmeCertifications.LapsedAgencies         the agencies whose window lapsed, comma-separated (never allotted the unit again)
--   dbo.Users.AcceptanceLapses                    per agency: the units it let lapse (the staff dashboard; a later rating may use it)
--   dbo.SectionTypes.AgencyAcceptDays             per level: the window in calendar days (NULL = 3)
-- dbo.V4Settings:
--   'Allotment.AcceptanceWindowFrom'  when the feature started (written by the first run only). The units waiting for their agency at
--                                     that moment are stamped AgencyWindowAuto = 0 then, so a later run never moves them automatically.
--   'Allotment.AcceptanceAutoReallot' the Admin's switch (missing = on); not written here.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50136, '0136 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'AgencyWindowAgency') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD AgencyWindowAgency varchar(50) NULL;
IF COL_LENGTH('dbo.MsmeCertifications', 'AgencyWindowFrom') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD AgencyWindowFrom datetime NULL;
IF COL_LENGTH('dbo.MsmeCertifications', 'AgencyWindowAuto') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD AgencyWindowAuto bit NULL;
IF COL_LENGTH('dbo.MsmeCertifications', 'AgencyWindowReminders') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD AgencyWindowReminders tinyint NULL;
IF COL_LENGTH('dbo.MsmeCertifications', 'AgencyLapsedOn') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD AgencyLapsedOn datetime NULL;
IF COL_LENGTH('dbo.MsmeCertifications', 'LapsedAgencies') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD LapsedAgencies varchar(2000) NULL;
IF COL_LENGTH('dbo.Users', 'AcceptanceLapses') IS NULL
    ALTER TABLE dbo.Users ADD AcceptanceLapses int NULL;
IF COL_LENGTH('dbo.SectionTypes', 'AgencyAcceptDays') IS NULL
    ALTER TABLE dbo.SectionTypes ADD AgencyAcceptDays int NULL;
GO
-- First run only: the start date, and the units already waiting for their agency stamped as allotted before it (never moved
-- automatically; the Master Admin re-allots the overdue ones by hand). The waiting units as the portal reads them
-- (Features/Staff/Assessment/AgencyAcceptance.cs): an agency set, not accepted or rejected, at the desktop step without a desktop
-- assessor or at the site step without a site assessor. Their window starts at the agency's last allotment of the level
-- (dbo.AgencyAllotmentHistory), else the status date.
IF NOT EXISTS (SELECT 1 FROM dbo.V4Settings WHERE SettingKey = 'Allotment.AcceptanceWindowFrom')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    INSERT INTO dbo.V4Settings (SettingKey, SettingValue, UpdatedBy)
    VALUES ('Allotment.AcceptanceWindowFrom', CONVERT(nvarchar(30), GETDATE(), 126), 'migration 0136');

    DECLARE @Stamp nvarchar(max) = N'
        UPDATE C SET AgencyWindowAgency = LTRIM(RTRIM(C.CertificationBodyUserId)),
            AgencyWindowFrom = COALESCE(H.LastOn, C.CertificationStatusDate, GETDATE()), AgencyWindowAuto = 0, AgencyWindowReminders = 2
        FROM dbo.MsmeCertifications C
        LEFT JOIN (SELECT ZedId, CertificationType, LTRIM(RTRIM(AgencyId)) AS AgencyId, MAX(CreatedDate) AS LastOn
                   FROM dbo.AgencyAllotmentHistory WHERE ISNULL(AllotType, '''') NOT LIKE ''Handholding%''
                   GROUP BY ZedId, CertificationType, LTRIM(RTRIM(AgencyId))) H
            ON H.ZedId = C.ZedId AND H.CertificationType = C.Certification AND H.AgencyId = LTRIM(RTRIM(C.CertificationBodyUserId))
        WHERE LTRIM(RTRIM(ISNULL(C.CertificationBodyUserId, ''''))) <> '''' AND C.AcceptOrRejectDate IS NULL
          AND ISNULL(C.ReasonForRejection, '''') = '''' AND ' +
        CASE WHEN DB_NAME() = N'ZED_SURVEILLANCE'
             THEN N'C.IdDisabled IS NULL AND ((C.CertificationStatus < 2 AND ISNULL(C.DesktopAssessorId, '''') = '''')
                   OR (C.CertificationStatus IN (6, 8) AND ISNULL(C.SiteAssessorId, '''') = '''')); SET @n = @@ROWCOUNT;'
             ELSE N'((C.CertificationStatus = 2 AND ISNULL(C.DesktopAssessorId, '''') = '''')
                   OR (C.CertificationStatus = 6 AND ISNULL(C.SiteAssessorId, '''') = '''')); SET @n = @@ROWCOUNT;' END;
    DECLARE @Stamped int = 0;
    EXEC sys.sp_executesql @Stamp, N'@n int OUTPUT', @n = @Stamped OUTPUT;
    PRINT CONCAT(DB_NAME(), N': acceptance window started; ', @Stamped, N' unit(s) already waiting for their agency kept for the Master Admin.');
    COMMIT TRANSACTION;
END
GO
