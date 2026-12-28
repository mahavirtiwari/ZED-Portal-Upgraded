-- V4 0290 (2026-12-29, the user: "He can also edit his remark, everything, and he will do the final submit from web. Then lead
-- can only close the assessment through web. ... if NC raised for co-assessor, it will go to the co-assessor for review and
-- closure"). Run on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Additive and safe to re-run.
--
-- A site assessment with two assessors: each assessor reviews the own parameters (dbo.MsmeSections.AssessorId, copied to every NC
-- round) on the web, in the first review and in every NC round. The co-assessor final-submits the own part; the lead assessor's
-- final submit waits for it. Columns on the legacy case table dbo.MsmeCertifications:
--   CoSubmittedRound    the round (NcCount, 0 = the first review) the co-assessor submitted; NULL = not submitted. Set back to
--                       NULL when the lead final-submits, so a case sent back needs the co-assessor's submission again.
--   CoSubmittedBy       that co-assessor (dbo.Users UserId), CoSubmittedOn when, CoSubmittedRemarks the comments.
--   CoEditLeaseUserId / CoEditLeaseToken / CoEditLeaseUntil
--                       the co-assessor's own editing window (as EditLease* of 0137, which stay the lead's), so both can work at
--                       the same time.
-- NULL everywhere for the cases of today: the co-assessor of a case that is open now submits once on the web.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications', N'U') IS NULL
    THROW 50290, '0290 needs dbo.MsmeCertifications (run it on ZEDCS_V2_LIVE and ZED_SURVEILLANCE).', 1;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'CoSubmittedRound') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD CoSubmittedRound int NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'CoSubmittedBy') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD CoSubmittedBy varchar(100) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'CoSubmittedOn') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD CoSubmittedOn datetime NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'CoSubmittedRemarks') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD CoSubmittedRemarks varchar(2000) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'CoEditLeaseUserId') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD CoEditLeaseUserId varchar(100) NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'CoEditLeaseToken') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD CoEditLeaseToken uniqueidentifier NULL;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'CoEditLeaseUntil') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD CoEditLeaseUntil datetime NULL;
GO
