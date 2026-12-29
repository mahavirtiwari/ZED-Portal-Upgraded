-- V4 0307 (2026-12-30, the user on rule 47, asked whether changed ESG / Social-OHS questions should apply only to units that pay after the
-- change: "Yes, please go ahead."): an application keeps the ESG checklist as the Admin had it when it was PAID, as its App Forms and site
-- tour sections already do (0253). ZEDCS_V2_LIVE and ZED_SURVEILLANCE, after 0022 and 0253. Safe to re-run.
--   MsmeCertifications.PaidEsgChecklist   the Admin's checklist at payment (dbo.V4EsgChecklist as JSON; '[]' = the standard checklist).
--                                         NULL = no copy (not paid yet): the Admin's checklist now.
--   FN_V4_PAID_ESG_CHECKLIST              the checklist as a case keeps it.
--   SP_V4_PAID_COPY                       takes it with the other copies, once per record (0253 writes the procedure; this one edits it after).
--   Once: every application already paid gets the checklist of today.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE' AND DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50307, '0307 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
IF OBJECT_ID(N'dbo.V4EsgChecklist', N'U') IS NULL OR OBJECT_ID(N'dbo.SP_V4_PAID_COPY', N'P') IS NULL
    THROW 50307, 'Run 0022 and 0253 first.', 1;
GO
IF COL_LENGTH(N'dbo.MsmeCertifications', N'PaidEsgChecklist') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD PaidEsgChecklist nvarchar(max) NULL;
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_PAID_ESG_CHECKLIST ()
RETURNS nvarchar(max)
AS
BEGIN
    -- V4 0307: the whole checklist; the case's level and sectors are applied when it is read, as for the checklist now.
    RETURN ISNULL((SELECT Revision, ChecklistJson FROM dbo.V4EsgChecklist WHERE ChecklistKey = 'esg' FOR JSON PATH), N'[]');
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
INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_V4_PAID_COPY', 1, N'PaidAppForms = ISNULL(PaidAppForms, dbo.FN_V4_PAID_APP_FORMS())',
     N'PaidAppForms = ISNULL(PaidAppForms, dbo.FN_V4_PAID_APP_FORMS()), PaidEsgChecklist = ISNULL(PaidEsgChecklist, dbo.FN_V4_PAID_ESG_CHECKLIST()) /* V4 0307 */', 1),
    (N'dbo.SP_V4_PAID_COPY', 2, N'(PaidSiteTour IS NULL OR PaidAppForms IS NULL)', N'(PaidSiteTour IS NULL OR PaidAppForms IS NULL OR PaidEsgChecklist IS NULL)', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_PAID_COPY', @Marker = N'V4 0307';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
-- Once: the applications already paid (ZEDCS_V2_LIVE: every record, made at the payment, 0204; ZED_SURVEILLANCE: with a payment), as 0253.
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE major_id = OBJECT_ID(N'dbo.MsmeCertifications') AND minor_id = 0 AND name = N'V4_0307_PaidEsgChecklist')
BEGIN
    DECLARE @esg nvarchar(max) = dbo.FN_V4_PAID_ESG_CHECKLIST(), @n int = 1, @cases int = 0;
    WHILE @n > 0
    BEGIN
        UPDATE TOP (20000) c SET PaidEsgChecklist = @esg
        FROM dbo.MsmeCertifications c
        WHERE c.PaidEsgChecklist IS NULL
          AND (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo p WHERE p.ZedId = c.ZedId AND p.Certification = c.Certification));
        SET @n = @@ROWCOUNT;
        SET @cases += @n;
    END
    EXEC sys.sp_addextendedproperty @name = N'V4_0307_PaidEsgChecklist', @value = N'Applications paid before migration 0307 got a copy of the ESG checklist then',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeCertifications';
    PRINT CONCAT(DB_NAME(), N': 0307 copied the ESG checklist into ', @cases, N' applications already paid.');
END
ELSE
    PRINT CONCAT(DB_NAME(), N': 0307 applications already paid were given their copy before.');
GO
