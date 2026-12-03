-- V4 0127 (2026-12-03, the product owner approved the TAT dashboard): incentive TAT per scheme and who may view the TAT
-- dashboard. Run on ZEDCS_V2_LIVE only (after 0101, which made the TAT tables). Additive and safe to re-run.
--
-- Columns on the TAT tables of 0101 (dbo.TatStatusDays, dbo.TatRelations; the incentives live in the main database only):
--   Module   NULL = the portal's own module (Assessment on this database), as every row before; 'Incentives' = a row of the
--            incentive TAT, which the Incentives Master Admin edits (its Incentive TAT page). On an incentive row Certification
--            holds the scheme code (dbo.Incentives.SchemeCode, varchar(40)) instead of a level, and StatusCode the application's
--            status (FinancialAssistance.SchemeStatus: Submitted, WithAgency, ... Qc, Approved); a relation with Certification
--            NULL is for every scheme. The status codes of the two modules never meet (numbers and milestone keys / words), so the
--            primary key (Certification, StatusCode) stays.
--
-- Columns on the legacy logins table dbo.Users (new fields about an existing record):
--   DashboardAccess  the dashboards the Admin gave a Master Admin or an Incentives Master Admin (User Management), as
--                    "{portal}:{key}" like ScreenAccess: 'main:tat-dashboard'. NULL = none. A Dashboard Admin keeps its ticks in
--                    ScreenAccess (0058); ScreenAccess of a Master Admin is left alone ('incentives' marks the Incentives Master
--                    Admin and is compared whole by 0114, the expenditure lists and the sign-in).
--   DashboardStates  the data scope of the TAT dashboard (and the later MIS dashboard) of a Dashboard Admin, Master Admin or
--                    Incentives Master Admin: comma-separated LGD state codes (Msme.StateId); NULL = all India.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50127, '0127 runs on ZEDCS_V2_LIVE only.', 1;
GO
IF OBJECT_ID(N'dbo.TatStatusDays', N'U') IS NULL OR OBJECT_ID(N'dbo.TatRelations', N'U') IS NULL
    THROW 50127, '0127: dbo.TatStatusDays / dbo.TatRelations are missing (run 0101 first).', 1;
GO

-- ---------------------------------------------------------------- the incentive TAT (module of a TAT row)
IF COL_LENGTH('dbo.TatStatusDays', 'Module') IS NULL
    ALTER TABLE dbo.TatStatusDays ADD Module varchar(20) NULL;
GO
IF OBJECT_ID(N'dbo.CK_TatStatusDays_Module', N'C') IS NULL
    EXEC (N'ALTER TABLE dbo.TatStatusDays WITH CHECK ADD CONSTRAINT CK_TatStatusDays_Module CHECK (Module IS NULL OR Module = ''Incentives'');');
GO
IF COL_LENGTH('dbo.TatRelations', 'Module') IS NULL
    ALTER TABLE dbo.TatRelations ADD Module varchar(20) NULL;
GO
IF OBJECT_ID(N'dbo.CK_TatRelations_Module', N'C') IS NULL
    EXEC (N'ALTER TABLE dbo.TatRelations WITH CHECK ADD CONSTRAINT CK_TatRelations_Module CHECK (Module IS NULL OR Module = ''Incentives'');');
GO

-- ---------------------------------------------------------------- who may view the TAT dashboard, and its data scope
IF COL_LENGTH('dbo.Users', 'DashboardAccess') IS NULL
    ALTER TABLE dbo.Users ADD DashboardAccess varchar(200) NULL;
GO
IF COL_LENGTH('dbo.Users', 'DashboardStates') IS NULL
    ALTER TABLE dbo.Users ADD DashboardStates varchar(400) NULL;
GO
PRINT CONCAT(DB_NAME(), N': 0127 incentive TAT and TAT dashboard viewers ready.');
GO
