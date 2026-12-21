-- Run on ZEDCS_V2_LIVE (first), then on ZED_SURVEILLANCE and ZED_CONSULTANT; after 0109, 0259 and 0260. Safe to re-run: the
-- columns are added once, the history check is created again with the same list, and the functions are CREATE OR ALTER.
--
-- 2026-12-21 (the user chose option B: "a single-sector Master Admin shouldn't be able to stop the other sector's work"): a Master
-- Admin (or its sub-user) limited to one sector who blocks an agency (Consultant Organisation) that serves both sectors no longer
-- blocks its login: it stops only the new cases of its own sector for that agency. The agency still signs in and keeps every case
-- already allotted to it, that sector's included. Only a login covering both sectors blocks an agency's login. The stop has the
-- block's periods (7 days ... lifetime, or until a date), a reason, the history and a mail; an unblock resumes the sector, and the
-- portal's block expiry sweep ends a timed stop at its date. Columns on the legacy dbo.Users, no new table:
--   dbo.Users.ManufacturingStoppedOn / ServicesStoppedOn        when new cases of the sector were stopped (NULL = not stopped)
--   dbo.Users.ManufacturingStoppedUntil / ServicesStoppedUntil  the day they come again (NULL = until resumed by hand)
--   dbo.Users.ManufacturingStopReason / ServicesStopReason      the reason given
--   dbo.CK_UserBlockHistory_Action                              also 'SectorStopped' and 'SectorResumed' (the sector in Details)
--   dbo.FN_V4_AGENCY_STOPPED  (new) 1 when new cases of the unit's sector are stopped for the agency (both stopped: every unit).
--   dbo.FN_V4_OWNER_COVERS    ZEDCS_V2_LIVE and ZED_SURVEILLANCE: an agency (RoleId 2) whose sector is stopped for the unit is not
--                             covered, so the round robins (FN_V4_AGENCY_ELIGIBLE, SP_V4_AUTO_ALLOT_AGENCY and its facilitator
--                             "Direct" branch, SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN(_SILVER_GOLD), Surveillance's
--                             SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED), the app's facilitator list and the Allot lists leave it out.
--                             An assessor's chain (FN_V4_AGENCY_COVERS) is not changed: the agency still allots its assessors to the
--                             cases it has. ZED_CONSULTANT's FN_V4_OWNER_COVERS is not changed either: it also decides whether
--                             milestones 2 and 3 stay with the milestone 1 CO (0260), which is work already allotted; the portal
--                             leaves a stopped CO out of milestone 1 (the unit's choice, the round robin, Allot Consultancy).
-- On main the portal stops and resumes the agency's copy in ZED_SURVEILLANCE too, as SP_BLOCK_UNBLOCK_USER blocks it there.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT', N'ZED_SURVEILLANCE')
    THROW 50261, '0261_agency_sector_stop runs on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT only.', 1;
GO
IF COL_LENGTH('dbo.Users', 'ManufacturingStoppedOn') IS NULL ALTER TABLE dbo.Users ADD ManufacturingStoppedOn datetime NULL;
IF COL_LENGTH('dbo.Users', 'ManufacturingStoppedUntil') IS NULL ALTER TABLE dbo.Users ADD ManufacturingStoppedUntil datetime NULL;
IF COL_LENGTH('dbo.Users', 'ManufacturingStopReason') IS NULL ALTER TABLE dbo.Users ADD ManufacturingStopReason nvarchar(2000) NULL;
IF COL_LENGTH('dbo.Users', 'ServicesStoppedOn') IS NULL ALTER TABLE dbo.Users ADD ServicesStoppedOn datetime NULL;
IF COL_LENGTH('dbo.Users', 'ServicesStoppedUntil') IS NULL ALTER TABLE dbo.Users ADD ServicesStoppedUntil datetime NULL;
IF COL_LENGTH('dbo.Users', 'ServicesStopReason') IS NULL ALTER TABLE dbo.Users ADD ServicesStopReason nvarchar(2000) NULL;
GO
-- The history's actions, as 0109 creates them (0109 has the same list, so its re-run keeps these entries valid).
IF OBJECT_ID(N'dbo.UserBlockHistory', N'U') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'dbo.CK_UserBlockHistory_Action', N'C') IS NOT NULL
        ALTER TABLE dbo.UserBlockHistory DROP CONSTRAINT CK_UserBlockHistory_Action;
    ALTER TABLE dbo.UserBlockHistory WITH CHECK ADD CONSTRAINT CK_UserBlockHistory_Action
        CHECK (Action IN ('Blocked', 'Unblocked', 'Created', 'Edited', 'PasswordLink', 'MobileReset', 'SessionsEnded', 'SectorStopped', 'SectorResumed'));
END
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_STOPPED (@AgencyId varchar(50), @ZedId varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0261: 1 when a Master Admin limited to one sector has stopped new cases of the unit''s sector (FN_V4_UNIT_CATEGORY) for
    -- the agency (Users.{Sector}StoppedOn set, {Sector}StoppedUntil not come yet; NULL = until resumed). Both sectors stopped:
    -- every unit. A unit whose category is not known: only when both are stopped.
    DECLARE @m bit = 0, @s bit = 0;
    SELECT TOP (1)
        @m = CASE WHEN ManufacturingStoppedOn IS NOT NULL AND (ManufacturingStoppedUntil IS NULL OR ManufacturingStoppedUntil > GETDATE()) THEN 1 ELSE 0 END,
        @s = CASE WHEN ServicesStoppedOn IS NOT NULL AND (ServicesStoppedUntil IS NULL OR ServicesStoppedUntil > GETDATE()) THEN 1 ELSE 0 END
    FROM dbo.Users WHERE UserId = LTRIM(RTRIM(@AgencyId)) AND RoleId = 2
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @m = 0 AND @s = 0 RETURN 0;
    IF @m = 1 AND @s = 1 RETURN 1;
    DECLARE @c varchar(20) = dbo.FN_V4_UNIT_CATEGORY(@ZedId);
    RETURN CASE WHEN @c = ''Manufacturing'' THEN @m WHEN @c = ''Services'' THEN @s ELSE 0 END;
END';
GO
IF DB_NAME() IN (N'ZED_SURVEILLANCE', N'ZED_CONSULTANT')
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_STOPPED (@AgencyId varchar(50), @ZedId varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0261: as main''s, on this database''s logins (the unit''s category from this database''s Msme, else main''s).
    DECLARE @m bit = 0, @s bit = 0;
    SELECT TOP (1)
        @m = CASE WHEN ManufacturingStoppedOn IS NOT NULL AND (ManufacturingStoppedUntil IS NULL OR ManufacturingStoppedUntil > GETDATE()) THEN 1 ELSE 0 END,
        @s = CASE WHEN ServicesStoppedOn IS NOT NULL AND (ServicesStoppedUntil IS NULL OR ServicesStoppedUntil > GETDATE()) THEN 1 ELSE 0 END
    FROM dbo.Users WHERE UserId = LTRIM(RTRIM(@AgencyId)) AND RoleId = 2
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @m = 0 AND @s = 0 RETURN 0;
    IF @m = 1 AND @s = 1 RETURN 1;
    DECLARE @c varchar(20) = COALESCE(dbo.FN_V4_UNIT_CATEGORY(@ZedId), ZEDCS_V2_LIVE.dbo.FN_V4_UNIT_CATEGORY(@ZedId));
    RETURN CASE WHEN @c = ''Manufacturing'' THEN @m WHEN @c = ''Services'' THEN @s ELSE 0 END;
END';
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_OWNER_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: whether the accounts above @UserId let it take the case: an agency (RoleId 2) its creator (FN_V4_CREATOR_COVERS);
    -- an assessor (RoleId 3) its agency (Users.CreatedBy, FN_V4_AGENCY_COVERS: the agency''s own cover and its creator''s). Any
    -- other user, or one not found here, = no limit.
    -- V4 0261: and an agency whose sector a single-sector Master Admin stopped gets no new case of that sector (FN_V4_AGENCY_STOPPED).
    DECLARE @Id varchar(50) = LTRIM(RTRIM(@UserId)), @Role int, @Owner varchar(50);
    SELECT TOP (1) @Role = RoleId, @Owner = NULLIF(LTRIM(RTRIM(CreatedBy)), '''')
    FROM dbo.Users WHERE UserId = @Id AND RoleId IN (2, 3)
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Role = 2 RETURN CASE WHEN dbo.FN_V4_AGENCY_STOPPED(@Id, @ZedId) = 1 THEN 0 ELSE dbo.FN_V4_CREATOR_COVERS(@Id, @ZedId, @Level) END;
    IF @Role = 3 AND @Owner IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Owner AND RoleId = 2)
        RETURN dbo.FN_V4_AGENCY_COVERS(@Owner, @ZedId, @Level);
    RETURN 1;
END';
GO
IF DB_NAME() = N'ZED_SURVEILLANCE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_OWNER_COVERS (@UserId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0259: as main''s, on this database''s logins: an agency (2) its creator; an assessor (3) its agency. A user not kept here
    -- = main''s FN_V4_OWNER_COVERS.
    -- V4 0261: and an agency whose sector a single-sector Master Admin stopped gets no new case of that sector (FN_V4_AGENCY_STOPPED).
    DECLARE @Id varchar(50) = LTRIM(RTRIM(@UserId)), @Role int, @Owner varchar(50);
    SELECT TOP (1) @Role = RoleId, @Owner = NULLIF(LTRIM(RTRIM(CreatedBy)), '''')
    FROM dbo.Users WHERE UserId = @Id AND RoleId IN (2, 3)
    ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;
    IF @Role IS NULL RETURN ZEDCS_V2_LIVE.dbo.FN_V4_OWNER_COVERS(@Id, @ZedId, @Level);
    IF @Role = 2 RETURN CASE WHEN dbo.FN_V4_AGENCY_STOPPED(@Id, @ZedId) = 1 THEN 0 ELSE dbo.FN_V4_CREATOR_COVERS(@Id, @ZedId, @Level) END;
    IF @Owner IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Owner AND RoleId = 2)
        RETURN dbo.FN_V4_AGENCY_COVERS(@Owner, @ZedId, @Level);
    IF @Owner IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Owner)
        RETURN ZEDCS_V2_LIVE.dbo.FN_V4_OWNER_COVERS(@Id, @ZedId, @Level);
    RETURN 1;
END';
GO
PRINT '0261: agency sector stops ready on ' + DB_NAME() + '.';
GO
