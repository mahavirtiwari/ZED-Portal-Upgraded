-- V4 0167 (2026-12-15, approved change to the Handholding TAT): days per handholding milestone. Run on ZEDCS_V2_LIVE,
-- ZED_CONSULTANT and ZED_SURVEILLANCE (the databases of 0101), after 0101 (and 0127 on ZEDCS_V2_LIVE). Safe to re-run.
--
-- Column on the TAT table of 0101 (dbo.TatStatusDays; a new field about an existing record):
--   Milestone  tinyint NOT NULL DEFAULT 0. 0 = the days apply to every milestone (every row before this, and every row of
--              Assessment, Surveillance and the incentive TAT); 1-3 = the days of that handholding milestone only
--              (Consultancy; a case's milestone is its NcCount). Administration -> TAT (Handholding) shows Milestone 1 /
--              Milestone 2 / Milestone 3 per stage: Milestone 1 is the 0 row, Milestone 2 and 3 are their own rows, and a
--              milestone without its own row uses the 0 row ("same as Milestone 1"). The evaluator (TatRules.DaysFor) looks for
--              (level, status, case milestone) first, then (level, status, 0).
--   The primary key becomes (Certification, StatusCode, Milestone). Existing rows keep Milestone 0, so nothing changes until
--   the Admin sets a Milestone 2 or 3 day.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT', N'ZED_SURVEILLANCE')
    THROW 50167, '0167 runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE.', 1;
GO
IF OBJECT_ID(N'dbo.TatStatusDays', N'U') IS NULL
    THROW 50167, '0167 needs dbo.TatStatusDays (migration 0101).', 1;
GO

-- ---------------------------------------------------------------- the milestone of a row (0 = every milestone)
IF COL_LENGTH('dbo.TatStatusDays', 'Milestone') IS NULL
    ALTER TABLE dbo.TatStatusDays ADD Milestone tinyint NOT NULL CONSTRAINT DF_TatStatusDays_Milestone DEFAULT (0);
GO
IF OBJECT_ID(N'dbo.CK_TatStatusDays_Milestone', N'C') IS NULL
    EXEC (N'ALTER TABLE dbo.TatStatusDays WITH CHECK ADD CONSTRAINT CK_TatStatusDays_Milestone CHECK (Milestone BETWEEN 0 AND 3);');
GO

-- ---------------------------------------------------------------- primary key (Certification, StatusCode, Milestone)
-- Only when the key does not hold Milestone yet: the old key (whatever its name) is dropped and the new one made, in one
-- transaction, so a failure leaves the old key in place.
IF NOT EXISTS (SELECT 1
               FROM sys.key_constraints K
               JOIN sys.index_columns IC ON IC.object_id = K.parent_object_id AND IC.index_id = K.unique_index_id
               JOIN sys.columns C ON C.object_id = IC.object_id AND C.column_id = IC.column_id
               WHERE K.parent_object_id = OBJECT_ID(N'dbo.TatStatusDays') AND K.type = 'PK' AND C.name = N'Milestone' AND IC.key_ordinal > 0)
BEGIN
    BEGIN TRANSACTION;
    DECLARE @pk sysname = (SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TatStatusDays') AND type = 'PK');
    IF @pk IS NOT NULL
    BEGIN
        DECLARE @drop nvarchar(400) = N'ALTER TABLE dbo.TatStatusDays DROP CONSTRAINT ' + QUOTENAME(@pk) + N';';
        EXEC sp_executesql @drop;
    END
    ALTER TABLE dbo.TatStatusDays ADD CONSTRAINT PK_TatStatusDays PRIMARY KEY CLUSTERED (Certification, StatusCode, Milestone);
    COMMIT TRANSACTION;
    PRINT CONCAT(DB_NAME(), N': 0167 primary key of dbo.TatStatusDays now (Certification, StatusCode, Milestone).');
END
GO
PRINT CONCAT(DB_NAME(), N': 0167 TAT days per milestone ready.');
GO
