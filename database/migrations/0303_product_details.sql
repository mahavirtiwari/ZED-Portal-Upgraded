-- V4 0303 (2026-12-29, the user: "seven, 8 and 11 to 14 should be the part of product. Applicant and assessor will capture details for
-- each product"; approved design product-details-design.html). ZEDCS_V2_LIVE and ZED_SURVEILLANCE, after 0253, 0269 and 0292.
-- Safe to re-run.
--
--   dbo.MsmeProducts, dbo.SaProducts   the customers, the monthly capacity and the monthly utilisation of each product (the unit's own
--                                      products, and those the site assessor entered). dbo.MsmeProducts has them a second time with "Sa":
--                                      the remote assessor's answers, beside SaProductPhoto and IsSaVerified. NULL = not asked / not given.
--   dbo.V4AppFormFields                "layout:productDetails" on the two Basic Information forms: the form asks the details of each
--                                      product. It goes into MsmeCertifications.PaidAppForms with the other settings when a unit pays, so
--                                      whoever paid before keeps the form with the six questions asked once, and its answers.
--                                      What the Admin had saved for the six questions is carried over to the six details, once.
--   SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT               the customers are asked of each product there (the page checks them), not of the unit.
--   SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION  (0292) a reset takes the remote assessor's details out of the case too.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE' AND DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50303, '0303 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
IF OBJECT_ID(N'dbo.MsmeProducts', N'U') IS NULL OR OBJECT_ID(N'dbo.SaProducts', N'U') IS NULL OR OBJECT_ID(N'dbo.FN_V4_PAID_APP_FORMS', N'FN') IS NULL
   OR COL_LENGTH(N'dbo.MsmeCertifications', N'PaidAppForms') IS NULL
    THROW 50303, '0303 needs dbo.MsmeProducts, dbo.SaProducts and the paid copy of 0253.', 1;
GO
IF COL_LENGTH(N'dbo.MsmeProducts', N'DomesticCustomers') IS NULL ALTER TABLE dbo.MsmeProducts ADD DomesticCustomers varchar(5000) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'InternationalCustomers') IS NULL ALTER TABLE dbo.MsmeProducts ADD InternationalCustomers varchar(5000) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'ManufacturingCapacityUnits') IS NULL ALTER TABLE dbo.MsmeProducts ADD ManufacturingCapacityUnits varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'ManufacturingCapacityValue') IS NULL ALTER TABLE dbo.MsmeProducts ADD ManufacturingCapacityValue varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'MonthlyUtilizationUnits') IS NULL ALTER TABLE dbo.MsmeProducts ADD MonthlyUtilizationUnits varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'MonthlyUtilizationValue') IS NULL ALTER TABLE dbo.MsmeProducts ADD MonthlyUtilizationValue varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'SaDomesticCustomers') IS NULL ALTER TABLE dbo.MsmeProducts ADD SaDomesticCustomers varchar(5000) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'SaInternationalCustomers') IS NULL ALTER TABLE dbo.MsmeProducts ADD SaInternationalCustomers varchar(5000) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'SaManufacturingCapacityUnits') IS NULL ALTER TABLE dbo.MsmeProducts ADD SaManufacturingCapacityUnits varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'SaManufacturingCapacityValue') IS NULL ALTER TABLE dbo.MsmeProducts ADD SaManufacturingCapacityValue varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'SaMonthlyUtilizationUnits') IS NULL ALTER TABLE dbo.MsmeProducts ADD SaMonthlyUtilizationUnits varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeProducts', N'SaMonthlyUtilizationValue') IS NULL ALTER TABLE dbo.MsmeProducts ADD SaMonthlyUtilizationValue varchar(50) NULL;
IF COL_LENGTH(N'dbo.SaProducts', N'DomesticCustomers') IS NULL ALTER TABLE dbo.SaProducts ADD DomesticCustomers varchar(5000) NULL;
IF COL_LENGTH(N'dbo.SaProducts', N'InternationalCustomers') IS NULL ALTER TABLE dbo.SaProducts ADD InternationalCustomers varchar(5000) NULL;
IF COL_LENGTH(N'dbo.SaProducts', N'ManufacturingCapacityUnits') IS NULL ALTER TABLE dbo.SaProducts ADD ManufacturingCapacityUnits varchar(50) NULL;
IF COL_LENGTH(N'dbo.SaProducts', N'ManufacturingCapacityValue') IS NULL ALTER TABLE dbo.SaProducts ADD ManufacturingCapacityValue varchar(50) NULL;
IF COL_LENGTH(N'dbo.SaProducts', N'MonthlyUtilizationUnits') IS NULL ALTER TABLE dbo.SaProducts ADD MonthlyUtilizationUnits varchar(50) NULL;
IF COL_LENGTH(N'dbo.SaProducts', N'MonthlyUtilizationValue') IS NULL ALTER TABLE dbo.SaProducts ADD MonthlyUtilizationValue varchar(50) NULL;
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
-- ---------------------------------------------------------------------------------------------------------
-- The procedures.
-- ---------------------------------------------------------------------------------------------------------
IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
BEGIN
    DELETE FROM #V4_EDITS;
    INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', 1, N'(select SaDomesticCustomers from MsmeCertifications',
     N'(select CASE WHEN PaidAppForms LIKE ''%"layout:productDetails"%'' /* V4 0303: asked of each product */ THEN ISNULL(SaDomesticCustomers, '''') ELSE SaDomesticCustomers END from MsmeCertifications', 1),
    (N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', 2, N'(select SaInternationalCustomers from MsmeCertifications',
     N'(select CASE WHEN PaidAppForms LIKE ''%"layout:productDetails"%'' THEN ISNULL(SaInternationalCustomers, '''') ELSE SaInternationalCustomers END from MsmeCertifications', 1);
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', @Marker = N'V4 0303';
END
GO
DELETE FROM #V4_EDITS;
INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION', 1, N'SaAssessorRemarks, SaUpdatedDate, ProductParentId, MsPrdCertId',
 N'SaAssessorRemarks, SaUpdatedDate, ProductParentId, MsPrdCertId,
        SaDomesticCustomers, SaInternationalCustomers, SaManufacturingCapacityUnits,
        SaManufacturingCapacityValue, SaMonthlyUtilizationUnits, SaMonthlyUtilizationValue', 2),
(N'dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION', 2, N'(SaProductPhoto IS NOT NULL OR ',
 N'(/* V4 0303 */ SaDomesticCustomers IS NOT NULL OR SaInternationalCustomers IS NOT NULL OR SaManufacturingCapacityUnits IS NOT NULL
            OR SaManufacturingCapacityValue IS NOT NULL OR SaMonthlyUtilizationUnits IS NOT NULL OR SaMonthlyUtilizationValue IS NOT NULL
            OR SaProductPhoto IS NOT NULL OR ', 1),
(N'dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION', 3, N'UPDATE dbo.MsmeProducts SET SaProductPhoto = NULL,',
 N'UPDATE dbo.MsmeProducts SET SaDomesticCustomers = NULL, SaInternationalCustomers = NULL, SaManufacturingCapacityUnits = NULL,
        SaManufacturingCapacityValue = NULL, SaMonthlyUtilizationUnits = NULL, SaMonthlyUtilizationValue = NULL,
        SaProductPhoto = NULL,', 1);
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION', @Marker = N'V4 0303';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
-- ---------------------------------------------------------------------------------------------------------
-- The forms, once and last (the marker rows say it is done). All or nothing; a unit that pays meanwhile waits for the end.
-- ---------------------------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.V4AppFormFields WHERE FieldKey = 'layout:productDetails')
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @held int, @cases int, @carried int;
    SELECT @held = COUNT(*) FROM dbo.V4AppFormFields WITH (TABLOCKX, HOLDLOCK);

    -- 1. Whoever paid before has a copy of the settings without the marker (0253 gave it; this is for a record that missed it).
    DECLARE @forms nvarchar(max) = dbo.FN_V4_PAID_APP_FORMS();
    UPDATE c SET PaidAppForms = @forms FROM dbo.MsmeCertifications c
    WHERE c.PaidAppForms IS NULL
      AND (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo p WHERE p.ZedId = c.ZedId AND p.Certification = c.Certification));
    SET @cases = @@ROWCOUNT;

    -- 2. The Admin's wording, help, required, on / off, levels, sectors, choices and order of the six questions, for the six details.
    WITH Six AS (
        SELECT f.FormKey, k.FieldKey, f.First + k.Offset AS Standard, k.Detail
        FROM (VALUES ('msme.basicInfo', 30), ('assessor.basicInfo', 10)) f(FormKey, First)
        CROSS JOIN (VALUES ('domesticCustomers', 20, 50), ('internationalCustomers', 30, 60), ('monthlyManufacturingCapacityUnits', 60, 70),
                           ('monthlyManufacturingCapacityValue', 70, 80), ('monthlyUtilizationUnits', 80, 90), ('monthlyUtilizationValue', 90, 100)) k(FieldKey, Offset, Detail)
    ), Placed AS (
        SELECT s.FormKey, s.FieldKey, s.Detail, r.Label, r.Help, r.Required, ISNULL(r.Enabled, 1) AS Enabled, r.OptionsJson, r.Levels, r.NicSectors,
               r.MaxLength, r.MinValue, r.MaxValue, r.UpdatedBy,
               40 + 10 * ROW_NUMBER() OVER (PARTITION BY s.FormKey ORDER BY ISNULL(r.SortOrder, s.Standard), s.Standard) AS Place
        FROM Six s LEFT JOIN dbo.V4AppFormFields r ON r.FormKey = s.FormKey AND r.FieldKey = s.FieldKey AND r.Custom = 0
    )
    INSERT INTO dbo.V4AppFormFields (FormKey, FieldKey, Custom, Label, Help, Required, Enabled, SortOrder, OptionsJson, Levels, NicSectors,
        MaxLength, MinValue, MaxValue, UpdatedBy)
    SELECT p.FormKey, 'productDetailsList/' + p.FieldKey, 0, p.Label, p.Help, p.Required, p.Enabled, NULLIF(p.Place, p.Detail), p.OptionsJson,
        p.Levels, p.NicSectors, p.MaxLength, p.MinValue, p.MaxValue, p.UpdatedBy
    FROM Placed p
    WHERE (p.Label IS NOT NULL OR p.Help IS NOT NULL OR p.Required IS NOT NULL OR p.Enabled = 0 OR p.Place <> p.Detail OR p.OptionsJson IS NOT NULL
           OR p.Levels IS NOT NULL OR p.NicSectors IS NOT NULL OR p.MaxLength IS NOT NULL OR p.MinValue IS NOT NULL OR p.MaxValue IS NOT NULL)
      AND NOT EXISTS (SELECT 1 FROM dbo.V4AppFormFields x WHERE x.FormKey = p.FormKey AND x.FieldKey = 'productDetailsList/' + p.FieldKey);
    SET @carried = @@ROWCOUNT;

    -- 3. From here on a unit that pays gets the form with the details of each product.
    INSERT INTO dbo.V4AppFormFields (FormKey, FieldKey, Custom, Enabled, UpdatedBy)
    VALUES ('msme.basicInfo', 'layout:productDetails', 0, 1, 'V4 0303'), ('assessor.basicInfo', 'layout:productDetails', 0, 1, 'V4 0303');
    COMMIT TRANSACTION;
    PRINT CONCAT(DB_NAME(), N': 0303 the details are asked of each product from now on (', @cases, N' paid applications got their copy, ',
        @carried, N' settings carried over).');
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH
ELSE
    PRINT CONCAT(DB_NAME(), N': 0303 the forms were changed before.');
GO
