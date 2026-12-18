-- database\migrations\0251_auto_allotment_mail_by_portal.sql  (ZEDCS_V2_LIVE). Safe to re-run.
--
-- 2026-12-18 (settings review + flows review N2, the user: "Fix it"): when a unit's final submit allots its agency by round robin
-- (SP_APP_MSME_FINAL_SUBMIT -> SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN[_SILVER_GOLD], SP_V4_AUTO_ALLOT_AGENCY for every V4 level), the
-- agency's mail came from SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN: fixed HTML with "within 48 hrs" (the Admin's window is 3 days),
-- the old host loginzed.msme.gov.in and its logo, and only through the database mail queue. Now that procedure only marks the
-- allotment's history row (AgencyAllotmentHistory.MailPending = 1); the main portal sends the Admin's mail "Assessment allotted to
-- the agency" (Email Templates, DesktopAssessment.AllottedToAgency, as the Master Admin's allotment and the re-allotments do), with
-- the level's acceptance window and the portal's own address (AllotmentMails.cs, a sweep every minute).
--
--   dbo.AgencyAllotmentHistory.MailPending bit NULL   1 = the agency's allotment mail waits for the portal; 0 = taken.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50251, '0251 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH(N'dbo.AgencyAllotmentHistory', N'MailPending') IS NULL
    ALTER TABLE dbo.AgencyAllotmentHistory ADD MailPending bit NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.AgencyAllotmentHistory') AND name = N'IX_AgencyAllotmentHistory_MailPending')
    CREATE INDEX IX_AgencyAllotmentHistory_MailPending ON dbo.AgencyAllotmentHistory (Id) WHERE MailPending = 1;
GO
CREATE OR ALTER PROCEDURE dbo.SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN
(
    @ZedId varchar(200) = NULL,
    @Agency nvarchar(500) = NULL
)
AS
BEGIN
    -- V4 0251: the agency's allotment mail is the portal's (the Admin's template, the level's acceptance window): the allotment's
    -- history row (written just before by every caller) is marked; the main portal sends the mail within a minute.
    SET NOCOUNT ON;
    UPDATE dbo.AgencyAllotmentHistory SET MailPending = 1
    WHERE Id = (SELECT TOP (1) Id FROM dbo.AgencyAllotmentHistory
                WHERE ZedId = @ZedId AND LTRIM(RTRIM(AgencyId)) = LTRIM(RTRIM(@Agency))
                ORDER BY Id DESC);
END
GO
