-- V4 0267 (2026-12-22). Run on ZEDCS_V2_LIVE (after 0128). Safe to re-run.
--
-- The user (2026-12-22, the applicant's Feedback page): "Please do not put 'Not Now' button. Keep listed in his login. Whenever he
-- will get time, he will reply." The applicant can no longer put a feedback off, and every item put off before ("Not now",
-- Status 'Skipped') is waiting again: it shows on the dashboard, the Feedback page and the ZED MSME app until it is answered.
--
--   dbo.FeedbackDue  Status 'Skipped' -> 'Pending', ClosedOn cleared (the time it was put off; an open item has none)
--
-- MailedOn is left as it is.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50267, '0267 runs on ZEDCS_V2_LIVE.', 1;
IF OBJECT_ID(N'dbo.FeedbackDue', N'U') IS NULL
    THROW 50267, 'Run 0128 first.', 1;
GO
UPDATE dbo.FeedbackDue SET Status = 'Pending', ClosedOn = NULL WHERE Status = 'Skipped';
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'dbo.FeedbackDue') AND name = N'V4_0267_NoNotNow')
    EXEC sys.sp_addextendedproperty @name = N'V4_0267_NoNotNow', @value = N'Feedback put off with Not now is waiting again, migration 0267', @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'FeedbackDue';
GO
