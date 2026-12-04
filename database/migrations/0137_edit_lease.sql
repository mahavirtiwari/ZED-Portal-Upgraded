-- V4 0137 (2026-12-04, the product owner on assessors and consultants opening one case in several windows: "go ahead in all
-- the modules"). Run on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT. Additive and safe to re-run.
--
-- One editing window per case: the web pages of the desktop assessment, the remote / onsite assessment (main and surveillance)
-- and the handholding milestone (consultancy) hold an edit lease on the case row. A second window opens read-only and may take
-- the lease over ("Edit here instead"); the old window turns read-only on its next save or heartbeat. Saves and the final
-- submit need the current lease. Columns on the legacy case table dbo.MsmeCertifications:
--   EditLeaseUserId  the staff user holding the lease (dbo.Users UserId).
--   EditLeaseToken   the holding window's token (sent by the page in the X-Edit-Lease header).
--   EditLeaseUntil   the lease ends at this server time unless renewed (the page renews it about every 60 seconds; 3 minutes).
-- NULL everywhere = nobody is editing (every row today; the mobile apps never use the lease).
--
-- ZED_CONSULTANT only: the same three columns on dbo.AllotedCoAssessors. A co-consultant edits only the sections given to them,
-- at the same time as the lead, so each co-consultant's allotment row holds that co-consultant's own lease.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications', N'U') IS NULL
    THROW 50137, '0137 needs dbo.MsmeCertifications (run it on ZEDCS_V2_LIVE, ZED_SURVEILLANCE and ZED_CONSULTANT).', 1;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'EditLeaseUserId') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD EditLeaseUserId varchar(100) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'EditLeaseToken') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD EditLeaseToken uniqueidentifier NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'EditLeaseUntil') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD EditLeaseUntil datetime NULL;
GO
IF OBJECT_ID(N'dbo.AllotedCoAssessors', N'U') IS NOT NULL AND COL_LENGTH('dbo.AllotedCoAssessors', 'EditLeaseUserId') IS NULL
    ALTER TABLE dbo.AllotedCoAssessors ADD EditLeaseUserId varchar(100) NULL;
GO
IF OBJECT_ID(N'dbo.AllotedCoAssessors', N'U') IS NOT NULL AND COL_LENGTH('dbo.AllotedCoAssessors', 'EditLeaseToken') IS NULL
    ALTER TABLE dbo.AllotedCoAssessors ADD EditLeaseToken uniqueidentifier NULL;
GO
IF OBJECT_ID(N'dbo.AllotedCoAssessors', N'U') IS NOT NULL AND COL_LENGTH('dbo.AllotedCoAssessors', 'EditLeaseUntil') IS NULL
    ALTER TABLE dbo.AllotedCoAssessors ADD EditLeaseUntil datetime NULL;
GO
