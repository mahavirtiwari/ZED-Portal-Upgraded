-- V4 0146 (2026-12-06, Consultant login audit). Run on ZED_CONSULTANT and ZED_SURVEILLANCE. Additive and safe to re-run.
--
-- dbo.UserLoginsWeb (one row per staff sign-in, written by SP_UPDATE_LOGIN) has CreatedDate DEFAULT getdate() on ZEDCS_V2_LIVE
-- only: on these two databases every sign-in was stored without a date, so My profile always said "This is your first
-- sign-in". The same default as on main, for the sign-ins from now on (the rows already stored have no date to recover).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZED_CONSULTANT', N'ZED_SURVEILLANCE')
    THROW 50146, '0146 runs on ZED_CONSULTANT and ZED_SURVEILLANCE only.', 1;
GO
IF OBJECT_ID(N'dbo.UserLoginsWeb', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.UserLoginsWeb') AND name = N'CreatedDate' AND default_object_id <> 0)
    ALTER TABLE dbo.UserLoginsWeb ADD CONSTRAINT DF_UserLoginsWeb_CreatedDate DEFAULT (getdate()) FOR CreatedDate;
GO
PRINT CONCAT(DB_NAME(), N': 0146 sign-in date default ready.');
GO
