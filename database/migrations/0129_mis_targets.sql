-- V4 0129 (2026-12-03, the product owner approved the MIS module): goals, indicators, targets, owners, owner-entered values,
-- monthly notes and the frozen monthly snapshots of the MIS dashboard. Run on ZEDCS_V2_LIVE only. Additive and safe to re-run:
-- every table and index is created only when it is missing, and the starting list is inserted only for codes not there yet.
--
-- New records, so plain dbo tables of their own (no V4 prefix):
--   dbo.MisGoals           a goal ("Scale certification"); Code is the seed's key.
--   dbo.MisOwners          who answers for an indicator: a portal login (UserId = dbo.Users.UserId, its name kept as written)
--                          or a person without a login (name, designation, e-mail, mobile).
--   dbo.MisIndicators      an indicator under a goal: Kind 'System' (counted by the portal: Measure = the code of a measure in
--                          Zed.Core/Mis/MisMeasures.cs) or 'Owner' (the owner types the achieved number each month); Unit 'Count'
--                          or 'INR'; TargetScope 'National' or 'State'; RAG limits in percent of the target (green at or above
--                          GreenAt, amber at or above AmberAt, red below).
--   dbo.MisTargets         the target of an indicator for a financial year (FyStart 2026 = April 2026 to March 2027), national
--                          (StateCode '') or of one state (LGD code, as Msme.StateId): one 'Year' row (PeriodNo 0), and when the
--                          year is split, its 'Quarter' (1-4) or 'Month' (1-12, 1 = April) rows; without a split the year is
--                          spread evenly.
--   dbo.MisEntries         an owner-entered achieved number of a month (MonthStart = the 1st), national or of a state, with a
--                          remark and an optional proof file; EnteredBy is who typed it, OnBehalf = typed for the owner by
--                          someone with "Edit targets".
--   dbo.MisNotes           the owner's note and action of a month for an indicator (one per month; the dashboard shows the latest).
--   dbo.MisSnapshots       a month whose figures are frozen (by Zed.Jobs at month end, or the Admin's "Freeze now"); MailedOn
--                          = the monthly summary to the owners went out for it.
--   dbo.MisSnapshotValues  the frozen achieved number (and the month's target) per indicator, national (StateCode '') and per state.
-- The settings (Admin -> MIS Targets) are rows of dbo.V4Settings: 'Mis.MonthlyMail' ('1' = mail the owners after the
-- snapshot) and 'Mis.FreezeDay' (the day of the next month from which the job freezes a month; none = the 1st).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50129, '0129 runs on ZEDCS_V2_LIVE only.', 1;
GO

-- ---------------------------------------------------------------- goals
IF OBJECT_ID(N'dbo.MisGoals', N'U') IS NULL
    CREATE TABLE dbo.MisGoals
    (
        GoalId     int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisGoals PRIMARY KEY,
        Code       varchar(40)   NOT NULL CONSTRAINT UQ_MisGoals_Code UNIQUE,
        Name       nvarchar(200) NOT NULL,
        SortOrder  int           NOT NULL CONSTRAINT DF_MisGoals_SortOrder DEFAULT (0),
        IsActive   bit           NOT NULL CONSTRAINT DF_MisGoals_IsActive DEFAULT (1),
        CreatedBy  varchar(50)   NULL,
        CreatedOn  datetime2(0)  NOT NULL CONSTRAINT DF_MisGoals_CreatedOn DEFAULT (SYSDATETIME()),
        UpdatedBy  varchar(50)   NULL,
        UpdatedOn  datetime2(0)  NULL
    );
GO

-- ---------------------------------------------------------------- owners
IF OBJECT_ID(N'dbo.MisOwners', N'U') IS NULL
    CREATE TABLE dbo.MisOwners
    (
        OwnerId     int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisOwners PRIMARY KEY,
        UserId      varchar(50)   NULL,
        Name        nvarchar(150) NOT NULL,
        Designation nvarchar(150) NULL,
        Email       varchar(100)  NULL,
        MobileNo    varchar(15)   NULL,
        IsActive    bit           NOT NULL CONSTRAINT DF_MisOwners_IsActive DEFAULT (1),
        CreatedBy   varchar(50)   NULL,
        CreatedOn   datetime2(0)  NOT NULL CONSTRAINT DF_MisOwners_CreatedOn DEFAULT (SYSDATETIME()),
        UpdatedBy   varchar(50)   NULL,
        UpdatedOn   datetime2(0)  NULL,
        CONSTRAINT CK_MisOwners_Name CHECK (LEN(LTRIM(RTRIM(Name))) > 0)
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.MisOwners') AND name = N'UX_MisOwners_UserId')
    CREATE UNIQUE INDEX UX_MisOwners_UserId ON dbo.MisOwners (UserId) WHERE UserId IS NOT NULL;
GO

-- ---------------------------------------------------------------- indicators
IF OBJECT_ID(N'dbo.MisIndicators', N'U') IS NULL
    CREATE TABLE dbo.MisIndicators
    (
        IndicatorId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisIndicators PRIMARY KEY,
        GoalId      int           NOT NULL CONSTRAINT FK_MisIndicators_Goal REFERENCES dbo.MisGoals (GoalId),
        Code        varchar(40)   NOT NULL CONSTRAINT UQ_MisIndicators_Code UNIQUE,
        Name        nvarchar(200) NOT NULL,
        Kind        varchar(10)   NOT NULL,
        Measure     varchar(40)   NULL,
        Unit        varchar(10)   NOT NULL CONSTRAINT DF_MisIndicators_Unit DEFAULT ('Count'),
        TargetScope varchar(10)   NOT NULL CONSTRAINT DF_MisIndicators_TargetScope DEFAULT ('National'),
        OwnerId     int           NULL CONSTRAINT FK_MisIndicators_Owner REFERENCES dbo.MisOwners (OwnerId),
        GreenAt     decimal(6, 2) NOT NULL CONSTRAINT DF_MisIndicators_GreenAt DEFAULT (100),
        AmberAt     decimal(6, 2) NOT NULL CONSTRAINT DF_MisIndicators_AmberAt DEFAULT (80),
        SortOrder   int           NOT NULL CONSTRAINT DF_MisIndicators_SortOrder DEFAULT (0),
        IsActive    bit           NOT NULL CONSTRAINT DF_MisIndicators_IsActive DEFAULT (1),
        CreatedBy   varchar(50)   NULL,
        CreatedOn   datetime2(0)  NOT NULL CONSTRAINT DF_MisIndicators_CreatedOn DEFAULT (SYSDATETIME()),
        UpdatedBy   varchar(50)   NULL,
        UpdatedOn   datetime2(0)  NULL,
        CONSTRAINT CK_MisIndicators_Kind CHECK (Kind IN ('System', 'Owner')),
        CONSTRAINT CK_MisIndicators_Measure CHECK ((Kind = 'System' AND Measure IS NOT NULL) OR (Kind = 'Owner' AND Measure IS NULL)),
        CONSTRAINT CK_MisIndicators_Unit CHECK (Unit IN ('Count', 'INR')),
        CONSTRAINT CK_MisIndicators_TargetScope CHECK (TargetScope IN ('National', 'State')),
        CONSTRAINT CK_MisIndicators_Rag CHECK (AmberAt > 0 AND AmberAt < GreenAt AND GreenAt <= 1000)
    );
GO

-- ---------------------------------------------------------------- targets
IF OBJECT_ID(N'dbo.MisTargets', N'U') IS NULL
    CREATE TABLE dbo.MisTargets
    (
        TargetId    int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisTargets PRIMARY KEY,
        IndicatorId int            NOT NULL CONSTRAINT FK_MisTargets_Indicator REFERENCES dbo.MisIndicators (IndicatorId),
        FyStart     smallint       NOT NULL,
        StateCode   varchar(10)    NOT NULL CONSTRAINT DF_MisTargets_StateCode DEFAULT (''),
        PeriodType  varchar(10)    NOT NULL,
        PeriodNo    tinyint        NOT NULL,
        Target      decimal(18, 2) NOT NULL,
        UpdatedBy   varchar(50)    NULL,
        UpdatedOn   datetime2(0)   NOT NULL CONSTRAINT DF_MisTargets_UpdatedOn DEFAULT (SYSDATETIME()),
        CONSTRAINT UQ_MisTargets UNIQUE (IndicatorId, FyStart, StateCode, PeriodType, PeriodNo),
        CONSTRAINT CK_MisTargets_Period CHECK ((PeriodType = 'Year' AND PeriodNo = 0) OR (PeriodType = 'Quarter' AND PeriodNo BETWEEN 1 AND 4)
                                               OR (PeriodType = 'Month' AND PeriodNo BETWEEN 1 AND 12)),
        CONSTRAINT CK_MisTargets_Target CHECK (Target >= 0),
        CONSTRAINT CK_MisTargets_Fy CHECK (FyStart BETWEEN 2000 AND 2100)
    );
GO

-- ---------------------------------------------------------------- owner-entered values and notes
IF OBJECT_ID(N'dbo.MisEntries', N'U') IS NULL
    CREATE TABLE dbo.MisEntries
    (
        EntryId       int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisEntries PRIMARY KEY,
        IndicatorId   int            NOT NULL CONSTRAINT FK_MisEntries_Indicator REFERENCES dbo.MisIndicators (IndicatorId),
        MonthStart    date           NOT NULL,
        StateCode     varchar(10)    NOT NULL CONSTRAINT DF_MisEntries_StateCode DEFAULT (''),
        Achieved      decimal(18, 2) NOT NULL,
        Remark        nvarchar(1000) NULL,
        ProofPath     nvarchar(400)  NULL,
        ProofName     nvarchar(200)  NULL,
        EnteredBy     varchar(50)    NOT NULL,
        EnteredByName nvarchar(150)  NULL,
        OnBehalf      bit            NOT NULL CONSTRAINT DF_MisEntries_OnBehalf DEFAULT (0),
        EnteredOn     datetime2(0)   NOT NULL CONSTRAINT DF_MisEntries_EnteredOn DEFAULT (SYSDATETIME()),
        CONSTRAINT UQ_MisEntries UNIQUE (IndicatorId, MonthStart, StateCode),
        CONSTRAINT CK_MisEntries_Month CHECK (DAY(MonthStart) = 1),
        CONSTRAINT CK_MisEntries_Achieved CHECK (Achieved >= 0)
    );
GO
IF OBJECT_ID(N'dbo.MisNotes', N'U') IS NULL
    CREATE TABLE dbo.MisNotes
    (
        NoteId        int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisNotes PRIMARY KEY,
        IndicatorId   int            NOT NULL CONSTRAINT FK_MisNotes_Indicator REFERENCES dbo.MisIndicators (IndicatorId),
        MonthStart    date           NOT NULL,
        Note          nvarchar(2000) NOT NULL,
        Action        nvarchar(2000) NULL,
        EnteredBy     varchar(50)    NOT NULL,
        EnteredByName nvarchar(150)  NULL,
        OnBehalf      bit            NOT NULL CONSTRAINT DF_MisNotes_OnBehalf DEFAULT (0),
        EnteredOn     datetime2(0)   NOT NULL CONSTRAINT DF_MisNotes_EnteredOn DEFAULT (SYSDATETIME()),
        CONSTRAINT UQ_MisNotes UNIQUE (IndicatorId, MonthStart),
        CONSTRAINT CK_MisNotes_Month CHECK (DAY(MonthStart) = 1)
    );
GO

-- ---------------------------------------------------------------- monthly snapshots
IF OBJECT_ID(N'dbo.MisSnapshots', N'U') IS NULL
    CREATE TABLE dbo.MisSnapshots
    (
        SnapshotId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_MisSnapshots PRIMARY KEY,
        MonthStart date         NOT NULL CONSTRAINT UQ_MisSnapshots_Month UNIQUE,
        FrozenOn   datetime2(0) NOT NULL CONSTRAINT DF_MisSnapshots_FrozenOn DEFAULT (SYSDATETIME()),
        FrozenBy   varchar(50)  NOT NULL,
        MailedOn   datetime2(0) NULL,
        CONSTRAINT CK_MisSnapshots_Month CHECK (DAY(MonthStart) = 1)
    );
GO
IF OBJECT_ID(N'dbo.MisSnapshotValues', N'U') IS NULL
    CREATE TABLE dbo.MisSnapshotValues
    (
        SnapshotId  int            NOT NULL CONSTRAINT FK_MisSnapshotValues_Snapshot REFERENCES dbo.MisSnapshots (SnapshotId),
        IndicatorId int            NOT NULL CONSTRAINT FK_MisSnapshotValues_Indicator REFERENCES dbo.MisIndicators (IndicatorId),
        StateCode   varchar(10)    NOT NULL,
        Achieved    decimal(18, 2) NOT NULL,
        Target      decimal(18, 2) NULL,
        CONSTRAINT PK_MisSnapshotValues PRIMARY KEY (SnapshotId, IndicatorId, StateCode)
    );
GO

-- ---------------------------------------------------------------- the starting list (blank targets, no owner; the Admin edits it)
MERGE dbo.MisGoals AS t
USING (VALUES
    ('GROW',     N'Grow registrations and pledges', 10),
    ('CERT',     N'Scale certification',            20),
    ('HH',       N'Handholding',                    30),
    ('SURV',     N'Surveillance',                   40),
    ('INC',      N'Incentives',                     50),
    ('FIN',      N'Finance',                        60),
    ('OUTREACH', N'Outreach',                       70)
) AS s (Code, Name, SortOrder)
ON t.Code = s.Code
WHEN NOT MATCHED THEN INSERT (Code, Name, SortOrder, CreatedBy) VALUES (s.Code, s.Name, s.SortOrder, 'seed-0129');
GO
MERGE dbo.MisIndicators AS t
USING (
    SELECT g.GoalId, s.Code, s.Name, s.Kind, s.Measure, s.Unit, s.SortOrder
    FROM (VALUES
        ('GROW',     'REG',                N'MSME registrations',                           'System', 'registrations',                'Count', 10),
        ('GROW',     'PLEDGE',             N'Bronze pledges',                               'System', 'pledges',                      'Count', 20),
        ('CERT',     'CERT_BRONZE',        N'Bronze certificates issued',                   'System', 'certificates-bronze',          'Count', 10),
        ('CERT',     'CERT_SILVER',        N'Silver certificates issued',                   'System', 'certificates-silver',          'Count', 20),
        ('CERT',     'CERT_GOLD',          N'Gold certificates issued',                     'System', 'certificates-gold',            'Count', 30),
        ('CERT',     'CERT_ZEDX',          N'ZED-X certificates issued',                    'System', 'certificates-zedx',            'Count', 40),
        ('HH',       'HH_ENROL',           N'Handholding enrolments',                       'System', 'handholding-enrolments',       'Count', 10),
        ('HH',       'HH_DONE',            N'Handholding completions',                      'System', 'handholding-completions',      'Count', 20),
        ('SURV',     'SURV_DONE',          N'Surveillance assessments done',                'System', 'surveillance-done',            'Count', 10),
        ('INC',      'INC_APPS',           N'Incentive applications',                       'System', 'incentive-applications',       'Count', 10),
        ('INC',      'INC_SANCTIONED',     N'Incentives sanctioned',                        'System', 'incentives-sanctioned',        'Count', 20),
        ('INC',      'INC_SANCTIONED_INR', N'Incentives sanctioned (amount)',               'System', 'incentives-sanctioned-amount', 'INR',   30),
        ('INC',      'INC_PAID',           N'Incentives paid',                              'System', 'incentives-paid',              'Count', 40),
        ('INC',      'INC_PAID_INR',       N'Incentives paid (amount)',                     'System', 'incentives-paid-amount',       'INR',   50),
        ('FIN',      'FEES_INR',           N'Fees collected',                               'System', 'fees-collected',               'INR',   10),
        ('FIN',      'EXPENDITURE_INR',    N'Expenditure (agencies and consultant organisations)', 'System', 'expenditure',           'INR',   20),
        ('OUTREACH', 'AWARENESS_EVENTS',   N'Awareness events held',                        'Owner',  NULL,                           'Count', 10)
    ) AS s (GoalCode, Code, Name, Kind, Measure, Unit, SortOrder)
    INNER JOIN dbo.MisGoals g ON g.Code = s.GoalCode
) AS s
ON t.Code = s.Code
WHEN NOT MATCHED THEN INSERT (GoalId, Code, Name, Kind, Measure, Unit, TargetScope, SortOrder, CreatedBy)
    VALUES (s.GoalId, s.Code, s.Name, s.Kind, s.Measure, s.Unit, 'National', s.SortOrder, 'seed-0129');
GO
PRINT CONCAT(DB_NAME(), N': 0129 MIS goals, indicators, targets, owners, entries, notes and snapshots ready.');
GO
