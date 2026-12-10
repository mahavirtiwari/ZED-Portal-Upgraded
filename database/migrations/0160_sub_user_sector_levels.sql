-- 2026-12-10 (the user: "sub-user is able to see all the states, sectors, etc."): a sub-user's sector and levels, beside its states
-- (0087). Staff → Operation Admins / Sub-Users. Run on each system's database (ZEDCS_V2_LIVE, ZED_CONSULTANT, ZED_SURVEILLANCE),
-- after 0087. Additive and safe to re-run: two columns on dbo.V4SubUsers.
--   ScopeSector  'Manufacturing' or 'Services' (the unit's category, as a Master Admin's own scope, Users.SectorActivity);
--                NULL = both. Within the owner's: an agency's / organisation's Users.SectorActivity, a Master Admin's scope.
--   ScopeLevels  comma-separated level codes (dbo.SectionTypes codes, ZED-X = 'ZEDX'); NULL = every level. Within the owner's:
--                an agency's allowed levels (main), a Master Admin's scope levels.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID('dbo.V4SubUsers', 'U') IS NOT NULL AND COL_LENGTH('dbo.V4SubUsers', 'ScopeSector') IS NULL
    ALTER TABLE dbo.V4SubUsers ADD ScopeSector varchar(20) NULL;
GO
IF OBJECT_ID('dbo.V4SubUsers', 'U') IS NOT NULL AND COL_LENGTH('dbo.V4SubUsers', 'ScopeLevels') IS NULL
    ALTER TABLE dbo.V4SubUsers ADD ScopeLevels varchar(500) NULL;
GO
