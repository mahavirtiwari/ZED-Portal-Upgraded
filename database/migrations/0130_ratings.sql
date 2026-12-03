-- V4 0130 (2026-12-03, the product owner approved the Ratings module). Runs on ZEDCS_V2_LIVE (after 0116, 0117 and 0128); the
-- surveillance part is 0130_ratings_surveillance.sql (ZED_SURVEILLANCE, after this file). Additive and safe to re-run: every object
-- has a guard or is CREATE OR ALTER, and the pattern edit (the Bronze allotment) is skipped once its marker V4_0130 is there.
--
-- Who is rated, each month, a score out of 5: operation admins, assessment agencies (main and surveillance), consultant organisations,
-- incentive agencies, assessors, consultants and incentive verification officers. The score mixes three sources with the weights the
-- Admin sets per entity type (Admin -> Ratings): the MSME feedback of the Feedback module (0128), the performance the portal measures
-- (TAT adherence, NC rounds, rejections, send backs, ZED quality observations, complaints) and the supervisor's own 1-5 rating. The
-- main portal works the figures out (a provisional current month, refreshed through the day and by the Admin's "Recalculate this
-- month"); Zed.Jobs runs SP_V4_RATINGS_FREEZE on the 1st of each month, which freezes the months before the current one.
--
-- New records (plain dbo tables, ZEDCS_V2_LIVE only):
--   dbo.RatingWeights            per entity type: the weights of feedback / performance / supervisor (0-100 each)
--   dbo.RatingMeasures           per entity type and measure: on/off and its weight within "performance"
--   dbo.RatingScores             per month and entity: overall, each source, the measures (JSON), provisional or frozen
--   dbo.RatingSupervisorScores   per month and entity: the supervisor's 1-5 stars and comment, who rated and when
-- New nullable columns on dbo.FeedbackTickets (0128): AboutKind / AboutSystem / AboutUserId (the entity a complaint is about, set by
-- the Admin), AboutSetBy / AboutSetOn.
-- Settings (dbo.V4Settings, none written here: absent = off): Ratings.Allot.assessment / .surveillance / .handholding / .incentive,
-- each 'off', 'skip:<x.xx>' or 'weighted' (Admin -> Ratings -> Allotment use).
--
-- Ratings in the round robin (off = exactly as before): FN_V4_RATING_SKIP says whether an agency's turn is skipped for a case
-- ('skip:x': its last frozen rating is below x; 'weighted': it takes part in about rating/5 of its turns, a fixed draw per case).
-- When every candidate would be skipped, nobody is. A skip is written in AgencyAllotmentHistory.Descrip of the allotment.
--   main:         SP_V4_AUTO_ALLOT_AGENCY and SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD (0116's text, CREATE OR ALTER, with the
--                 rated pass), SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN (Bronze, legacy: a pattern edit after 0116's)
--   surveillance: SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED (0102's choice with the rated pass; its note also in SESSION_CONTEXT
--                 V4RatingNote), SP_V4_SURVEILLANCE_NEXT_AGENCY (now that procedure's caller, same parameters),
--                 SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN (0102's, with the note), and the history row of the three payment procedures
--                 (0102's INSERT text gains the note; 0102's own marker, the EXEC line, is left as it is).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50130, '0130_ratings runs on ZEDCS_V2_LIVE.', 1;
IF OBJECT_ID(N'dbo.FeedbackTickets', N'U') IS NULL OR OBJECT_ID(N'dbo.FN_V4_AGENCY_ELIGIBLE') IS NULL
    THROW 50130, 'Run 0116 and 0128 first.', 1;
GO

-- ---------------------------------------------------------------------------------------------------------
-- The pattern-edit helper of 0086 / 0116 (temporary, dropped at the end): each text must be found as reviewed, else nothing changes.
-- ---------------------------------------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400),
    @Optional bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        IF @Optional = 1 BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': not in this database, skipped.'); RETURN; END;
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50040, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id), @before nvarchar(max);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    SET @before = @def;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        -- Expect -1 (2026-11-28): optional, for text an optional fix script adds (database\fixes, not run by the deploy).
        IF ISNULL(@expect, 0) <> -1 AND ((@expect IS NULL AND @count = 0) OR (@expect IS NOT NULL AND @count <> @expect))
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ',
                ISNULL(CAST(@expect AS nvarchar(10)), N'at least 1'), N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50041, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = @before
    BEGIN
        -- Only optional replacements, none found: the procedure has nothing this migration changes.
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': nothing to edit here (its optional text is not in this database), left as it is.');
        RETURN;
    END

    -- CREATE -> ALTER: the first word outside comments.
    DECLARE @i int = 1, @j int, @len int = LEN(@def + N'x') - 1;
    WHILE @i <= @len
    BEGIN
        IF SUBSTRING(@def, @i, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @i += 1;
        ELSE IF SUBSTRING(@def, @i, 2) = N'--'
        BEGIN
            SET @j = CHARINDEX(NCHAR(10), @def, @i);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 1 END;
        END
        ELSE IF SUBSTRING(@def, @i, 2) = N'/*'
        BEGIN
            SET @j = CHARINDEX(N'*/', @def, @i + 2);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 2 END;
        END
        ELSE BREAK;
    END
    IF UPPER(SUBSTRING(@def, @i, 6)) <> N'CREATE'
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the definition does not start with CREATE.');
        THROW 50042, @msg, 1;
    END
    SET @def = STUFF(@def, @i, 6, N'ALTER');
    -- typed as CREATE OR ALTER: ALTER OR ALTER -> ALTER
    SET @j = @i + 5;
    WHILE SUBSTRING(@def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
    IF UPPER(SUBSTRING(@def, @j, 3)) IN (N'OR ', N'OR' + NCHAR(9), N'OR' + NCHAR(10), N'OR' + NCHAR(13))
    BEGIN
        DECLARE @k int = CHARINDEX(N'ALTER', @def, @j);
        SET @def = STUFF(@def, @j, @k + 5 - @j, N'');
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsAnsiNullsOn') = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsQuotedIdentOn') = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @def;
    IF CHARINDEX(@Marker, OBJECT_DEFINITION(@id)) = 0
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the procedure was not altered as expected.');
        THROW 50043, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO


GO
IF OBJECT_ID(N'dbo.RatingWeights', N'U') IS NULL
    CREATE TABLE dbo.RatingWeights (
        EntityType        varchar(30)  NOT NULL CONSTRAINT PK_RatingWeights PRIMARY KEY,
        FeedbackWeight    int          NOT NULL,
        PerformanceWeight int          NOT NULL,
        SupervisorWeight  int          NOT NULL,
        UpdatedBy         varchar(50)  NULL,
        UpdatedOn         datetime2(0) NULL
    );
GO
IF OBJECT_ID(N'dbo.CK_RatingWeights_Range', N'C') IS NULL
    ALTER TABLE dbo.RatingWeights WITH CHECK ADD CONSTRAINT CK_RatingWeights_Range
        CHECK (FeedbackWeight BETWEEN 0 AND 100 AND PerformanceWeight BETWEEN 0 AND 100 AND SupervisorWeight BETWEEN 0 AND 100);
GO
-- The standard weights; the Admin's edits are never overwritten by a re-run. Operation admins have no MSME feedback.
MERGE dbo.RatingWeights AS t
USING (VALUES
    ('AssessmentAgency', 40, 40, 20), ('Assessor', 40, 40, 20), ('ConsultantOrganisation', 40, 40, 20), ('Consultant', 40, 40, 20),
    ('IncentiveAgency', 40, 40, 20), ('VerificationOfficer', 40, 40, 20), ('OperationAdmin', 0, 60, 40)
) AS s (EntityType, FeedbackWeight, PerformanceWeight, SupervisorWeight)
ON t.EntityType = s.EntityType
WHEN NOT MATCHED THEN INSERT (EntityType, FeedbackWeight, PerformanceWeight, SupervisorWeight) VALUES (s.EntityType, s.FeedbackWeight, s.PerformanceWeight, s.SupervisorWeight);
GO
IF OBJECT_ID(N'dbo.RatingMeasures', N'U') IS NULL
    CREATE TABLE dbo.RatingMeasures (
        EntityType varchar(30)  NOT NULL,
        MeasureKey varchar(20)  NOT NULL,
        Enabled    bit          NOT NULL CONSTRAINT DF_RatingMeasures_Enabled DEFAULT (1),
        Weight     int          NOT NULL,
        UpdatedBy  varchar(50)  NULL,
        UpdatedOn  datetime2(0) NULL,
        CONSTRAINT PK_RatingMeasures PRIMARY KEY (EntityType, MeasureKey)
    );
GO
IF OBJECT_ID(N'dbo.CK_RatingMeasures_Weight', N'C') IS NULL
    ALTER TABLE dbo.RatingMeasures WITH CHECK ADD CONSTRAINT CK_RatingMeasures_Weight CHECK (Weight BETWEEN 0 AND 100);
GO
IF OBJECT_ID(N'dbo.CK_RatingMeasures_Key', N'C') IS NULL
    ALTER TABLE dbo.RatingMeasures WITH CHECK ADD CONSTRAINT CK_RatingMeasures_Key
        CHECK (MeasureKey IN ('tat', 'nc', 'rejection', 'sentback', 'quality', 'complaints'));
GO
-- The measures that apply to each type, with their standard weights within "performance" (only into missing rows).
MERGE dbo.RatingMeasures AS t
USING (VALUES
    ('AssessmentAgency', 'tat', 40), ('AssessmentAgency', 'rejection', 15), ('AssessmentAgency', 'sentback', 15), ('AssessmentAgency', 'quality', 20), ('AssessmentAgency', 'complaints', 10),
    ('Assessor', 'tat', 40), ('Assessor', 'nc', 15), ('Assessor', 'sentback', 15), ('Assessor', 'quality', 20), ('Assessor', 'complaints', 10),
    ('ConsultantOrganisation', 'tat', 40), ('ConsultantOrganisation', 'rejection', 20), ('ConsultantOrganisation', 'quality', 25), ('ConsultantOrganisation', 'complaints', 15),
    ('Consultant', 'tat', 40), ('Consultant', 'sentback', 20), ('Consultant', 'quality', 25), ('Consultant', 'complaints', 15),
    ('IncentiveAgency', 'tat', 60), ('IncentiveAgency', 'rejection', 20), ('IncentiveAgency', 'complaints', 20),
    ('VerificationOfficer', 'tat', 70), ('VerificationOfficer', 'complaints', 30),
    ('OperationAdmin', 'tat', 70), ('OperationAdmin', 'complaints', 30)
) AS s (EntityType, MeasureKey, Weight)
ON t.EntityType = s.EntityType AND t.MeasureKey = s.MeasureKey
WHEN NOT MATCHED THEN INSERT (EntityType, MeasureKey, Enabled, Weight) VALUES (s.EntityType, s.MeasureKey, 1, s.Weight);
GO
IF OBJECT_ID(N'dbo.RatingScores', N'U') IS NULL
    CREATE TABLE dbo.RatingScores (
        Id               int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_RatingScores PRIMARY KEY,
        RatingMonth      date          NOT NULL,
        EntityType       varchar(30)   NOT NULL,
        EntitySystem     varchar(20)   NOT NULL,
        EntityId         varchar(50)   NOT NULL,
        EntityName       nvarchar(200) NULL,
        SupervisorId     varchar(50)   NULL,
        StateName        nvarchar(200) NULL,
        Overall          decimal(4, 2) NULL,
        FeedbackScore    decimal(4, 2) NULL,
        FeedbackCount    int           NOT NULL CONSTRAINT DF_RatingScores_FeedbackCount DEFAULT (0),
        PerformanceScore decimal(4, 2) NULL,
        SupervisorScore  decimal(4, 2) NULL,
        Measures         nvarchar(max) NULL,
        Frozen           bit           NOT NULL CONSTRAINT DF_RatingScores_Frozen DEFAULT (0),
        ComputedOn       datetime2(0)  NOT NULL CONSTRAINT DF_RatingScores_ComputedOn DEFAULT (SYSDATETIME()),
        FrozenOn         datetime2(0)  NULL
    );
GO
IF OBJECT_ID(N'dbo.CK_RatingScores_System', N'C') IS NULL
    ALTER TABLE dbo.RatingScores WITH CHECK ADD CONSTRAINT CK_RatingScores_System CHECK (EntitySystem IN ('Main', 'Consultancy', 'Surveillance'));
GO
IF OBJECT_ID(N'dbo.CK_RatingScores_Month', N'C') IS NULL
    ALTER TABLE dbo.RatingScores WITH CHECK ADD CONSTRAINT CK_RatingScores_Month CHECK (DAY(RatingMonth) = 1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.RatingScores') AND name = N'UX_RatingScores_Entity')
    CREATE UNIQUE INDEX UX_RatingScores_Entity ON dbo.RatingScores (EntityType, EntitySystem, EntityId, RatingMonth);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.RatingScores') AND name = N'IX_RatingScores_Month')
    CREATE INDEX IX_RatingScores_Month ON dbo.RatingScores (RatingMonth, EntityType) INCLUDE (Overall, Frozen);
GO
IF OBJECT_ID(N'dbo.RatingSupervisorScores', N'U') IS NULL
    CREATE TABLE dbo.RatingSupervisorScores (
        Id           int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_RatingSupervisorScores PRIMARY KEY,
        RatingMonth  date          NOT NULL,
        EntityType   varchar(30)   NOT NULL,
        EntitySystem varchar(20)   NOT NULL,
        EntityId     varchar(50)   NOT NULL,
        Stars        tinyint       NOT NULL,
        Comment      nvarchar(500) NULL,
        RatedBy      varchar(50)   NOT NULL,
        RatedByName  nvarchar(150) NULL,
        RatedOn      datetime2(0)  NOT NULL CONSTRAINT DF_RatingSupervisorScores_RatedOn DEFAULT (SYSDATETIME())
    );
GO
IF OBJECT_ID(N'dbo.CK_RatingSupervisorScores_Stars', N'C') IS NULL
    ALTER TABLE dbo.RatingSupervisorScores WITH CHECK ADD CONSTRAINT CK_RatingSupervisorScores_Stars CHECK (Stars BETWEEN 1 AND 5);
GO
IF OBJECT_ID(N'dbo.CK_RatingSupervisorScores_Month', N'C') IS NULL
    ALTER TABLE dbo.RatingSupervisorScores WITH CHECK ADD CONSTRAINT CK_RatingSupervisorScores_Month CHECK (DAY(RatingMonth) = 1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.RatingSupervisorScores') AND name = N'UX_RatingSupervisorScores_Entity')
    CREATE UNIQUE INDEX UX_RatingSupervisorScores_Entity ON dbo.RatingSupervisorScores (EntityType, EntitySystem, EntityId, RatingMonth);
GO
-- A complaint's entity (the Admin links it on the ticket; the rated party never sees the unit).
IF COL_LENGTH('dbo.FeedbackTickets', 'AboutKind') IS NULL ALTER TABLE dbo.FeedbackTickets ADD AboutKind varchar(30) NULL;
IF COL_LENGTH('dbo.FeedbackTickets', 'AboutSystem') IS NULL ALTER TABLE dbo.FeedbackTickets ADD AboutSystem varchar(20) NULL;
IF COL_LENGTH('dbo.FeedbackTickets', 'AboutUserId') IS NULL ALTER TABLE dbo.FeedbackTickets ADD AboutUserId varchar(50) NULL;
IF COL_LENGTH('dbo.FeedbackTickets', 'AboutSetBy') IS NULL ALTER TABLE dbo.FeedbackTickets ADD AboutSetBy varchar(50) NULL;
IF COL_LENGTH('dbo.FeedbackTickets', 'AboutSetOn') IS NULL ALTER TABLE dbo.FeedbackTickets ADD AboutSetOn datetime2(0) NULL;
GO
IF OBJECT_ID(N'dbo.CK_FeedbackTickets_AboutSystem', N'C') IS NULL
    ALTER TABLE dbo.FeedbackTickets WITH CHECK ADD CONSTRAINT CK_FeedbackTickets_AboutSystem
        CHECK (AboutSystem IS NULL OR AboutSystem IN ('Main', 'Consultancy', 'Surveillance'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.FeedbackTickets') AND name = N'IX_FeedbackTickets_About')
    CREATE INDEX IX_FeedbackTickets_About ON dbo.FeedbackTickets (AboutSystem, AboutUserId) WHERE AboutUserId IS NOT NULL;
GO

-- ---------------------------------------------------------------------------------------------------------
-- Ratings in the round robin.
-- ---------------------------------------------------------------------------------------------------------
-- The entity's last frozen overall rating (null: none yet).
CREATE OR ALTER FUNCTION dbo.FN_V4_RATING_LAST (@EntityType varchar(30), @System varchar(20), @UserId varchar(50))
RETURNS decimal(4, 2)
AS
BEGIN
    RETURN (SELECT TOP (1) r.Overall FROM dbo.RatingScores r
            WHERE r.EntityType = @EntityType AND r.EntitySystem = @System AND r.EntityId = LTRIM(RTRIM(@UserId))
              AND r.Frozen = 1 AND r.Overall IS NOT NULL
            ORDER BY r.RatingMonth DESC);
END
GO
-- The Admin's choice for an allotment kind: 'off' (also when not set or not understood), 'skip' or 'weighted'.
CREATE OR ALTER FUNCTION dbo.FN_V4_RATING_MODE (@Kind varchar(20))
RETURNS varchar(10)
AS
BEGIN
    DECLARE @v nvarchar(100) = (SELECT TOP (1) LTRIM(RTRIM(CAST(SettingValue AS nvarchar(100)))) FROM dbo.V4Settings WHERE SettingKey = 'Ratings.Allot.' + @Kind);
    RETURN CASE WHEN @v LIKE N'skip:%' AND TRY_CAST(SUBSTRING(@v, 6, 10) AS decimal(4, 2)) IS NOT NULL THEN 'skip'
                WHEN @v = N'weighted' THEN 'weighted' ELSE 'off' END;
END
GO
-- 1 = the entity's turn is skipped for this case (always 0 when the kind is off or the entity has no frozen rating yet).
CREATE OR ALTER FUNCTION dbo.FN_V4_RATING_SKIP (@Kind varchar(20), @EntityType varchar(30), @System varchar(20), @UserId varchar(50), @CaseKey varchar(200))
RETURNS bit
AS
BEGIN
    DECLARE @mode varchar(10) = dbo.FN_V4_RATING_MODE(@Kind);
    IF @mode = 'off' RETURN 0;
    DECLARE @r decimal(4, 2) = dbo.FN_V4_RATING_LAST(@EntityType, @System, @UserId);
    IF @r IS NULL RETURN 0;
    IF @mode = 'skip'
    BEGIN
        DECLARE @x decimal(4, 2) = (SELECT TOP (1) TRY_CAST(SUBSTRING(LTRIM(RTRIM(CAST(SettingValue AS nvarchar(100)))), 6, 10) AS decimal(4, 2))
                                    FROM dbo.V4Settings WHERE SettingKey = 'Ratings.Allot.' + @Kind);
        RETURN CASE WHEN @r < ISNULL(@x, 0) THEN 1 ELSE 0 END;
    END
    -- weighted: a fixed draw 0-99 per case and entity; the entity takes part when the draw is below its share (rating / 5, at least 20).
    DECLARE @share int = CAST(ROUND(20.0 * CASE WHEN @r < 1 THEN 1 ELSE @r END, 0) AS int);
    DECLARE @draw int = CAST(ABS(CAST(CHECKSUM(UPPER(LTRIM(RTRIM(ISNULL(@CaseKey, '')))) + '|' + UPPER(LTRIM(RTRIM(@UserId)))) AS bigint)) % 100 AS int);
    RETURN CASE WHEN @draw >= @share THEN 1 ELSE 0 END;
END
GO
-- The history note of a skip: whose turn was skipped, its rating and the rule.
CREATE OR ALTER FUNCTION dbo.FN_V4_RATING_NOTE (@Kind varchar(20), @EntityType varchar(30), @System varchar(20), @Skipped varchar(50), @Chosen varchar(50))
RETURNS varchar(400)
AS
BEGIN
    DECLARE @mode varchar(10) = dbo.FN_V4_RATING_MODE(@Kind);
    DECLARE @r decimal(4, 2) = dbo.FN_V4_RATING_LAST(@EntityType, @System, @Skipped);
    DECLARE @v nvarchar(100) = (SELECT TOP (1) LTRIM(RTRIM(CAST(SettingValue AS nvarchar(100)))) FROM dbo.V4Settings WHERE SettingKey = 'Ratings.Allot.' + @Kind);
    RETURN LEFT(CONCAT('Ratings: the turn of ', LTRIM(RTRIM(@Skipped)), ' (rating ', ISNULL(CONVERT(varchar(10), @r), '-'), ') was skipped',
        CASE WHEN @mode = 'skip' THEN CONCAT(' (below ', SUBSTRING(@v, 6, 10), ')') ELSE ' (weighted)' END, '; allotted to ', LTRIM(RTRIM(@Chosen))), 400);
END
GO
-- Zed.Jobs, 1st of each month: the months before the current one are frozen (their last figures stay as they are).
CREATE OR ALTER PROCEDURE dbo.SP_V4_RATINGS_FREEZE
AS
BEGIN
    SET NOCOUNT ON;
    -- V4_0130
    UPDATE dbo.RatingScores SET Frozen = 1, FrozenOn = SYSDATETIME()
    WHERE Frozen = 0 AND RatingMonth < DATEFROMPARTS(YEAR(GETDATE()), MONTH(GETDATE()), 1);
    PRINT CONCAT(DB_NAME(), N': ', @@ROWCOUNT, N' rating row(s) frozen.');
END
GO
-- The automatic allotments of main: 0116's text, with the rated pass after the plain round robin (off: the plain choice, as before).
CREATE OR ALTER PROCEDURE dbo.SP_V4_AUTO_ALLOT_AGENCY
    @ZedId varchar(50),
    @CertificationType varchar(50)
AS
BEGIN
    -- V4_0065: any V4 level, with its own agency column (0063 had ZED-X's AllowZedxAssessments).
    -- V4 0116: only an eligible agency (FN_V4_AGENCY_ELIGIBLE: flow permission, states, sectors, purchase order), else the unit
    -- waits on the Master Admin's Allot page; history and mail only when the unit was really allotted.
    -- V4_0130: Admin -> Ratings -> Allotment use (assessment): an agency whose turn the rating skips is passed over, unless every
    -- candidate would be; the skip is written in the history row's Descrip.
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications
                   WHERE ZedId = @ZedId AND Certification = @CertificationType AND CertificationBodyUserId IS NULL
                     AND ISNULL(NcCount, 0) = 0 AND CertificationStatus = 2)
        RETURN;

    DECLARE @Category varchar(20) = (
        SELECT TOP 1 COALESCE(
            CASE WHEN s.SectorType IN ('Manufacturing', 'Services') THEN s.SectorType END,
            CASE WHEN NULLIF(LTRIM(m.Activity), '') IS NULL THEN NULL
                 WHEN LTRIM(m.Activity) LIKE 'Manuf%' THEN 'Manufacturing' ELSE 'Services' END)
        FROM dbo.Msme m
        LEFT JOIN dbo.Sectors s ON LTRIM(RTRIM(s.SectorCode)) = LEFT(LTRIM(m.TwoDigitActivity), 2)
        WHERE m.ZedId = @ZedId);

    DECLARE @Column sysname = CASE WHEN @CertificationType = 'ZEDX' THEN 'AllowZedxAssessments' ELSE 'Allow' + LTRIM(RTRIM(@CertificationType)) + 'Assessments' END;
    DECLARE @Allowed nvarchar(400) =
        CASE WHEN @CertificationType NOT LIKE '%[^A-Za-z0-9]%' AND COL_LENGTH('dbo.Users', @Column) IS NOT NULL
             THEN N'ISNULL(' + QUOTENAME(@Column) + N', 1) = 1' ELSE N'1 = 1' END;
    DECLARE @Sql nvarchar(max);

    DECLARE @AgencyId varchar(50) = NULL, @AllotType varchar(20) = NULL, @Note varchar(400) = NULL;
    DECLARE @OrgPartnerEmailId varchar(100) = (
        SELECT TOP 1 NULLIF(OrgPartnerEmailId, '') FROM dbo.MsmeFacilitatorEntries
        WHERE LoginVerified = 'Yes' AND ZedId = @ZedId AND Certification = @CertificationType);

    IF @OrgPartnerEmailId IS NOT NULL
    BEGIN
        SET @Sql = N'SELECT TOP 1 @a = UserId FROM dbo.Users
            WHERE RoleId = 2 AND IsActive = 1 AND LTRIM(RTRIM(OrgPartnerId)) = LTRIM(RTRIM(@o))
              AND ' + @Allowed + N'
              AND (@c IS NULL OR SectorActivity IS NULL OR SectorActivity IN (''Both'', @c))
              AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @lv) = 0;';
        EXEC sys.sp_executesql @Sql, N'@a varchar(50) OUTPUT, @o varchar(100), @c varchar(20), @lv varchar(50)',
            @a = @AgencyId OUTPUT, @o = @OrgPartnerEmailId, @c = @Category, @lv = @CertificationType;
    END
    IF @AgencyId IS NOT NULL SET @AllotType = 'Direct';

    IF @AgencyId IS NULL
    BEGIN
        DECLARE @LastId int = (
            SELECT TOP 1 u.Id FROM dbo.AgencyAllotmentHistory h JOIN dbo.Users u ON u.UserId = h.AgencyId
            WHERE h.AllotType = 'Auto' AND h.CertificationType = @CertificationType ORDER BY h.Id DESC);
        SET @Sql = N'SELECT TOP 1 @a = UserId FROM dbo.Users
            WHERE RoleId = 2 AND IsActive = 1 AND UserId NOT IN (''ZEDAA003'', ''ZEDAA0044'')
              AND ' + @Allowed + N'
              AND (@c IS NULL OR SectorActivity IS NULL OR SectorActivity IN (''Both'', @c))
              AND dbo.FN_V4_AGENCY_ELIGIBLE(UserId, @z, @lv) = 1
              AND (@r = 0 OR dbo.FN_V4_RATING_SKIP(''assessment'', ''AssessmentAgency'', ''Main'', UserId, @z + ''|'' + @lv) = 0)
              AND Id > ISNULL(@l, 0)
            ORDER BY Id;';
        EXEC sys.sp_executesql @Sql, N'@a varchar(50) OUTPUT, @c varchar(20), @l int, @z varchar(50), @lv varchar(50), @r bit',
            @a = @AgencyId OUTPUT, @c = @Category, @l = @LastId, @z = @ZedId, @lv = @CertificationType, @r = 0;
        IF @AgencyId IS NULL
            EXEC sys.sp_executesql @Sql, N'@a varchar(50) OUTPUT, @c varchar(20), @l int, @z varchar(50), @lv varchar(50), @r bit',
                @a = @AgencyId OUTPUT, @c = @Category, @l = 0, @z = @ZedId, @lv = @CertificationType, @r = 0;
        IF @AgencyId IS NOT NULL AND dbo.FN_V4_RATING_MODE('assessment') <> 'off'
        BEGIN
            DECLARE @Rated varchar(50) = NULL;
            EXEC sys.sp_executesql @Sql, N'@a varchar(50) OUTPUT, @c varchar(20), @l int, @z varchar(50), @lv varchar(50), @r bit',
                @a = @Rated OUTPUT, @c = @Category, @l = @LastId, @z = @ZedId, @lv = @CertificationType, @r = 1;
            IF @Rated IS NULL
                EXEC sys.sp_executesql @Sql, N'@a varchar(50) OUTPUT, @c varchar(20), @l int, @z varchar(50), @lv varchar(50), @r bit',
                    @a = @Rated OUTPUT, @c = @Category, @l = 0, @z = @ZedId, @lv = @CertificationType, @r = 1;
            IF @Rated IS NOT NULL AND @Rated <> @AgencyId
            BEGIN
                SET @Note = dbo.FN_V4_RATING_NOTE('assessment', 'AssessmentAgency', 'Main', @AgencyId, @Rated);
                SET @AgencyId = @Rated;
            END
        END
        IF @AgencyId IS NOT NULL SET @AllotType = 'Auto';
    END

    IF @AgencyId IS NULL RETURN;

    UPDATE dbo.MsmeCertifications SET CertificationBodyUserId = @AgencyId, AllotmentType = CASE WHEN @AllotType = 'Direct' THEN 'Direct' ELSE 'RoundRobin' END
    WHERE ZedId = @ZedId AND Certification = @CertificationType AND CertificationBodyUserId IS NULL AND ISNULL(NcCount, 0) = 0;
    IF @@ROWCOUNT = 0 RETURN;   -- V4 0116: allotted meanwhile (a second final submit): no second history row or mail
    INSERT INTO dbo.AgencyAllotmentHistory (AgencyId, ZedId, CertificationType, AllotType, Descrip, CreatedDate)
    VALUES (@AgencyId, @ZedId, @CertificationType, @AllotType, @Note, GETDATE());
    EXEC dbo.SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN @ZedId, @AgencyId;
END
GO
CREATE OR ALTER PROCEDURE [dbo].[SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD]
(
    @ZedId varchar(50) = NULL,
    @CertificationType varchar(50) = NULL
)
AS
BEGIN
    -- V4 0116: only an eligible agency (FN_V4_AGENCY_ELIGIBLE: flow permission, states, sectors, purchase order); history and
    -- mail only when the unit was really allotted.
    -- V4_0130: Admin -> Ratings -> Allotment use (assessment), as SP_V4_AUTO_ALLOT_AGENCY.
    SET NOCOUNT ON;

    DECLARE @LastId int = NULL;
    DECLARE @NextUserId varchar(50) = NULL;
    DECLARE @AgencyId varchar(100) = NULL;
    DECLARE @OrgPartnerEmailId varchar(100) = NULL;
    DECLARE @Rated varchar(50) = NULL, @Note varchar(400) = NULL;

    SELECT @OrgPartnerEmailId = OrgPartnerEmailId FROM MsmeFacilitatorEntries
    WHERE LoginVerified = 'Yes' AND ZedId = @ZedId AND Certification = @CertificationType;
    IF @OrgPartnerEmailId = '' SET @OrgPartnerEmailId = NULL;

    IF @OrgPartnerEmailId IS NOT NULL
        SELECT @AgencyId = UserId FROM Users
        WHERE RoleId = 2 AND IsActive = 1 AND LTRIM(RTRIM(OrgPartnerId)) = LTRIM(RTRIM(@OrgPartnerEmailId))
          AND ISNULL(CASE @CertificationType WHEN 'Silver' THEN AllowSilverAssessments WHEN 'Gold' THEN AllowGoldAssessments END, 1) = 1
          AND dbo.FN_V4_AGENCY_PO_STOPPED(UserId, @CertificationType) = 0;

    IF @AgencyId IS NOT NULL
    BEGIN
        UPDATE MsmeCertifications SET CertificationBodyUserId = @AgencyId, AllotmentType = 'Direct'
        WHERE ZedId = @ZedId AND Certification = @CertificationType AND CertificationBodyUserId IS NULL AND NcCount = 0;
        IF @@ROWCOUNT = 0 RETURN;
        INSERT INTO AgencyAllotmentHistory (AgencyId, ZedId, CertificationType, AllotType, CreatedDate)
        VALUES (@AgencyId, @ZedId, @CertificationType, 'Direct', GETDATE());
        EXEC [SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN] @ZedId, @AgencyId;
        RETURN;
    END

    SELECT @LastId = U.Id FROM Users U
    WHERE U.UserId = (SELECT TOP 1 AgencyId FROM AgencyAllotmentHistory WHERE AllotType = 'Auto' AND CertificationType = @CertificationType ORDER BY Id DESC);

    SELECT TOP 1 @NextUserId = UserId FROM Users
    WHERE RoleId = 2 AND DesktopVerification = 1 AND IsActive = 1 AND UserId NOT IN ('ZEDAA003', 'ZEDAA0044')
      AND ISNULL(CASE @CertificationType WHEN 'Silver' THEN AllowSilverAssessments WHEN 'Gold' THEN AllowGoldAssessments END, 1) = 1
      AND dbo.FN_V4_AGENCY_ELIGIBLE(UserId, @ZedId, @CertificationType) = 1
      AND Id > ISNULL(@LastId, 0)
    ORDER BY Id;
    IF @NextUserId IS NULL
        SELECT TOP 1 @NextUserId = UserId FROM Users
        WHERE RoleId = 2 AND DesktopVerification = 1 AND IsActive = 1 AND UserId NOT IN ('ZEDAA003', 'ZEDAA0044')
          AND ISNULL(CASE @CertificationType WHEN 'Silver' THEN AllowSilverAssessments WHEN 'Gold' THEN AllowGoldAssessments END, 1) = 1
          AND dbo.FN_V4_AGENCY_ELIGIBLE(UserId, @ZedId, @CertificationType) = 1
        ORDER BY Id;

    -- No agency allowed for the level: the unit waits on the Master Admin's Allot page.
    IF @NextUserId IS NULL RETURN;

    IF dbo.FN_V4_RATING_MODE('assessment') <> 'off'
    BEGIN
        SELECT TOP 1 @Rated = UserId FROM Users
        WHERE RoleId = 2 AND DesktopVerification = 1 AND IsActive = 1 AND UserId NOT IN ('ZEDAA003', 'ZEDAA0044')
          AND ISNULL(CASE @CertificationType WHEN 'Silver' THEN AllowSilverAssessments WHEN 'Gold' THEN AllowGoldAssessments END, 1) = 1
          AND dbo.FN_V4_AGENCY_ELIGIBLE(UserId, @ZedId, @CertificationType) = 1
          AND dbo.FN_V4_RATING_SKIP('assessment', 'AssessmentAgency', 'Main', UserId, @ZedId + '|' + @CertificationType) = 0
          AND Id > ISNULL(@LastId, 0)
        ORDER BY Id;
        IF @Rated IS NULL
            SELECT TOP 1 @Rated = UserId FROM Users
            WHERE RoleId = 2 AND DesktopVerification = 1 AND IsActive = 1 AND UserId NOT IN ('ZEDAA003', 'ZEDAA0044')
              AND ISNULL(CASE @CertificationType WHEN 'Silver' THEN AllowSilverAssessments WHEN 'Gold' THEN AllowGoldAssessments END, 1) = 1
              AND dbo.FN_V4_AGENCY_ELIGIBLE(UserId, @ZedId, @CertificationType) = 1
              AND dbo.FN_V4_RATING_SKIP('assessment', 'AssessmentAgency', 'Main', UserId, @ZedId + '|' + @CertificationType) = 0
            ORDER BY Id;
        IF @Rated IS NOT NULL AND @Rated <> @NextUserId
        BEGIN
            SET @Note = dbo.FN_V4_RATING_NOTE('assessment', 'AssessmentAgency', 'Main', @NextUserId, @Rated);
            SET @NextUserId = @Rated;
        END
    END

    UPDATE MsmeCertifications SET CertificationBodyUserId = @NextUserId, AllotmentType = 'RoundRobin'
    WHERE ZedId = @ZedId AND Certification = @CertificationType AND CertificationBodyUserId IS NULL AND NcCount = 0;
    IF @@ROWCOUNT = 0 RETURN;
    INSERT INTO AgencyAllotmentHistory (AgencyId, ZedId, CertificationType, AllotType, Descrip, CreatedDate)
    VALUES (@NextUserId, @ZedId, @CertificationType, 'Auto', @Note, GETDATE());
    EXEC [SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN] @ZedId, @NextUserId;
END
GO

-- Bronze (the legacy procedure, edited in place by 0116): the rated pass after 0116's "no eligible agency" line, and the note on the
-- history row it just wrote. The texts searched are 0116's own line and the procedure's mail call (present since the legacy export).
DECLARE @nl nvarchar(2) = NCHAR(13) + NCHAR(10);
DECLARE @rated nvarchar(max) =
    N'IF @NextUserId IS NULL RETURN;   -- V4 0116: no eligible agency: the unit waits on the Master Admin''s Allot page' + @nl +
    N'				-- V4_0130: Admin -> Ratings -> Allotment use (assessment); off: the choice above stands' + @nl +
    N'				DECLARE @V4RatingPick varchar(50) = NULL, @V4RatingNote varchar(400) = NULL;' + @nl +
    N'				IF dbo.FN_V4_RATING_MODE(''assessment'') <> ''off''' + @nl +
    N'				BEGIN' + @nl +
    N'					SELECT TOP 1 @V4RatingPick = UserId FROM Users WHERE RoleId = 2 AND AllowBronzeAssessments = 1 AND IsActive = 1 AND UserId NOT IN (''ZEDAA001'', ''ZEDAA003'', ''ZEDAA0044'')' + @nl +
    N'						AND dbo.FN_V4_AGENCY_ELIGIBLE(UserId, @ZedId, @CertificationType) = 1 AND dbo.FN_V4_RATING_SKIP(''assessment'', ''AssessmentAgency'', ''Main'', UserId, @ZedId + ''|'' + @CertificationType) = 0' + @nl +
    N'						AND Id > @LastId ORDER BY Id;' + @nl +
    N'					IF @V4RatingPick IS NULL' + @nl +
    N'						SELECT TOP 1 @V4RatingPick = UserId FROM Users WHERE RoleId = 2 AND AllowBronzeAssessments = 1 AND IsActive = 1 AND UserId NOT IN (''ZEDAA001'', ''ZEDAA003'', ''ZEDAA0044'')' + @nl +
    N'							AND dbo.FN_V4_AGENCY_ELIGIBLE(UserId, @ZedId, @CertificationType) = 1 AND dbo.FN_V4_RATING_SKIP(''assessment'', ''AssessmentAgency'', ''Main'', UserId, @ZedId + ''|'' + @CertificationType) = 0' + @nl +
    N'						ORDER BY Id;' + @nl +
    N'					IF @V4RatingPick IS NOT NULL AND @V4RatingPick <> @NextUserId' + @nl +
    N'					BEGIN' + @nl +
    N'						SET @V4RatingNote = dbo.FN_V4_RATING_NOTE(''assessment'', ''AssessmentAgency'', ''Main'', @NextUserId, @V4RatingPick);' + @nl +
    N'						SET @NextUserId = @V4RatingPick;' + @nl +
    N'					END' + @nl +
    N'				END';
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN', 1,
 N'IF @NextUserId IS NULL RETURN;   -- V4 0116: no eligible agency: the unit waits on the Master Admin''s Allot page', @rated, 1),
(N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN', 2,
 N'EXEC [SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN] @ZedId, @NextUserId',
 N'IF @V4RatingNote IS NOT NULL UPDATE AgencyAllotmentHistory SET Descrip = @V4RatingNote WHERE Id = SCOPE_IDENTITY();   -- V4_0130' + @nl +
 N'				EXEC [SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN] @ZedId, @NextUserId', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN', @Marker = N'V4_0130';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0130 ratings are in place.');
GO
