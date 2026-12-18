-- V4 0212 (2026-12-18, Admin review: surveillance questionnaire): a surveillance round gets the same questionnaire whatever it was
-- paid with. ZED_SURVEILLANCE only; replaces SP_V4_SURVEILLANCE_PAID of 0150 (keeps its markers V4_0093 / V4_0150). Safe to re-run.
-- Before: a zero-amount round (production has no surveillance fee rows: Bronze and Silver are free) copied main's WHOLE
-- questionnaire for the level (SP_MSME_ZERO_PAYMENT_DETAILS, or the gateway procedures' zero path), so the unit was asked
-- parameters the Admin had disabled, parameters not "Assessed again in surveillance" and parameters of other NIC sectors
-- (SP_V4_SURVEILLANCE_PAID skipped the sector for Bronze / Silver / Gold). Its MinimumParameters stayed a fixed 7.
-- Now SP_V4_SURVEILLANCE_PAID (run for every recorded surveillance payment) takes out of the round's copy, before it starts:
--   * parameters disabled on this database or on main (Sections.IsDisabled), and requirements disabled on either
--     (Requirements.IsDisabled) unless all of a parameter's are;
--   * parameters main does not mark "Assessed again in surveillance" (Sections.SurveMandatories = 'Yes'), when the level has any;
--   * parameters of other NIC sectors (Sections.NicSectors), every level;
-- and counts the parameters left for MinimumParameters; a round with no NC deadline gets 0210's (FN_V4_SURVEILLANCE_NC_CAP).
-- SP_MSME_ZERO_PAYMENT_DETAILS (Bronze auto-apply) runs it too, and is no longer stopped for every level by a paid Bronze round:
-- it checks the level's own "paid" flag.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50212, '0212_surveillance_questionnaire_rules runs on ZED_SURVEILLANCE only.', 1;
IF OBJECT_ID(N'dbo.FN_V4_SURVEILLANCE_NC_CAP') IS NULL OR COL_LENGTH('dbo.Requirements', 'IsDisabled') IS NULL
    THROW 50212, 'Run 0150 and 0210 first.', 1;
GO
CREATE OR ALTER PROCEDURE dbo.SP_V4_SURVEILLANCE_PAID
    @ZedId varchar(50),
    @Certification varchar(50)
AS
BEGIN
    -- V4_0093: every level; the disabled parameters (this database's Sections.IsDisabled) left out of a new round.
    -- V4_0150: and the disabled requirements (this database's Requirements.IsDisabled), unless all of a parameter's are.
    -- V4 0212: the same rules for every round whatever it was paid with (a zero-amount round copies the whole questionnaire):
    -- the parameters not "Assessed again in surveillance" (main Sections.SurveMandatories), main's disabled parameters and
    -- requirements, and the parameters of other NIC sectors, every level; the round's NC deadline (0210) when it has none.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Certification IS NULL OR @Certification LIKE '%[^A-Za-z0-9]%' RETURN;
    DECLARE @Legacy bit = CASE WHEN @Certification IN ('Bronze', 'Silver', 'Gold') THEN 1 ELSE 0 END;
    IF @Legacy = 0 AND NOT EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo WHERE ZedId = @ZedId AND Certification = @Certification) RETURN;

    BEGIN TRANSACTION;
    DECLARE @q nvarchar(max);
    IF @Legacy = 0 AND COL_LENGTH('dbo.Msme', 'Is' + @Certification + 'PaymentDone') IS NOT NULL
    BEGIN
        SET @q = N'UPDATE dbo.Msme SET ' + QUOTENAME('Is' + @Certification + 'PaymentDone') + N' = 1 WHERE ZedId = @z;';
        EXEC sp_executesql @q, N'@z varchar(50)', @z = @ZedId;
    END
    IF @Legacy = 0 AND COL_LENGTH('ZEDCS_V2_LIVE.dbo.Msme', 'IsSur' + @Certification + 'PaymentDone') IS NOT NULL
    BEGIN
        SET @q = N'UPDATE ZEDCS_V2_LIVE.dbo.Msme SET ' + QUOTENAME('IsSur' + @Certification + 'PaymentDone') + N' = 1 WHERE ZedId = @z;';
        EXEC sp_executesql @q, N'@z varchar(50)', @z = @ZedId;
    END

    -- The current round: the newest record of the level, while its surveillance has not started: status 1 (paid with
    -- nothing to pay: the whole questionnaire copied) or 8 (paid through the gateway: the unit's own certification
    -- answers copied, the sections marked for surveillance only, Sections.SurveMandatories).
    DECLARE @CertId int = (SELECT TOP 1 Id FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC);
    DECLARE @Nic varchar(10) = (SELECT TOP 1 LEFT(LTRIM(TwoDigitActivity), 2) FROM dbo.Msme WHERE ZedId = @ZedId);
    DECLARE @Status int = (SELECT ISNULL(CertificationStatus, 1) FROM dbo.MsmeCertifications WHERE Id = @CertId);
    IF @CertId IS NOT NULL AND @Status IN (0, 1, 8)
    BEGIN
        UPDATE S SET NcFinalClosureDt = dbo.FN_V4_SURVEILLANCE_NC_CAP(@Certification, M.CertificationStatusDate, M.EnableSurveillance1)
        FROM dbo.MsmeCertifications S
        CROSS APPLY (SELECT TOP 1 CertificationStatusDate, EnableSurveillance1 FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications
                     WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC) M
        WHERE S.Id = @CertId AND S.NcFinalClosureDt IS NULL;

        DECLARE @NotApplicable TABLE (SectionCode varchar(50) PRIMARY KEY);
        INSERT INTO @NotApplicable (SectionCode)
        SELECT DISTINCT SectionCode FROM dbo.Sections
        WHERE SectionType = @Certification AND SectionCode IS NOT NULL AND ISNULL(IsDisabled, 0) = 1;
        INSERT INTO @NotApplicable (SectionCode)
        SELECT DISTINCT s.SectionCode FROM ZEDCS_V2_LIVE.dbo.Sections s
        WHERE s.SectionType = @Certification AND s.SectionCode IS NOT NULL
          AND (ISNULL(s.IsDisabled, 0) = 1
               OR (ISNULL(s.SurveMandatories, '') <> 'Yes'
                   AND EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.Sections y WHERE y.SectionType = @Certification AND y.SurveMandatories = 'Yes')))
          AND NOT EXISTS (SELECT 1 FROM @NotApplicable n WHERE n.SectionCode = s.SectionCode);
        IF @Nic IS NOT NULL AND LEN(@Nic) = 2
            INSERT INTO @NotApplicable (SectionCode)
            SELECT DISTINCT s.SectionCode FROM ZEDCS_V2_LIVE.dbo.Sections s
            WHERE s.SectionType = @Certification AND s.SectionCode IS NOT NULL
              AND NULLIF(LTRIM(RTRIM(s.NicSectors)), '') IS NOT NULL
              AND CHARINDEX(',' + @Nic + ',', ',' + REPLACE(s.NicSectors, ' ', '') + ',') = 0
              AND NOT EXISTS (SELECT 1 FROM @NotApplicable n WHERE n.SectionCode = s.SectionCode);

        DECLARE @Removed int = 0;
        IF EXISTS (SELECT 1 FROM @NotApplicable)
        BEGIN
            DELETE e FROM dbo.MsmeEvidences e JOIN @NotApplicable n ON n.SectionCode = e.SectionCode WHERE e.ZedId = @ZedId AND e.SectionType = @Certification AND ISNULL(e.NcCount, 0) = 0;
            DELETE s FROM dbo.MsmeSubOptions s JOIN @NotApplicable n ON n.SectionCode = s.SectionCode WHERE s.ZedId = @ZedId AND s.SectionType = @Certification AND ISNULL(s.NcCount, 0) = 0;
            DELETE o FROM dbo.MsmeOptions o JOIN @NotApplicable n ON n.SectionCode = o.SectionCode WHERE o.ZedId = @ZedId AND o.SectionType = @Certification AND ISNULL(o.NcCount, 0) = 0;
            DELETE r FROM dbo.MsmeRequirements r JOIN @NotApplicable n ON n.SectionCode = r.SectionCode WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = 0;
            DELETE m FROM dbo.MsmeSections m JOIN @NotApplicable n ON n.SectionCode = m.SectionCode WHERE m.ZedId = @ZedId AND m.SectionType = @Certification AND ISNULL(m.NcCount, 0) = 0;
            SET @Removed = @@ROWCOUNT;
        END

        DECLARE @OffRequirements TABLE (SectionCode varchar(50) NOT NULL, RequirementCode varchar(50) NOT NULL, PRIMARY KEY (SectionCode, RequirementCode));
        INSERT INTO @OffRequirements (SectionCode, RequirementCode)
        SELECT DISTINCT LTRIM(RTRIM(SectionCode)), LTRIM(RTRIM(RequirementCode)) FROM dbo.Requirements
        WHERE SectionType = @Certification AND ISNULL(IsDisabled, 0) = 1 AND SectionCode IS NOT NULL AND RequirementCode IS NOT NULL;
        INSERT INTO @OffRequirements (SectionCode, RequirementCode)
        SELECT DISTINCT LTRIM(RTRIM(m.SectionCode)), LTRIM(RTRIM(m.RequirementCode)) FROM ZEDCS_V2_LIVE.dbo.Requirements m
        WHERE m.SectionType = @Certification AND m.IsDisabled = 1 AND m.SectionCode IS NOT NULL AND m.RequirementCode IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM @OffRequirements o WHERE o.SectionCode = LTRIM(RTRIM(m.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(m.RequirementCode)));
        -- A parameter keeps its requirements when all of them are off (the Admin disables the parameter instead).
        DELETE o FROM @OffRequirements o
        WHERE NOT EXISTS (SELECT 1 FROM dbo.MsmeRequirements r WHERE r.ZedId = @ZedId AND r.SectionType = @Certification
                          AND LTRIM(RTRIM(r.SectionCode)) = o.SectionCode
                          AND NOT EXISTS (SELECT 1 FROM @OffRequirements x WHERE x.SectionCode = o.SectionCode AND x.RequirementCode = LTRIM(RTRIM(r.RequirementCode))));
        IF EXISTS (SELECT 1 FROM @OffRequirements)
        BEGIN
            DELETE e FROM dbo.MsmeEvidences e JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(e.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(e.RequirementCode))
                WHERE e.ZedId = @ZedId AND e.SectionType = @Certification AND ISNULL(e.NcCount, 0) = 0;
            DELETE s FROM dbo.MsmeSubOptions s JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(s.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(s.RequirementCode))
                WHERE s.ZedId = @ZedId AND s.SectionType = @Certification AND ISNULL(s.NcCount, 0) = 0;
            DELETE p FROM dbo.MsmeOptions p JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(p.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(p.RequirementCode))
                WHERE p.ZedId = @ZedId AND p.SectionType = @Certification AND ISNULL(p.NcCount, 0) = 0;
            DELETE r FROM dbo.MsmeRequirements r JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(r.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(r.RequirementCode))
                WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = 0;
        END
        IF @Legacy = 0 OR @Removed > 0 OR @Status = 1
        BEGIN
            DECLARE @Parameters int = (SELECT COUNT(*) FROM dbo.MsmeSections WHERE ZedId = @ZedId AND SectionType = @Certification AND ISNULL(NcCount, 0) = 0);
            UPDATE dbo.MsmeCertifications SET MinimumParameters = CASE WHEN @Parameters BETWEEN 1 AND 12 THEN @Parameters ELSE 13 END WHERE Id = @CertId;
        END
    END
    COMMIT;
END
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

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 1,
 N'IF NOT EXISTS (select * from Msme where ZedId=@ZedId and IsBronzePaymentDone=1)',
 N'IF NOT EXISTS (select * from Msme where ZedId=@ZedId and 1 = CASE @Certification WHEN ''Bronze'' THEN IsBronzePaymentDone WHEN ''Silver'' THEN IsSilverPaymentDone WHEN ''Gold'' THEN IsGoldPaymentDone
        ELSE CASE WHEN EXISTS (SELECT 1 FROM MsmeCertifications c WHERE c.ZedId = @ZedId AND c.Certification = @Certification AND ISNULL(c.CertificationStatus, 1) IN (0, 1, 8)) THEN 1 ELSE 0 END END) /* V4 0212: the level''s own flag */', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 2,
 N'SELECT @ZedId,@Certification,1,7 FROM ',
 N'SELECT TOP (1) @ZedId,@Certification,1,7 FROM ', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 3,
 N'UPDATE MsmeRequirements SET OpenedFlag=1 where ZedId=@ZedId and SectionType=@Certification and NcCount=0',
 N'EXEC dbo.SP_V4_SURVEILLANCE_PAID @ZedId, @Certification; -- V4 0212: the round''s questionnaire rules, as for a paid round
			UPDATE MsmeRequirements SET OpenedFlag=1 where ZedId=@ZedId and SectionType=@Certification and NcCount=0', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', @Marker = N'V4 0212';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0212 surveillance questionnaire rules are in place.');
GO
