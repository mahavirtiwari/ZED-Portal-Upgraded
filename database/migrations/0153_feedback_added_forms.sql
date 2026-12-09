-- V4 0153 (2026-12-09). Run on ZEDCS_V2_LIVE (after 0152). Additive and safe to re-run.
--
-- The user (2026-12-09), Admin -> Settings -> Feedback: "I want to add one new feedback form. There is no provision for the same.
-- Please provide the same. During creation I can decide the feedback form is for which status with other option". The Admin adds a
-- form, names it and picks what asks it: the module (Certification, Handholding, Surveillance, Incentives), for Certification the
-- level (or every level) and the status of the module's cases (the statuses of Administration -> TAT). It then works as the five
-- standard forms: the unit is asked once when its case reaches that status (dashboard, ZED MSME app, e-mail link) and the answers
-- show in Feedback and Ratings. An added form can be deleted (its answers stay); one module + status (+ level) has one form.
--
--   dbo.FeedbackSteps       + FormName       the added form's name (the standard forms keep their names in Administration -> Texts)
--                           + Module         Certification / Handholding / Surveillance / Incentives (also set on the standard five)
--                           + Level          the certification level asked about (NULL = every level)
--                           + TriggerStatus  the status code that asks it ('16'; an incentive's 'Approved'); NULL on the standard five
--                           + IsCustom       1 = added by the Admin (StepKey 'form_<n>')
--                           + SendMail       0 = no request e-mail (only the dashboard card and the app)
--                           + CreatedOn      when it was added (server time, as the cases' status dates: only cases reaching the
--                                            status from then on are asked)
--                           + DeletedOn / DeletedBy  an added form deleted by the Admin (switched off; its answers stay)
--   The StepKey checks of dbo.FeedbackSteps and dbo.FeedbackFormFields also allow 'form_<n>'.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50153, '0153 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'FormName') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD FormName nvarchar(100) NULL;
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'Module') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD Module varchar(20) NULL;
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'Level') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD Level varchar(50) NULL;
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'TriggerStatus') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD TriggerStatus varchar(30) NULL;
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'IsCustom') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD IsCustom bit NOT NULL CONSTRAINT DF_FeedbackSteps_IsCustom DEFAULT (0);
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'SendMail') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD SendMail bit NOT NULL CONSTRAINT DF_FeedbackSteps_SendMail DEFAULT (1);
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'CreatedOn') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD CreatedOn datetime NULL;
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'DeletedOn') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD DeletedOn datetime2(0) NULL;
GO
IF COL_LENGTH(N'dbo.FeedbackSteps', N'DeletedBy') IS NULL
    ALTER TABLE dbo.FeedbackSteps ADD DeletedBy varchar(50) NULL;
GO
-- The standard five's module (only where not set yet).
UPDATE dbo.FeedbackSteps
SET Module = CASE StepKey WHEN 'milestone' THEN 'Handholding' WHEN 'surveillance' THEN 'Surveillance' WHEN 'incentive' THEN 'Incentives' ELSE 'Certification' END
WHERE Module IS NULL AND StepKey IN ('assessment', 'certificate', 'milestone', 'surveillance', 'incentive');
GO
-- The step keys: the standard five and the added forms' 'form_<n>'.
IF OBJECT_ID(N'dbo.CK_FeedbackSteps_StepKey', N'C') IS NOT NULL
    ALTER TABLE dbo.FeedbackSteps DROP CONSTRAINT CK_FeedbackSteps_StepKey;
GO
IF OBJECT_ID(N'dbo.CK_FeedbackSteps_Key', N'C') IS NULL
    ALTER TABLE dbo.FeedbackSteps WITH CHECK ADD CONSTRAINT CK_FeedbackSteps_Key
        CHECK (StepKey IN ('assessment', 'certificate', 'milestone', 'surveillance', 'incentive') OR StepKey LIKE 'form[_][1-9]%');
GO
IF OBJECT_ID(N'dbo.CK_FeedbackFormFields_StepKey', N'C') IS NOT NULL
    ALTER TABLE dbo.FeedbackFormFields DROP CONSTRAINT CK_FeedbackFormFields_StepKey;
GO
IF OBJECT_ID(N'dbo.CK_FeedbackFormFields_Key', N'C') IS NULL
    ALTER TABLE dbo.FeedbackFormFields WITH CHECK ADD CONSTRAINT CK_FeedbackFormFields_Key
        CHECK (StepKey IN ('assessment', 'certificate', 'milestone', 'surveillance', 'incentive') OR StepKey LIKE 'form[_][1-9]%');
GO
IF OBJECT_ID(N'dbo.CK_FeedbackSteps_Module', N'C') IS NULL
    ALTER TABLE dbo.FeedbackSteps WITH CHECK ADD CONSTRAINT CK_FeedbackSteps_Module
        CHECK (Module IS NULL OR Module IN ('Certification', 'Handholding', 'Surveillance', 'Incentives'));
GO
-- One live added form per module + status + level (NULL = every level counts as one value here; the portal also refuses a level
-- form next to an every-level form of the same status, and a status a standard form already asks at).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackSteps') AND name = N'UX_FeedbackSteps_Trigger')
    CREATE UNIQUE INDEX UX_FeedbackSteps_Trigger ON dbo.FeedbackSteps (Module, TriggerStatus, Level)
        WHERE IsCustom = 1 AND DeletedOn IS NULL;
GO
