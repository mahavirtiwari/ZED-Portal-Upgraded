-- V4 0128 (2026-12-03, the product owner approved the Feedback module). Run on ZEDCS_V2_LIVE. Additive and safe to re-run.
--
-- Everything of the module is kept in the main database, also for the handholding milestones (ZED_CONSULTANT) and the
-- surveillance rounds (ZED_SURVEILLANCE): the MSME answers on the main portal, in the ZED MSME app (main mobile host) or from an
-- e-mail link of the main portal, and the Admin works only from the main portal. The main portal's feedback sweep reads the
-- other two databases with three-part names (as the MSME bell, MsmeNotificationsController) and the NEFT payment of the
-- Consultancy portal writes its "feedback due" row here the same way (ZEDCS_V2_LIVE.dbo.FeedbackDue).
--
-- New records (plain dbo tables):
--   dbo.FeedbackSteps          the Admin's setup per step (assessment, certificate, milestone, surveillance, incentive):
--                              on/off, the question and the reason ticks (one per line)
--   dbo.FeedbackDue            one "feedback due" item per step event (the source row: MsmeCertifications.Id of the system, or
--                              FinancialAssistance.Id), Pending / Answered / Skipped, when its request mail went out; Topic
--                              names an incentive (Financial Assistance, Technology Upgradation or the scheme's name)
--   dbo.FeedbackResponses      the answer: 1-5 stars, the reasons ticked, the comment, the channel (Web / App / Email)
--   dbo.FeedbackSubjects       who the item is about (agency, assessor, consultant organisation, consultant, incentive agency,
--                              verification officer) with the name at that time, for the Ratings module's averages
--   dbo.FeedbackCategories     the sub-categories of Feedback / Suggestion / Complaint the Admin lists
--   dbo.FeedbackTickets        the anytime feedback, suggestion or complaint: ticket number, owner, status and the times
--                              opened / assigned / first reply / resolved (the TAT dashboard)
--   dbo.FeedbackTicketReplies  the replies, each with the status it set
-- Settings in dbo.V4Settings: Feedback.StartedOn (events before it never ask for feedback), Feedback.LinkDays (how long an
-- e-mail link opens the feedback page, 30 days).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50128, '0128 runs on ZEDCS_V2_LIVE.', 1;
GO
IF OBJECT_ID(N'dbo.FeedbackSteps', N'U') IS NULL
    CREATE TABLE dbo.FeedbackSteps (
        StepKey   varchar(30)    NOT NULL CONSTRAINT PK_FeedbackSteps PRIMARY KEY,
        Enabled   bit            NOT NULL CONSTRAINT DF_FeedbackSteps_Enabled DEFAULT (1),
        Question  nvarchar(300)  NOT NULL,
        Reasons   nvarchar(2000) NULL,
        SortOrder int            NOT NULL CONSTRAINT DF_FeedbackSteps_SortOrder DEFAULT (0),
        UpdatedBy varchar(50)    NULL,
        UpdatedOn datetime2(0)   NULL
    );
GO
-- 2026-12-13 (code review): not again once 0153 replaced it with CK_FeedbackSteps_Key (the Admin's added forms, 'form_n', fail it).
IF OBJECT_ID(N'dbo.CK_FeedbackSteps_StepKey', N'C') IS NULL AND OBJECT_ID(N'dbo.CK_FeedbackSteps_Key', N'C') IS NULL
    ALTER TABLE dbo.FeedbackSteps WITH CHECK ADD CONSTRAINT CK_FeedbackSteps_StepKey
        CHECK (StepKey IN ('assessment', 'certificate', 'milestone', 'surveillance', 'incentive'));
GO
-- The standard wording; the Admin's edits are never overwritten by a re-run.
MERGE dbo.FeedbackSteps AS t
USING (VALUES
    ('assessment',   N'How satisfied are you with your assessment?',
        N'Assessor was well prepared' + NCHAR(10) + N'Clear explanation of the findings' + NCHAR(10) + N'Assessment was on time' + NCHAR(10) + N'Professional behaviour' + NCHAR(10) + N'Delays or rescheduling' + NCHAR(10) + N'Findings were not explained', 1),
    ('certificate',  N'How satisfied are you with the certification process?',
        N'Simple and quick process' + NCHAR(10) + N'Helpful updates and mails' + NCHAR(10) + N'Fair decision' + NCHAR(10) + N'Took too long' + NCHAR(10) + N'Unclear next steps', 2),
    ('milestone',    N'How satisfied are you with this handholding milestone?',
        N'Consultant understood our needs' + NCHAR(10) + N'Practical improvements' + NCHAR(10) + N'Visits were on time' + NCHAR(10) + N'Useful training' + NCHAR(10) + N'Too little time on site' + NCHAR(10) + N'Advice was not practical', 3),
    ('surveillance', N'How satisfied are you with your surveillance?',
        N'Well organised' + NCHAR(10) + N'Professional behaviour' + NCHAR(10) + N'Clear findings' + NCHAR(10) + N'Delays or rescheduling' + NCHAR(10) + N'Findings were not explained', 4),
    ('incentive',    N'How satisfied are you with the incentive process?',
        N'Simple application' + NCHAR(10) + N'Quick verification' + NCHAR(10) + N'Payment received on time' + NCHAR(10) + N'Too many documents asked' + NCHAR(10) + N'Payment took too long', 5)
) AS s (StepKey, Question, Reasons, SortOrder)
ON t.StepKey = s.StepKey
WHEN NOT MATCHED THEN INSERT (StepKey, Enabled, Question, Reasons, SortOrder) VALUES (s.StepKey, 1, s.Question, s.Reasons, s.SortOrder);
GO
IF OBJECT_ID(N'dbo.FeedbackDue', N'U') IS NULL
    CREATE TABLE dbo.FeedbackDue (
        Id           int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_FeedbackDue PRIMARY KEY,
        ZedId        varchar(50)  NOT NULL,
        StepKey      varchar(30)  NOT NULL,
        SourceSystem varchar(20)  NOT NULL,
        SourceId     int          NOT NULL,
        Level        varchar(50)  NULL,
        Milestone    int          NULL,
        SchemeCode   varchar(40)  NULL,
        Topic        nvarchar(200) NULL,
        EventOn      datetime     NULL,
        CreatedOn    datetime2(0) NOT NULL CONSTRAINT DF_FeedbackDue_CreatedOn DEFAULT (SYSUTCDATETIME()),
        MailedOn     datetime2(0) NULL,
        Status       varchar(12)  NOT NULL CONSTRAINT DF_FeedbackDue_Status DEFAULT ('Pending'),
        ClosedOn     datetime2(0) NULL
    );
GO
IF OBJECT_ID(N'dbo.CK_FeedbackDue_Status', N'C') IS NULL
    ALTER TABLE dbo.FeedbackDue WITH CHECK ADD CONSTRAINT CK_FeedbackDue_Status CHECK (Status IN ('Pending', 'Answered', 'Skipped'));
GO
IF OBJECT_ID(N'dbo.CK_FeedbackDue_SourceSystem', N'C') IS NULL
    ALTER TABLE dbo.FeedbackDue WITH CHECK ADD CONSTRAINT CK_FeedbackDue_SourceSystem CHECK (SourceSystem IN ('Main', 'Consultancy', 'Surveillance'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackDue') AND name = N'UX_FeedbackDue_Source')
    CREATE UNIQUE INDEX UX_FeedbackDue_Source ON dbo.FeedbackDue (StepKey, SourceSystem, SourceId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackDue') AND name = N'IX_FeedbackDue_ZedId')
    CREATE INDEX IX_FeedbackDue_ZedId ON dbo.FeedbackDue (ZedId, Status);
GO
IF OBJECT_ID(N'dbo.FeedbackResponses', N'U') IS NULL
    CREATE TABLE dbo.FeedbackResponses (
        Id         int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_FeedbackResponses PRIMARY KEY,
        DueId      int            NOT NULL CONSTRAINT FK_FeedbackResponses_Due REFERENCES dbo.FeedbackDue (Id),
        Stars      tinyint        NOT NULL,
        Reasons    nvarchar(2000) NULL,
        Comment    nvarchar(1000) NULL,
        Channel    varchar(10)    NOT NULL,
        AnsweredOn datetime2(0)   NOT NULL CONSTRAINT DF_FeedbackResponses_AnsweredOn DEFAULT (SYSUTCDATETIME())
    );
GO
IF OBJECT_ID(N'dbo.CK_FeedbackResponses_Stars', N'C') IS NULL
    ALTER TABLE dbo.FeedbackResponses WITH CHECK ADD CONSTRAINT CK_FeedbackResponses_Stars CHECK (Stars BETWEEN 1 AND 5);
GO
IF OBJECT_ID(N'dbo.CK_FeedbackResponses_Channel', N'C') IS NULL
    ALTER TABLE dbo.FeedbackResponses WITH CHECK ADD CONSTRAINT CK_FeedbackResponses_Channel CHECK (Channel IN ('Web', 'App', 'Email'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackResponses') AND name = N'UX_FeedbackResponses_Due')
    CREATE UNIQUE INDEX UX_FeedbackResponses_Due ON dbo.FeedbackResponses (DueId);
GO
IF OBJECT_ID(N'dbo.FeedbackSubjects', N'U') IS NULL
    CREATE TABLE dbo.FeedbackSubjects (
        Id            int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_FeedbackSubjects PRIMARY KEY,
        DueId         int           NOT NULL CONSTRAINT FK_FeedbackSubjects_Due REFERENCES dbo.FeedbackDue (Id),
        SubjectKind   varchar(30)   NOT NULL,
        SubjectSystem varchar(20)   NOT NULL,
        UserId        varchar(50)   NOT NULL,
        UserName      nvarchar(200) NULL
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackSubjects') AND name = N'IX_FeedbackSubjects_Due')
    CREATE INDEX IX_FeedbackSubjects_Due ON dbo.FeedbackSubjects (DueId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackSubjects') AND name = N'IX_FeedbackSubjects_User')
    CREATE INDEX IX_FeedbackSubjects_User ON dbo.FeedbackSubjects (SubjectSystem, UserId);
GO
IF OBJECT_ID(N'dbo.FeedbackCategories', N'U') IS NULL
    CREATE TABLE dbo.FeedbackCategories (
        Id        int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_FeedbackCategories PRIMARY KEY,
        Category  varchar(20)   NOT NULL,
        Name      nvarchar(100) NOT NULL,
        Enabled   bit           NOT NULL CONSTRAINT DF_FeedbackCategories_Enabled DEFAULT (1),
        SortOrder int           NOT NULL CONSTRAINT DF_FeedbackCategories_SortOrder DEFAULT (0),
        UpdatedBy varchar(50)   NULL,
        UpdatedOn datetime2(0)  NULL
    );
GO
IF OBJECT_ID(N'dbo.CK_FeedbackCategories_Category', N'C') IS NULL
    ALTER TABLE dbo.FeedbackCategories WITH CHECK ADD CONSTRAINT CK_FeedbackCategories_Category CHECK (Category IN ('Feedback', 'Suggestion', 'Complaint'));
GO
-- The standard sub-categories, only into an empty list (the Admin's list is never changed by a re-run).
IF NOT EXISTS (SELECT 1 FROM dbo.FeedbackCategories)
    INSERT INTO dbo.FeedbackCategories (Category, Name, Enabled, SortOrder) VALUES
        ('Feedback',   N'Portal or app experience', 1, 1),
        ('Feedback',   N'Assessment or certification', 1, 2),
        ('Feedback',   N'Handholding', 1, 3),
        ('Feedback',   N'Other', 1, 9),
        ('Suggestion', N'New feature', 1, 1),
        ('Suggestion', N'Process improvement', 1, 2),
        ('Suggestion', N'Other', 1, 9),
        ('Complaint',  N'Assessment agency or assessor', 1, 1),
        ('Complaint',  N'Consultant', 1, 2),
        ('Complaint',  N'Payment or refund', 1, 3),
        ('Complaint',  N'Incentive', 1, 4),
        ('Complaint',  N'Technical problem', 1, 5),
        ('Complaint',  N'Other', 1, 9);
GO
IF OBJECT_ID(N'dbo.FeedbackTickets', N'U') IS NULL
    CREATE TABLE dbo.FeedbackTickets (
        Id               int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_FeedbackTickets PRIMARY KEY,
        TicketNo         varchar(20)    NULL,
        ZedId            varchar(50)    NOT NULL,
        Category         varchar(20)    NOT NULL,
        CategoryId       int            NULL,
        Subject          nvarchar(200)  NOT NULL,
        Message          nvarchar(4000) NOT NULL,
        AttachmentName   varchar(100)   NULL,
        Channel          varchar(10)    NOT NULL,
        Status           varchar(12)    NOT NULL CONSTRAINT DF_FeedbackTickets_Status DEFAULT ('Open'),
        OwnerUserId      varchar(50)    NULL,
        OpenedOn         datetime2(0)   NOT NULL CONSTRAINT DF_FeedbackTickets_OpenedOn DEFAULT (SYSUTCDATETIME()),
        AssignedOn       datetime2(0)   NULL,
        FirstReplyOn     datetime2(0)   NULL,
        ResolvedOn       datetime2(0)   NULL,
        UpdatedOn        datetime2(0)   NULL,
        ReceivedMailedOn datetime2(0)   NULL
    );
GO
IF OBJECT_ID(N'dbo.CK_FeedbackTickets_Status', N'C') IS NULL
    ALTER TABLE dbo.FeedbackTickets WITH CHECK ADD CONSTRAINT CK_FeedbackTickets_Status CHECK (Status IN ('Open', 'InProgress', 'Resolved'));
GO
IF OBJECT_ID(N'dbo.CK_FeedbackTickets_Category', N'C') IS NULL
    ALTER TABLE dbo.FeedbackTickets WITH CHECK ADD CONSTRAINT CK_FeedbackTickets_Category CHECK (Category IN ('Feedback', 'Suggestion', 'Complaint'));
GO
IF OBJECT_ID(N'dbo.CK_FeedbackTickets_Channel', N'C') IS NULL
    ALTER TABLE dbo.FeedbackTickets WITH CHECK ADD CONSTRAINT CK_FeedbackTickets_Channel CHECK (Channel IN ('Web', 'App'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackTickets') AND name = N'IX_FeedbackTickets_ZedId')
    CREATE INDEX IX_FeedbackTickets_ZedId ON dbo.FeedbackTickets (ZedId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackTickets') AND name = N'UX_FeedbackTickets_TicketNo')
    CREATE UNIQUE INDEX UX_FeedbackTickets_TicketNo ON dbo.FeedbackTickets (TicketNo) WHERE TicketNo IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.FeedbackTicketReplies', N'U') IS NULL
    CREATE TABLE dbo.FeedbackTicketReplies (
        Id          int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_FeedbackTicketReplies PRIMARY KEY,
        TicketId    int            NOT NULL CONSTRAINT FK_FeedbackTicketReplies_Ticket REFERENCES dbo.FeedbackTickets (Id),
        Reply       nvarchar(4000) NOT NULL,
        RepliedBy   varchar(50)    NOT NULL,
        RepliedOn   datetime2(0)   NOT NULL CONSTRAINT DF_FeedbackTicketReplies_RepliedOn DEFAULT (SYSUTCDATETIME()),
        StatusAfter varchar(12)    NOT NULL
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackTicketReplies') AND name = N'IX_FeedbackTicketReplies_Ticket')
    CREATE INDEX IX_FeedbackTicketReplies_Ticket ON dbo.FeedbackTicketReplies (TicketId);
GO
-- The day the module started: no feedback is asked for steps that happened before it (set once).
IF OBJECT_ID(N'dbo.V4Settings', N'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.V4Settings WHERE SettingKey = 'Feedback.StartedOn')
    INSERT INTO dbo.V4Settings (SettingKey, SettingValue, UpdatedBy) VALUES ('Feedback.StartedOn', CONVERT(varchar(19), GETDATE(), 120), 'migration 0128');
GO
PRINT CONCAT(DB_NAME(), N': 0128 feedback tables are in place.');
GO
