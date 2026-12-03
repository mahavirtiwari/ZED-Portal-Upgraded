-- V4 0132 (2026-12-03, the product owner on Admin -> Questionnaire: "I want to show the selective one only to applicant").
-- Run on ZEDCS_V2_LIVE only (the ZED Certification questionnaire: Bronze, Silver, Gold and ZED-X). Additive and safe to re-run.
--
-- Column on the legacy questionnaire table dbo.Evidences:
--   AskInApp  0 = the evidence is NOT asked from the unit in the ZED MSME app (Documents Upload); the assessor sees it at the
--             desktop / site as "Not asked from the unit". NULL or 1 = asked (every evidence today: nothing changes until the
--             Admin unticks "Ask in MSME app").
-- The portal filters the app's list and the final submit's "not synced" check by SectionType + SectionCode + RequirementCode +
-- EvidenceCode. The legacy procedures are not changed: the payment still copies every evidence to dbo.MsmeEvidences, and
-- SP_MASTER_INSERT_EVIDENCES re-inserts a requirement's rows on save (the portal sets AskInApp = 0 again right after).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50132, '0132 runs on ZEDCS_V2_LIVE only.', 1;
GO
IF COL_LENGTH('dbo.Evidences', 'AskInApp') IS NULL
    ALTER TABLE dbo.Evidences ADD AskInApp bit NULL;
GO
