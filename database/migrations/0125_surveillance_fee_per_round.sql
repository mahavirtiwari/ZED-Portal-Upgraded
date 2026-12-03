-- Run on ZED_SURVEILLANCE (after 0112). Safe to re-run: the column and the constraint are added once, an edited procedure
-- (it has /*V4_0125*/) is left alone. Every procedure edit is one transaction (all or nothing).
--
-- 2026-12-03 (the product owner, Admin -> Master -> Payments, Surveillance portal: "At present there is 2 surveillance in
-- the system and cost can vary for each surveillance. Please make provision for the same in admin to configure"): the
-- surveillance fee can differ by surveillance round (1st, 2nd, ... as many as a level's schedule has).
--
-- 1. dbo.AssessmentFee (the legacy table the payment procedures read; no side table) gets one column:
--      SurveillanceNo  int  the surveillance round the row is charged for; NULL = every round (all rows of today)
--    The fee page (AssessmentFeesController, ?round=) shows the fees "for every round" (NULL) and, per round, a level's own
--    fees: "Set Separate Fee" copies the level's rows of the enterprise type (every subsidy category, with and without the
--    joining reward, in the fee set shown) with the round's number, which the Admin then changes. A new fee set copies the
--    column with the others (FeeSets.CopySql copies every column). Until the Admin sets a separate fee nothing changes.
-- 2. The procedures that choose a unit's surveillance fee row charge the round being paid for:
--      SP_MSME_GET_PAYMENT_DETAILS (main's SP_SURVEILLANCE_MSME_GET_PAYMENT_DETAILS calls it: web and app payment)
--      SP_APPLY_BRONZE_SURVEILLANCE_FROM_BACKEND (the Rs. 0 Bronze row), when it exists.
--    The round is the one open for the unit's level on main's certification record (MsmeCertifications.EnableSurveillance1,
--    set to 1, 2, ... by the surveillance schedule when a round opens; the legacy payment procedures read the same column
--    to tell the second surveillance); none open: 1. For the unit's enterprise type and level, the rows of that round are
--    charged when the fee set in force has any, else the rows for every round (SurveillanceNo NULL), as before. The
--    Rejected re-payment ('REJECTED' rows) follows the same rule.
--    The procedures that read a row by its Id (gateway, zero-payment, basic details: PaymentRefId) are not changed.
--    The edits are made on the live text by exact replacement (helper below, as 0112): a text that differs from the reviewed
--    one stops the script and changes nothing.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZED_SURVEILLANCE')
    THROW 50125, '0125 runs on ZED_SURVEILLANCE only.', 1;
GO
IF COL_LENGTH('dbo.AssessmentFee', 'EffectiveFrom') IS NULL
    THROW 50126, '0125: run 0112 first (dbo.AssessmentFee.EffectiveFrom is missing).', 1;
GO
IF COL_LENGTH('dbo.AssessmentFee', 'SurveillanceNo') IS NULL ALTER TABLE dbo.AssessmentFee ADD SurveillanceNo int NULL;
GO
IF OBJECT_ID(N'dbo.CK_AssessmentFee_SurveillanceNo', N'C') IS NULL
    ALTER TABLE dbo.AssessmentFee WITH CHECK ADD CONSTRAINT CK_AssessmentFee_SurveillanceNo
        CHECK (SurveillanceNo IS NULL OR SurveillanceNo BETWEEN 1 AND 20);
GO
-- ---------------------------------------------------------------------------------------------------------
-- Helper (temporary, dropped at the end; as 0112). #V4_EDIT_MODULE edits one procedure of this database in place: it reads
-- the live definition, applies the replacements listed for it in #V4_EDITS (each Find must occur exactly Expect times, at
-- least once when Expect is NULL), turns CREATE into ALTER (permissions are kept) and runs it with the module's own
-- ANSI_NULLS / QUOTED_IDENTIFIER. A definition that already contains @Marker is left alone. Any difference raises an error.
-- ---------------------------------------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_MODULE') IS NOT NULL DROP PROCEDURE #V4_EDIT_MODULE;
GO
CREATE PROCEDURE #V4_EDIT_MODULE
    @Object nvarchar(300),
    @Marker nvarchar(400),
    @Optional bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object), @msg nvarchar(2048);
    IF @id IS NULL OR OBJECT_DEFINITION(@id) IS NULL
    BEGIN
        IF @Optional = 1 BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': not in this database, skipped.'); RETURN; END;
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50127, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        IF (@expect IS NULL AND @count = 0) OR (@expect >= 0 AND @count <> @expect)
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ',
                ISNULL(CAST(@expect AS nvarchar(10)), N'at least 1'), N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50128, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;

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
        THROW 50129, @msg, 1;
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
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the module was not altered as expected.');
        THROW 50130, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO
-- ---------------------------------------------------------------------------------------------------------
-- The round and the rows charged, worked out once after the unit's subsidy category (the line 0041 wrote in both
-- procedures; the original ";" or line end closes the last statement):
--   @V4Round             the round open on main's certification record of the level (none: 1)
--   @V4FeeRound          @V4Round when the fee set in force has rows of that round for the unit's type and level, else 0
--   @V4RejectedFeeRound  the same for the 'REJECTED' rows of the level
-- Each fee row selection then takes ISNULL(SurveillanceNo, 0) = that value.
-- ---------------------------------------------------------------------------------------------------------
DECLARE @anchor nvarchar(200) = N'SET @SpecialCategory = dbo.FN_V4_SUBSIDY_CATEGORY(@ZedId, @EnterpriseTypee, @Certification, NULL)';
DECLARE @inForce nvarchar(200) = N'CAST(GETDATE() AS date) BETWEEN ISNULL(R.EffectiveFrom, ''19000101'') AND ISNULL(R.EffectiveTo, ''99991231'')';
DECLARE @rounds nvarchar(max) = @anchor + N';
	-- V4 0125 /*V4_0125*/: the surveillance round paid for (main''s record of the level; none open: 1) and whether the fee set in force
	-- has fees of that round for the unit''s type and level (else the fees for every round, SurveillanceNo NULL, as before).
	DECLARE @V4Round int = ISNULL((SELECT TOP (1) NULLIF(C.EnableSurveillance1, 0) FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications C
		WHERE C.ZedId = @ZedId AND C.Certification = @Certification
		ORDER BY CASE WHEN ISNULL(C.EnableSurveillance1, 0) > 0 THEN 0 ELSE 1 END, C.Id DESC), 1);
	DECLARE @V4FeeRound int = CASE WHEN EXISTS (SELECT 1 FROM dbo.AssessmentFee R WHERE ' + @inForce + N'
			AND R.EnterpriseTypee = @EnterpriseTypee AND R.Certification = @Certification AND R.SurveillanceNo = @V4Round) THEN @V4Round ELSE 0 END,
		@V4RejectedFeeRound int = CASE WHEN EXISTS (SELECT 1 FROM dbo.AssessmentFee R WHERE ' + @inForce + N'
			AND R.EnterpriseTypee = ''REJECTED'' AND R.Certification = @Certification AND R.SurveillanceNo = @V4Round) THEN @V4Round ELSE 0 END';

-- SP_MSME_GET_PAYMENT_DETAILS: two 'REJECTED' selections, two of the unit's type (and the same text in the commented-out
-- old block, which takes the condition too and stays commented out).
INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_GET_PAYMENT_DETAILS', 1, @anchor, @rounds, 1),
(N'dbo.SP_MSME_GET_PAYMENT_DETAILS', 2,
 N'EnterpriseTypee=''REJECTED'' AND Certification=@Certification AND ',
 N'EnterpriseTypee=''REJECTED'' AND Certification=@Certification AND ISNULL(SurveillanceNo, 0) = @V4RejectedFeeRound AND ',
 2),
(N'dbo.SP_MSME_GET_PAYMENT_DETAILS', 3,
 N'EnterpriseTypee=@EnterpriseTypee AND Certification=@Certification AND ',
 N'EnterpriseTypee=@EnterpriseTypee AND Certification=@Certification AND ISNULL(SurveillanceNo, 0) = @V4FeeRound AND ',
 NULL);

-- SP_APPLY_BRONZE_SURVEILLANCE_FROM_BACKEND: the Rs. 0 row of the round (TOP 1 without an order took any row before).
INSERT INTO #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_APPLY_BRONZE_SURVEILLANCE_FROM_BACKEND', 1, @anchor, @rounds, 1),
(N'dbo.SP_APPLY_BRONZE_SURVEILLANCE_FROM_BACKEND', 2,
 N'EnterpriseTypee = ''REJECTED'' AND Certification = @Certification AND ',
 N'EnterpriseTypee = ''REJECTED'' AND Certification = @Certification AND ISNULL(SurveillanceNo, 0) = @V4RejectedFeeRound AND ',
 1),
(N'dbo.SP_APPLY_BRONZE_SURVEILLANCE_FROM_BACKEND', 3,
 N'EnterpriseTypee = @EnterpriseTypee AND Certification = @Certification AND ',
 N'EnterpriseTypee = @EnterpriseTypee AND Certification = @Certification AND ISNULL(SurveillanceNo, 0) = @V4FeeRound AND ',
 1);
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
EXEC #V4_EDIT_MODULE @Object = N'dbo.SP_MSME_GET_PAYMENT_DETAILS', @Marker = N'/*V4_0125*/';
EXEC #V4_EDIT_MODULE @Object = N'dbo.SP_APPLY_BRONZE_SURVEILLANCE_FROM_BACKEND', @Marker = N'/*V4_0125*/', @Optional = 1;
COMMIT;
GO
DROP PROCEDURE #V4_EDIT_MODULE;
DROP TABLE #V4_EDITS;
GO
