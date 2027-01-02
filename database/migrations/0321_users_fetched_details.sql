-- Run on ZEDCS_V2_LIVE and ZED_CONSULTANT. Safe to re-run.
--
-- Editing an assessor / consultant follows Administration -> Settings -> Professional Verification (2027-01-02, rule 90): with a check
-- on, the details that came from the training portal or the other portal's API cannot be changed or removed. New column of the legacy
-- table, written when a person is added:
--   dbo.Users.FetchedDetails   varchar(60) NULL   certificateNo,pan,name,email,mobile (those fetched); '' = all typed; NULL = not known
-- People added before keep NULL: while a check is on their details stay locked, as before. Surveillance adds and edits nobody.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT')
    THROW 50321, '0321 runs on ZEDCS_V2_LIVE and ZED_CONSULTANT.', 1;
GO
IF COL_LENGTH('dbo.Users', 'FetchedDetails') IS NULL ALTER TABLE dbo.Users ADD FetchedDetails varchar(60) NULL;
GO
