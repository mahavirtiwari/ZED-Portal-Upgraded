-- V4 0152 (2026-12-09). Run on ZEDCS_V2_LIVE. Additive and safe to re-run.
--
-- The user (2026-12-09): the Feedback module "is for the feedback from our various stakeholders for the processes. It is not a
-- ticketing system where complaints / queries will be raised", and "create a section for feedback form where we can customize the
-- fields. It can be rating, it can be yes, no, it can be multiple options." One form per step (assessment, certificate, milestone,
-- surveillance, incentive), filled by the MSME units.
--
--   dbo.FeedbackFormFields      the Admin's fields of each step's form (new records: a plain dbo table): star rating, Yes / No,
--                               one choice, several choices or a comment; the choices one per line; required; on / off; order.
--                               Each step starts with today's form: the question as a star rating, the reason ticks as several
--                               choices and an optional comment (only when the step has no field yet: the Admin's form is kept).
--   dbo.FeedbackResponses       + Answers (JSON: every field as asked, with its label and the answer); Stars may be empty (a form
--                               without a star rating); it keeps the first star rating's answer for the Ratings module.
-- The tickets' tables (0128) stay as they are, unused.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50152, '0152 runs on ZEDCS_V2_LIVE.', 1;
GO
IF OBJECT_ID(N'dbo.FeedbackFormFields', N'U') IS NULL
    CREATE TABLE dbo.FeedbackFormFields (
        Id        int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_FeedbackFormFields PRIMARY KEY,
        StepKey   varchar(30)    NOT NULL,
        FieldKey  varchar(40)    NOT NULL,
        Label     nvarchar(300)  NOT NULL,
        FieldType varchar(20)    NOT NULL,
        Options   nvarchar(2000) NULL,
        Required  bit            NOT NULL CONSTRAINT DF_FeedbackFormFields_Required DEFAULT (0),
        Enabled   bit            NOT NULL CONSTRAINT DF_FeedbackFormFields_Enabled DEFAULT (1),
        SortOrder int            NOT NULL CONSTRAINT DF_FeedbackFormFields_SortOrder DEFAULT (0),
        UpdatedBy varchar(50)    NULL,
        UpdatedOn datetime2(0)   NULL
    );
GO
IF OBJECT_ID(N'dbo.CK_FeedbackFormFields_Type', N'C') IS NULL
    ALTER TABLE dbo.FeedbackFormFields WITH CHECK ADD CONSTRAINT CK_FeedbackFormFields_Type
        CHECK (FieldType IN ('rating', 'yesno', 'choice', 'multichoice', 'comment'));
GO
-- 2026-12-13 (code review): not again once 0153 replaced it with CK_FeedbackFormFields_Key (the Admin's added forms, 'form_n', fail it).
IF OBJECT_ID(N'dbo.CK_FeedbackFormFields_StepKey', N'C') IS NULL AND OBJECT_ID(N'dbo.CK_FeedbackFormFields_Key', N'C') IS NULL
    ALTER TABLE dbo.FeedbackFormFields WITH CHECK ADD CONSTRAINT CK_FeedbackFormFields_StepKey
        CHECK (StepKey IN ('assessment', 'certificate', 'milestone', 'surveillance', 'incentive'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackFormFields') AND name = N'UX_FeedbackFormFields_Key')
    CREATE UNIQUE INDEX UX_FeedbackFormFields_Key ON dbo.FeedbackFormFields (StepKey, FieldKey);
GO
-- Today's form of each step without a field yet: the question (stars), the reason ticks (several choices) and a comment.
INSERT INTO dbo.FeedbackFormFields (StepKey, FieldKey, Label, FieldType, Options, Required, Enabled, SortOrder)
SELECT s.StepKey, f.FieldKey, f.Label, f.FieldType, f.Options, f.Required, 1, f.SortOrder
FROM dbo.FeedbackSteps s
CROSS APPLY (VALUES
    ('overall', s.Question, 'rating', CAST(NULL AS nvarchar(2000)), CAST(1 AS bit), 1),
    ('reasons', N'What stood out?', 'multichoice', s.Reasons, CAST(0 AS bit), 2),
    ('comment', N'Anything else you would like to tell us?', 'comment', CAST(NULL AS nvarchar(2000)), CAST(0 AS bit), 3)
) AS f (FieldKey, Label, FieldType, Options, Required, SortOrder)
WHERE NOT EXISTS (SELECT 1 FROM dbo.FeedbackFormFields x WHERE x.StepKey = s.StepKey)
  AND (f.FieldKey <> 'reasons' OR NULLIF(LTRIM(RTRIM(s.Reasons)), N'') IS NOT NULL);
GO
IF COL_LENGTH(N'dbo.FeedbackResponses', N'Answers') IS NULL
    ALTER TABLE dbo.FeedbackResponses ADD Answers nvarchar(max) NULL;
GO
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.FeedbackResponses') AND name = N'Stars' AND is_nullable = 0)
    ALTER TABLE dbo.FeedbackResponses ALTER COLUMN Stars tinyint NULL;
GO
