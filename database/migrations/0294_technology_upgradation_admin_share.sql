-- database\migrations\0294_technology_upgradation_admin_share.sql  (ZED_CONSULTANT first, then ZEDCS_V2_LIVE; after 0290). Safe to re-run.
--
-- 2026-12-29 (the user, rule 5: "if I have set 75% throughout it will be only 75%, no additional benefit"): the consultant-recommended
-- Technology Upgradation paid the subsidy percentage of the handholding's milestone 3 payment (with its additional 10% for the special
-- categories), at most a fixed Rs 3,00,000. It is now the share and the maximum the Admin set in the scheme's Grading, as on the direct route:
--   1. ZED_CONSULTANT.dbo.FinancialAssistance.SharePercent / MaxAmount (as main's, 0105): written when the unit submits. NULL on an
--      application submitted before: it keeps the share it was submitted with (the milestone 3 percentage, at most Rs 3,00,000).
--   2. The procedures that work out the eligible amount (at submit, at the quality check, at the final submit) and the details read them.
--   3. The three Technology Upgradation reports show the application's own share.
-- Pattern edit as 0289: the text must be found as reviewed, else nothing is changed; the marker is the comment "V4 0294".
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZED_CONSULTANT', N'ZEDCS_V2_LIVE')
    THROW 50294, '0294 runs on ZED_CONSULTANT and ZEDCS_V2_LIVE.', 1;
GO
IF DB_NAME() = N'ZED_CONSULTANT' AND COL_LENGTH(N'dbo.FinancialAssistance', N'SharePercent') IS NULL
    ALTER TABLE dbo.FinancialAssistance ADD SharePercent decimal(5, 2) NULL;
IF DB_NAME() = N'ZED_CONSULTANT' AND COL_LENGTH(N'dbo.FinancialAssistance', N'MaxAmount') IS NULL
    ALTER TABLE dbo.FinancialAssistance ADD MaxAmount decimal(14, 2) NULL;
GO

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

IF DB_NAME() = N'ZEDCS_V2_LIVE'
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_APP_MSME_INSERT_TECHNOLOGY_UPGRADATION', 1, N'SET @SubsidyAmount = @TotalAmountPaid*(@SubsidyPercentage/100)',
 N'/* V4 0294: the share and maximum the application was submitted with (the Admin''s); none on an earlier application: as before */
	DECLARE @V4MaxAmount DECIMAL(18,2) = 300000;
	SELECT TOP (1) @SubsidyPercentage = ISNULL(SharePercent, @SubsidyPercentage), @V4MaxAmount = ISNULL(MaxAmount, 300000)
	FROM ZED_CONSULTANT.dbo.FinancialAssistance WHERE ZedId=@ZedId AND CertificationType=@CertificationType AND CertId=@CertId AND FinancialAssistanceId=@FinancialAssistanceId;

	SET @SubsidyAmount = @TotalAmountPaid*(@SubsidyPercentage/100)', 1),
(N'dbo.SP_APP_MSME_INSERT_TECHNOLOGY_UPGRADATION', 2, N'CASE WHEN @SubsidyAmount>300000 THEN 300000 ELSE', N'CASE WHEN @SubsidyAmount>@V4MaxAmount THEN @V4MaxAmount ELSE', 1);
ELSE
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_FINANCIAL_ASSISTANCE_UPDATE_TECHNOLOGY_DATA', 1, N'SET @SubsidyAmount = @TotalAmountPaid*(@SubsidyPercentage/100)',
 N'/* V4 0294: the share and maximum the application was submitted with (the Admin''s); none on an earlier application: as before */
	DECLARE @V4MaxAmount DECIMAL(18,2) = 300000;
	SELECT TOP (1) @SubsidyPercentage = ISNULL(SharePercent, @SubsidyPercentage), @V4MaxAmount = ISNULL(MaxAmount, 300000)
	FROM ZED_CONSULTANT.dbo.FinancialAssistance WHERE ZedId=@ZedId AND CertificationType=@CertificationType AND FinancialAssistanceId=@FinancialAssistanceId AND TechUpgradeStatus != 7;

	SET @SubsidyAmount = @TotalAmountPaid*(@SubsidyPercentage/100)', 1),
(N'dbo.SP_FINANCIAL_ASSISTANCE_UPDATE_TECHNOLOGY_DATA', 2, N'CASE WHEN @SubsidyAmount>300000 THEN 300000 ELSE', N'CASE WHEN @SubsidyAmount>@V4MaxAmount THEN @V4MaxAmount ELSE', 1),
(N'dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT', 1, N'SET @SubsidyAmount = @TotalAmountPaid*(@SubsidyPercentage/100)',
 N'/* V4 0294: the share and maximum the application was submitted with (the Admin''s); none on an earlier application: as before */
	DECLARE @V4MaxAmount DECIMAL(18,2) = 300000;
	SELECT TOP (1) @SubsidyPercentage = ISNULL(SharePercent, @SubsidyPercentage), @V4MaxAmount = ISNULL(MaxAmount, 300000)
	FROM ZED_CONSULTANT.dbo.FinancialAssistance WHERE ZedId=@ZedId AND CertificationType=@CertificationType AND Id=@Id;

	SET @SubsidyAmount = @TotalAmountPaid*(@SubsidyPercentage/100)', 1),
(N'dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT', 2, N'CASE WHEN @SubsidyAmount>300000 THEN 300000 ELSE', N'CASE WHEN @SubsidyAmount>@V4MaxAmount THEN @V4MaxAmount ELSE', 1),
(N'dbo.SP_FINANCIAL_ASSISTANCE_GET_DETAILS', 1, N'SubsidyPercentage EligibleSubsidyPer, 300000 MaxEligibleSubsidy',
 N'ISNULL(R.SharePercent, P.SubsidyPercentage) EligibleSubsidyPer, ISNULL(R.MaxAmount, 300000) MaxEligibleSubsidy /* V4 0294 */', 3),
(N'dbo.SP_DYNAMIC_REPORT_LIST_OF_APPROVED_TRANSACTIONS', 1, N'P.SubsidyPercentage,', N'ISNULL(F.SharePercent, P.SubsidyPercentage) AS SubsidyPercentage, /* V4 0294 */', 2),
(N'dbo.SP_DYNAMIC_REPORT_LIST_OF_NEW_TRANSACTIONS', 1, N'P.SubsidyPercentage,', N'ISNULL(F.SharePercent, P.SubsidyPercentage) AS SubsidyPercentage, /* V4 0294 */', 2),
(N'dbo.SP_DYNAMIC_REPORT_LIST_TECH_UPGRADE_STATUSES', 1, N'SubsidyPercentage,', N'ISNULL(F.SharePercent, P.SubsidyPercentage) AS SubsidyPercentage, /* V4 0294 */', 1);
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_INSERT_TECHNOLOGY_UPGRADATION', @Marker = N'V4 0294';
ELSE
BEGIN
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_FINANCIAL_ASSISTANCE_UPDATE_TECHNOLOGY_DATA', @Marker = N'V4 0294';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT', @Marker = N'V4 0294';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_FINANCIAL_ASSISTANCE_GET_DETAILS', @Marker = N'V4 0294';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_DYNAMIC_REPORT_LIST_OF_APPROVED_TRANSACTIONS', @Marker = N'V4 0294', @Optional = 1;
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_DYNAMIC_REPORT_LIST_OF_NEW_TRANSACTIONS', @Marker = N'V4 0294', @Optional = 1;
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_DYNAMIC_REPORT_LIST_TECH_UPGRADE_STATUSES', @Marker = N'V4 0294', @Optional = 1;
END
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
