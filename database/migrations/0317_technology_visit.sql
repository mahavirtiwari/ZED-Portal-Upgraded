-- V4 0317 (2026-12-30, the user on rule 64): the onsite visit of an incentive scheme (Technology Upgradation) works like the site
-- assessment: punch in and out with the face check, an opening meeting, each technology on its own, the bank account and cheque.
-- Run on ZEDCS_V2_LIVE. Additive and safe to re-run. New columns on the legacy table dbo.FinancialAssistance only; nothing is filled:
-- VisitVersion stays NULL on every application already submitted, which keeps the visit it had. The final submit writes 2.
--
--   VisitVersion            2 = the new visit (NULL = the earlier one)
--   VisitEndedOn            the punch out (VisitStartedOn of 0106 is the punch in), VisitEndLatitude / VisitEndLongitude its place
--   VisitFaceIn / FaceOut   the face check of the two punches (Match, Mismatch, NotLive ...)
--   VisitMeetingOn          the opening meeting, VisitMeetingRemarks, VisitParticipants (JSON: name, designation, verifier)
--   VisitItems              per item: changed amount and reason, make, model, serial number (JSON)
--   VisitChecklist          the points ticked at the final submission (JSON list of texts)
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50317, '0317 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitVersion') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitVersion int NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitEndedOn') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitEndedOn datetime NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitEndLatitude') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitEndLatitude varchar(50) NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitEndLongitude') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitEndLongitude varchar(50) NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitFaceIn') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitFaceIn varchar(20) NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitFaceOut') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitFaceOut varchar(20) NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitMeetingOn') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitMeetingOn datetime NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitMeetingRemarks') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitMeetingRemarks varchar(2000) NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitParticipants') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitParticipants varchar(max) NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitItems') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitItems varchar(max) NULL;
IF COL_LENGTH('dbo.FinancialAssistance', 'VisitChecklist') IS NULL ALTER TABLE dbo.FinancialAssistance ADD VisitChecklist varchar(max) NULL;
GO
PRINT N'0317: the onsite visit of rule 64 is ready.';
GO
