-- V4 0141 (2026-12-05, the product owner's NDIE MIS sample, "anything can be incorporated"): the MIS module's review meetings
-- (minutes of meeting and action taken reports), its programme cards and the monthly links of the owners without a portal login.
-- Run on ZEDCS_V2_LIVE only, after 0129. Additive and safe to re-run: every table and index is created only when it is missing, and
-- the starting rows are inserted only for codes not there yet (an Admin's edits are never overwritten).
--
-- New records, so plain dbo tables of their own (no V4 prefix):
--   dbo.MisMeetings         a review meeting (date, title, attendees, notes / minutes).
--   dbo.MisActions          an action item of a meeting: agenda point, action, deadline, the Action Taken Report (ATR) and its status
--                           'Open', 'InProgress' or 'Closed' (overdue = not closed and the deadline passed; worked out, not stored).
--                           AtrBy / AtrOn = who last wrote the ATR (the owner on My Targets or the e-mail link, or an editor).
--   dbo.MisActionOwners     the owners (dbo.MisOwners) of an action item: one or more.
--   dbo.MisCards            a programme card on the dashboard: a group of indicators under a goal (the goal is its category chip),
--                           with the headline indicator the card shows first.
--   dbo.MisCardIndicators   the indicators of a card (an indicator is on one card at most).
--   dbo.MisOwnerLinks       the monthly secure link mailed to an owner without a portal login (one row per owner and month: when it
--                           was sent and until when it works; the link itself is a signed token, never stored).
-- The settings (Admin -> MIS Targets -> Monthly snapshot and mail) are rows of dbo.V4Settings: 'Mis.OwnerLinks' ('1' = mail the
-- links), 'Mis.OwnerLinkDay' (the day of the month the link of that month goes out; none = the 25th) and 'Mis.OwnerLinkDays'
-- (how many days a link works; none = 14).
--
-- The starting list: the category goals of the sample (ZED, Lean, SAMAR, Gunvatta Pathshala, Partnerships, Customer Centricity), the
-- Silver and Gold assessment pipeline indicators (counted by the portal, Zed.Core/Mis/MisMeasures.cs) and a card for each level with
-- the certificates issued as the headline.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50141, '0141 runs on ZEDCS_V2_LIVE only.', 1;
GO
IF OBJECT_ID(N'dbo.MisIndicators', N'U') IS NULL OR OBJECT_ID(N'dbo.MisOwners', N'U') IS NULL
    THROW 50141, '0141 needs 0129 (the MIS tables) first.', 1;
GO

-- ---------------------------------------------------------------- review meetings and their action items
IF OBJECT_ID(N'dbo.MisMeetings', N'U') IS NULL
    CREATE TABLE dbo.MisMeetings
    (
        MeetingId   int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisMeetings PRIMARY KEY,
        MeetingDate date           NOT NULL,
        Title       nvarchar(200)  NOT NULL,
        Attendees   nvarchar(2000) NULL,
        Notes       nvarchar(4000) NULL,
        CreatedBy   varchar(50)    NULL,
        CreatedOn   datetime2(0)   NOT NULL CONSTRAINT DF_MisMeetings_CreatedOn DEFAULT (SYSDATETIME()),
        UpdatedBy   varchar(50)    NULL,
        UpdatedOn   datetime2(0)   NULL,
        CONSTRAINT CK_MisMeetings_Title CHECK (LEN(LTRIM(RTRIM(Title))) > 0)
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.MisMeetings') AND name = N'IX_MisMeetings_Date')
    CREATE INDEX IX_MisMeetings_Date ON dbo.MisMeetings (MeetingDate);
GO
IF OBJECT_ID(N'dbo.MisActions', N'U') IS NULL
    CREATE TABLE dbo.MisActions
    (
        ActionId    int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisActions PRIMARY KEY,
        MeetingId   int            NOT NULL CONSTRAINT FK_MisActions_Meeting REFERENCES dbo.MisMeetings (MeetingId),
        SortOrder   int            NOT NULL CONSTRAINT DF_MisActions_SortOrder DEFAULT (0),
        Agenda      nvarchar(1000) NOT NULL,
        ActionText  nvarchar(2000) NOT NULL,
        Deadline    date           NULL,
        Atr         nvarchar(4000) NULL,
        Status      varchar(12)    NOT NULL CONSTRAINT DF_MisActions_Status DEFAULT ('Open'),
        ClosedOn    datetime2(0)   NULL,
        AtrBy       varchar(50)    NULL,
        AtrByName   nvarchar(150)  NULL,
        AtrOn       datetime2(0)   NULL,
        CreatedBy   varchar(50)    NULL,
        CreatedOn   datetime2(0)   NOT NULL CONSTRAINT DF_MisActions_CreatedOn DEFAULT (SYSDATETIME()),
        UpdatedBy   varchar(50)    NULL,
        UpdatedOn   datetime2(0)   NULL,
        CONSTRAINT CK_MisActions_Status CHECK (Status IN ('Open', 'InProgress', 'Closed')),
        CONSTRAINT CK_MisActions_Text CHECK (LEN(LTRIM(RTRIM(Agenda))) > 0 AND LEN(LTRIM(RTRIM(ActionText))) > 0)
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.MisActions') AND name = N'IX_MisActions_Meeting')
    CREATE INDEX IX_MisActions_Meeting ON dbo.MisActions (MeetingId);
GO
IF OBJECT_ID(N'dbo.MisActionOwners', N'U') IS NULL
    CREATE TABLE dbo.MisActionOwners
    (
        ActionId int NOT NULL CONSTRAINT FK_MisActionOwners_Action REFERENCES dbo.MisActions (ActionId),
        OwnerId  int NOT NULL CONSTRAINT FK_MisActionOwners_Owner REFERENCES dbo.MisOwners (OwnerId),
        CONSTRAINT PK_MisActionOwners PRIMARY KEY (ActionId, OwnerId)
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.MisActionOwners') AND name = N'IX_MisActionOwners_Owner')
    CREATE INDEX IX_MisActionOwners_Owner ON dbo.MisActionOwners (OwnerId);
GO

-- ---------------------------------------------------------------- programme cards
IF OBJECT_ID(N'dbo.MisCards', N'U') IS NULL
    CREATE TABLE dbo.MisCards
    (
        CardId              int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisCards PRIMARY KEY,
        GoalId              int           NOT NULL CONSTRAINT FK_MisCards_Goal REFERENCES dbo.MisGoals (GoalId),
        Code                varchar(40)   NOT NULL CONSTRAINT UQ_MisCards_Code UNIQUE,
        Name                nvarchar(200) NOT NULL,
        HeadlineIndicatorId int           NULL CONSTRAINT FK_MisCards_Headline REFERENCES dbo.MisIndicators (IndicatorId),
        SortOrder           int           NOT NULL CONSTRAINT DF_MisCards_SortOrder DEFAULT (0),
        IsActive            bit           NOT NULL CONSTRAINT DF_MisCards_IsActive DEFAULT (1),
        CreatedBy           varchar(50)   NULL,
        CreatedOn           datetime2(0)  NOT NULL CONSTRAINT DF_MisCards_CreatedOn DEFAULT (SYSDATETIME()),
        UpdatedBy           varchar(50)   NULL,
        UpdatedOn           datetime2(0)  NULL
    );
GO
IF OBJECT_ID(N'dbo.MisCardIndicators', N'U') IS NULL
    CREATE TABLE dbo.MisCardIndicators
    (
        CardId      int NOT NULL CONSTRAINT FK_MisCardIndicators_Card REFERENCES dbo.MisCards (CardId),
        IndicatorId int NOT NULL CONSTRAINT FK_MisCardIndicators_Indicator REFERENCES dbo.MisIndicators (IndicatorId),
        SortOrder   int NOT NULL CONSTRAINT DF_MisCardIndicators_SortOrder DEFAULT (0),
        CONSTRAINT PK_MisCardIndicators PRIMARY KEY (CardId, IndicatorId),
        CONSTRAINT UQ_MisCardIndicators_Indicator UNIQUE (IndicatorId)
    );
GO

-- ---------------------------------------------------------------- the owners' monthly links
IF OBJECT_ID(N'dbo.MisOwnerLinks', N'U') IS NULL
    CREATE TABLE dbo.MisOwnerLinks
    (
        LinkId     int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisOwnerLinks PRIMARY KEY,
        OwnerId    int           NOT NULL CONSTRAINT FK_MisOwnerLinks_Owner REFERENCES dbo.MisOwners (OwnerId),
        MonthStart date          NOT NULL,
        Email      varchar(100)  NOT NULL,
        SentOn     datetime2(0)  NOT NULL CONSTRAINT DF_MisOwnerLinks_SentOn DEFAULT (SYSDATETIME()),
        SentBy     varchar(50)   NOT NULL,
        ExpiresOn  datetime2(0)  NOT NULL,
        UsedOn     datetime2(0)  NULL,
        CONSTRAINT UQ_MisOwnerLinks UNIQUE (OwnerId, MonthStart),
        CONSTRAINT CK_MisOwnerLinks_Month CHECK (DAY(MonthStart) = 1)
    );
GO

-- ---------------------------------------------------------------- the starting list (the Admin edits it)
MERGE dbo.MisGoals AS t
USING (VALUES
    ('ZED',      N'ZED',                 110),
    ('LEAN',     N'Lean',                120),
    ('SAMAR',    N'SAMAR',               130),
    ('GP',       N'Gunvatta Pathshala',  140),
    ('PARTNER',  N'Partnerships',        150),
    ('CUSTOMER', N'Customer Centricity', 160)
) AS s (Code, Name, SortOrder)
ON t.Code = s.Code
WHEN NOT MATCHED BY TARGET AND NOT EXISTS (SELECT 1 FROM dbo.MisGoals g WHERE g.Name = s.Name)
    THEN INSERT (Code, Name, SortOrder, CreatedBy) VALUES (s.Code, s.Name, s.SortOrder, 'seed-0141');
GO
MERGE dbo.MisIndicators AS t
USING (
    SELECT g.GoalId, s.Code, s.Name, s.Measure, s.SortOrder
    FROM (VALUES
        ('SILVER_APPS',         N'Silver: new applications',  'applications-silver',      10),
        ('SILVER_ONSITE_SCHED', N'Silver: onsite scheduled',  'onsite-scheduled-silver',  20),
        ('SILVER_ONSITE_DONE',  N'Silver: onsite completed',  'onsite-completed-silver',  30),
        ('SILVER_NC',           N'Silver: NC raised',         'nc-raised-silver',         40),
        ('SILVER_REJECTED',     N'Silver: rejected',          'rejected-silver',          50),
        ('GOLD_APPS',           N'Gold: new applications',    'applications-gold',        60),
        ('GOLD_ONSITE_SCHED',   N'Gold: onsite scheduled',    'onsite-scheduled-gold',    70),
        ('GOLD_ONSITE_DONE',    N'Gold: onsite completed',    'onsite-completed-gold',    80),
        ('GOLD_NC',             N'Gold: NC raised',           'nc-raised-gold',           90),
        ('GOLD_REJECTED',       N'Gold: rejected',            'rejected-gold',            100)
    ) AS s (Code, Name, Measure, SortOrder)
    INNER JOIN dbo.MisGoals g ON g.Code = 'ZED'
) AS s
ON t.Code = s.Code
WHEN NOT MATCHED BY TARGET THEN INSERT (GoalId, Code, Name, Kind, Measure, Unit, TargetScope, SortOrder, CreatedBy)
    VALUES (s.GoalId, s.Code, s.Name, 'System', s.Measure, 'Count', 'National', s.SortOrder, 'seed-0141');
GO
MERGE dbo.MisCards AS t
USING (
    SELECT g.GoalId, s.Code, s.Name, h.IndicatorId AS HeadlineIndicatorId, s.SortOrder
    FROM (VALUES
        ('ZED_SILVER', N'ZED Silver Assessment', 'CERT_SILVER', 10),
        ('ZED_GOLD',   N'ZED Gold Assessment',   'CERT_GOLD',   20)
    ) AS s (Code, Name, Headline, SortOrder)
    INNER JOIN dbo.MisGoals g ON g.Code = 'ZED'
    LEFT JOIN dbo.MisIndicators h ON h.Code = s.Headline
) AS s
ON t.Code = s.Code
WHEN NOT MATCHED BY TARGET THEN INSERT (GoalId, Code, Name, HeadlineIndicatorId, SortOrder, CreatedBy)
    VALUES (s.GoalId, s.Code, s.Name, s.HeadlineIndicatorId, s.SortOrder, 'seed-0141');
GO
-- The cards' indicators once (marker: the extended property V4_0141_CardsSeeded on dbo.MisCardIndicators), so a card the Admin
-- emptied or changed later is never filled again; an indicator already on another card is left there.
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties p WHERE p.class = 1 AND p.major_id = OBJECT_ID(N'dbo.MisCardIndicators') AND p.minor_id = 0
               AND p.name = N'V4_0141_CardsSeeded')
    INSERT INTO dbo.MisCardIndicators (CardId, IndicatorId, SortOrder)
    SELECT c.CardId, i.IndicatorId, s.SortOrder
    FROM (VALUES
        ('ZED_SILVER', 'CERT_SILVER',        10), ('ZED_SILVER', 'SILVER_APPS', 20), ('ZED_SILVER', 'SILVER_ONSITE_SCHED', 30),
        ('ZED_SILVER', 'SILVER_ONSITE_DONE', 40), ('ZED_SILVER', 'SILVER_NC',   50), ('ZED_SILVER', 'SILVER_REJECTED',     60),
        ('ZED_GOLD',   'CERT_GOLD',          10), ('ZED_GOLD',   'GOLD_APPS',   20), ('ZED_GOLD',   'GOLD_ONSITE_SCHED',   30),
        ('ZED_GOLD',   'GOLD_ONSITE_DONE',   40), ('ZED_GOLD',   'GOLD_NC',     50), ('ZED_GOLD',   'GOLD_REJECTED',       60)
    ) AS s (Card, Indicator, SortOrder)
    INNER JOIN dbo.MisCards c ON c.Code = s.Card
    INNER JOIN dbo.MisIndicators i ON i.Code = s.Indicator
    WHERE NOT EXISTS (SELECT 1 FROM dbo.MisCardIndicators x WHERE x.IndicatorId = i.IndicatorId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties p WHERE p.class = 1 AND p.major_id = OBJECT_ID(N'dbo.MisCardIndicators') AND p.minor_id = 0
               AND p.name = N'V4_0141_CardsSeeded')
    EXEC sys.sp_addextendedproperty @name = N'V4_0141_CardsSeeded', @value = N'1', @level0type = N'SCHEMA', @level0name = N'dbo',
        @level1type = N'TABLE', @level1name = N'MisCardIndicators';
GO
PRINT CONCAT(DB_NAME(), N': 0141 MIS meetings, action items, programme cards and owner links ready.');
GO
