-- Run on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE. Additive and safe to re-run.
-- 2026-12-10 (the user: "Please provide option for duration selection during the block of users, any type of user ... with
-- lifetime block also"): every staff block now has a duration (7 days, 15 days, 1 month, 3 months, 6 months, 1 year, until a
-- date, or lifetime). Columns on the existing tables, no new table:
--   dbo.Users.BlockedUntil            when the block of a blocked login ends (the start of that day); NULL = lifetime (only an
--                                     unblock by an authorised user brings the login back). Every block before this migration
--                                     is a lifetime block. The portals unblock a login whose time has come at its sign-in (web
--                                     and apps) and in a sweep every few minutes (Features/Staff/Users/BlockExpirySweep.cs).
--   dbo.V4SubUsers.BlockedUntil       the same for sub-users (operation admins of Master Admins, sub-users of agencies / COs).
--   dbo.UserBlockHistory.BlockedUntil the end chosen for a 'Blocked' entry (NULL = lifetime).
--   dbo.UserBlockHistory.BlockPeriod  the choice of a 'Blocked' entry: 7d, 15d, 1m, 3m, 6m, 1y, date or lifetime (NULL before
--                                     this migration); on an 'Unblocked' entry 'auto' marks the automatic unblock at the end of
--                                     the period, and 'auto-mail' one whose unblock mail is still to be sent.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE' AND DB_NAME() NOT LIKE N'%ZED_CONSULTANT' AND DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50157, '0157_block_duration runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE only.', 1;
GO
IF COL_LENGTH('dbo.Users', 'BlockedUntil') IS NULL
    ALTER TABLE dbo.Users ADD BlockedUntil datetime NULL;
GO
IF OBJECT_ID(N'dbo.V4SubUsers', N'U') IS NOT NULL AND COL_LENGTH('dbo.V4SubUsers', 'BlockedUntil') IS NULL
    ALTER TABLE dbo.V4SubUsers ADD BlockedUntil datetime NULL;
GO
IF OBJECT_ID(N'dbo.UserBlockHistory', N'U') IS NOT NULL AND COL_LENGTH('dbo.UserBlockHistory', 'BlockedUntil') IS NULL
    ALTER TABLE dbo.UserBlockHistory ADD BlockedUntil datetime NULL;
GO
IF OBJECT_ID(N'dbo.UserBlockHistory', N'U') IS NOT NULL AND COL_LENGTH('dbo.UserBlockHistory', 'BlockPeriod') IS NULL
    ALTER TABLE dbo.UserBlockHistory ADD BlockPeriod varchar(20) NULL;
GO
