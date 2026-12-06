-- V4 0145 (2026-12-06, the product owner after the Consultancy Master Admin audit: "there is no option for selection of TAT
-- dashboard, MIS dashboard for master admins in consultancy"). Run on ZED_CONSULTANT only. Additive and safe to re-run.
--
-- 0127's two columns of the legacy logins table dbo.Users, for the Consultancy portal's Master Admin (User Management, portal
-- Consultancy): the TAT dashboard (its handholding cases, read on the Consultancy portal) and the MIS dashboard (read only, from
-- the main database's MIS tables).
--   DashboardAccess  the dashboards the Admin gave the login, comma-separated: 'main:tat-dashboard', 'main:mis-dashboard' (the
--                    same names as on main: they name the dashboard, not the portal). NULL = none.
--   DashboardStates  the dashboards' data scope: comma-separated LGD state codes; NULL = all India.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50145, '0145 runs on ZED_CONSULTANT only.', 1;
GO
IF COL_LENGTH('dbo.Users', 'DashboardAccess') IS NULL
    ALTER TABLE dbo.Users ADD DashboardAccess varchar(200) NULL;
GO
IF COL_LENGTH('dbo.Users', 'DashboardStates') IS NULL
    ALTER TABLE dbo.Users ADD DashboardStates varchar(400) NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0145 TAT and MIS dashboard access of the Master Admin ready.');
GO
