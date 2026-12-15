-- V4 0179 (2026-12-15, the user: "Same as agencies"). Runs on ZED_CONSULTANT and ZEDCS_V2_LIVE (after 0178). Additive and safe
-- to re-run: every column has a guard, the start date is written by the first run only, the rating measure only into a missing row.
--
-- The acceptance window of 0136 on the Consultancy portal: a Consultant Organisation must accept a handholding milestone allotted
-- to it (allot its lead consultant) or reject it within N calendar days (default 3; Admin -> TAT -> "Acceptance window" with the
-- portal switch on Consultancy, per level). Reminders after day 1 and on the last day; on expiry the milestone is taken back as a
-- rejection ("Not accepted within the time limit") and re-allotted by the round robin of 0122 (never to the lapsed organisation),
-- when the Admin's automatic switch is on. The lapse counts in the organisation's rating (measure 'acceptance').
--
-- ZED_CONSULTANT, columns of the legacy tables (no V4 side table), as 0136 on main and Surveillance:
--   dbo.MsmeCertifications.AgencyWindowAgency / AgencyWindowFrom / AgencyWindowAuto / AgencyWindowReminders   the running window
--                                                 of the milestone row (one row per milestone, NcCount = milestone)
--   dbo.MsmeCertifications.AgencyLapsedOn, LapsedAgencies   the last lapse; the organisations whose window lapsed
--   dbo.Users.AcceptanceLapses                    per organisation: the milestones it let lapse
-- dbo.MsmeCertifications_Moveback is left as it is (0137 and 0166 did not add their columns there either).
-- The days per level are dbo.V4Settings 'Allotment.AcceptanceDays.<level>' (ZED_CONSULTANT's dbo.SectionTypes has no level flag).
-- dbo.V4Settings 'Allotment.AcceptanceWindowFrom': when the feature started on ZED_CONSULTANT. The milestones waiting for their
-- organisation at that moment are stamped AgencyWindowAuto = 0 (never moved automatically; the Master Admin re-allots them).
--
-- ZEDCS_V2_LIVE: dbo.RatingMeasures ('ConsultantOrganisation', 'acceptance', weight 10), the key allowed since 0178.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZED_CONSULTANT', N'ZEDCS_V2_LIVE')
    THROW 50179, '0179 runs on ZED_CONSULTANT and ZEDCS_V2_LIVE.', 1;
GO
IF DB_NAME() = N'ZED_CONSULTANT'
BEGIN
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
END
GO
-- First run only: the start date, and the milestones already waiting for their organisation stamped as allotted before it. The
-- waiting milestones as the portal reads them (Features/Staff/Assessment/AgencyAcceptance.cs, ConsultancyWaiting): paid (status 6),
-- an organisation set, not accepted or rejected, no lead consultant. Their window starts at the milestone's last allotment line
-- (MsmeHistory 'CoAlloted' of SP_ASSESSMENT_ALLOT_TO_AGENCY), else the status date.
IF DB_NAME() = N'ZED_CONSULTANT' AND NOT EXISTS (SELECT 1 FROM dbo.V4Settings WHERE SettingKey = 'Allotment.AcceptanceWindowFrom')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    INSERT INTO dbo.V4Settings (SettingKey, SettingValue, UpdatedBy)
    VALUES ('Allotment.AcceptanceWindowFrom', CONVERT(nvarchar(30), GETDATE(), 126), 'migration 0179');

    DECLARE @Stamp nvarchar(max) = N'
        UPDATE C SET AgencyWindowAgency = LTRIM(RTRIM(C.CertificationBodyUserId)),
            AgencyWindowFrom = COALESCE(H.LastOn, C.CertificationStatusDate, GETDATE()), AgencyWindowAuto = 0, AgencyWindowReminders = 2
        FROM dbo.MsmeCertifications C
        OUTER APPLY (SELECT MAX(h.CreatedDate) AS LastOn FROM dbo.MsmeHistory h
                     WHERE h.ZedId = C.ZedId AND h.CertificationType = C.Certification AND h.NcCount = C.NcCount AND h.StatusType = ''CoAlloted'') H
        WHERE LTRIM(RTRIM(ISNULL(C.CertificationBodyUserId, ''''))) <> '''' AND C.AcceptOrRejectDate IS NULL
          AND ISNULL(C.ReasonForRejection, '''') = '''' AND C.IdDisabled IS NULL AND C.Certification <> ''Bronze''
          AND C.CertificationStatus = 6 AND ISNULL(C.SiteAssessorId, '''') = ''''; SET @n = @@ROWCOUNT;';
    DECLARE @Stamped int = 0;
    EXEC sys.sp_executesql @Stamp, N'@n int OUTPUT', @n = @Stamped OUTPUT;
    PRINT CONCAT(DB_NAME(), N': acceptance window started; ', @Stamped, N' milestone(s) already waiting for their organisation kept for the Master Admin.');
    COMMIT TRANSACTION;
END
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
BEGIN
    IF OBJECT_ID(N'dbo.RatingMeasures', N'U') IS NULL
        THROW 50179, 'Run 0130 and 0178 first.', 1;
    IF OBJECT_ID(N'dbo.CK_RatingMeasures_Key', N'C') IS NOT NULL
       AND OBJECT_DEFINITION(OBJECT_ID(N'dbo.CK_RatingMeasures_Key')) NOT LIKE '%acceptance%'
        THROW 50179, 'Run 0178 first.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.RatingMeasures WHERE EntityType = 'ConsultantOrganisation' AND MeasureKey = 'acceptance')
        INSERT INTO dbo.RatingMeasures (EntityType, MeasureKey, Enabled, Weight) VALUES ('ConsultantOrganisation', 'acceptance', 1, 10);
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'dbo.Users') AND name = N'V4_0179_CoAcceptance')
    EXEC sys.sp_addextendedproperty @name = N'V4_0179_CoAcceptance', @value = N'Consultant Organisation acceptance window, migration 0179', @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'Users';
GO
