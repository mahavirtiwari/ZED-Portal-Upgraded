-- database\migrations\0195_rejected_unit_full_fee.sql  (ZEDCS_V2_LIVE only; after 0041, 0046, 0112). Safe to re-run.
--
-- 2026-12-17 (the user: "Rejected unit can apply again ... no subsidy ... pay in full as per the amount set in admin ... complete
-- entire process again"): a rejected unit re-applying for a level whose subsidy it already used is charged the level's "Rejected"
-- fee rows (AssessmentFee.EnterpriseTypee 'REJECTED'). When the Admin had set none in force, SP_MSME_GET_PAYMENT_DETAILS returned
-- no row and the unit was stuck at "Fee details are not available for this certification." Now, without a Rejected row in force,
-- the unit is charged the level's full fee for its own enterprise type: fee + GST, 0% subsidy, no joining reward, no state subsidy.
-- A Rejected row, when set, still wins.
--   1. dbo.V4_FEE_ROWS: the AssessmentFee rows, and for each enterprise-type row without a joining reward its full-fee twin
--      (Id = minus the row's Id; the share 100% as the Admin's Rejected rows: SubsidyPer = SubsidyAmount = the fee, GST 18%,
--      contribution = Total, TDS 2% / 10% of the fee; FeeCalculator in AssessmentFeesController).
--   2. SP_MSME_GET_PAYMENT_DETAILS: the rejected branch without a Rejected row offers the full-fee twin of the unit's own row
--      (its subsidy category's, else General's), and no joining reward row.
--   2b. (2026-12-17, renewal) The same for a recertification (renewal) of a level with neither a Recertification nor a Rejected
--      fee in force (it was stuck at the same message): the full fee of the unit's own enterprise type. A second pass (marker
--      "V4 0195 renewal"), so a database that has the first edit gets it too.
--   3. The procedures that read the charged row back by PaymentRefId read the view, so the checkout amount, the gateway
--      response and the payment record (MsmePaymentInfo: 0% subsidy, the full fee) follow the twin: SP_MSME_PAYMENT_BASIC_DETAILS,
--      SP_MSME_PAYMENT_GATEWAY_DETAILS, SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS(_WITH_INFO), SP_MSME_ZERO_PAYMENT_DETAILS.
-- Pattern edits of the live definitions (each text must be found as reviewed, else nothing is changed); the marker "V4 0195".
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50195, '0195 runs on ZEDCS_V2_LIVE.', 1;
GO

CREATE OR ALTER VIEW dbo.V4_FEE_ROWS
AS
/* V4 0195: the Admin's fee rows, and the full fee (0% subsidy) of each enterprise-type row, Id = -Id, for a rejected unit. */
SELECT Id, EnterpriseTypee, Certification, AssessmentFee, Gst, Total, Coupon, AssessmentFeeAfterCoupon, GstAfterCoupon, TotalAfterCoupon,
       SubsidyPer, SubsidyAmount, GstAfterSubsidy, ApplicantContributionAfterSubsidy, Tds15, Tds75, NetPaybleTds15, NetPaybleTds75,
       IsActive, SpecialCategory, SubsidyPercentage, SubsidyOff, SubsidyOffReason, SubsidyOffBy, SubsidyOffOn, EffectiveFrom, EffectiveTo
FROM dbo.AssessmentFee
UNION ALL
SELECT -Id, EnterpriseTypee, Certification, AssessmentFee, Gst, Total, CAST(NULL AS decimal(10, 2)), CAST(NULL AS decimal(10, 2)),
       CAST(NULL AS decimal(10, 2)), CAST(NULL AS decimal(10, 2)),
       AssessmentFee, AssessmentFee, Gst, Total,
       CAST(ROUND(AssessmentFee * 0.02, 2) AS decimal(10, 2)), CAST(ROUND(AssessmentFee * 0.10, 2) AS decimal(10, 2)),
       CAST(Total - ROUND(AssessmentFee * 0.02, 2) AS decimal(10, 2)), CAST(Total - ROUND(AssessmentFee * 0.10, 2) AS decimal(10, 2)),
       IsActive, SpecialCategory, CAST(0 AS decimal(10, 2)), SubsidyOff, SubsidyOffReason, SubsidyOffBy, SubsidyOffOn, EffectiveFrom, EffectiveTo
FROM dbo.AssessmentFee
WHERE Coupon IS NULL AND Id > 0 AND ISNULL(EnterpriseTypee, '') NOT IN ('REJECTED', 'RECERTIFICATION');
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
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': nothing to edit here, left as it is.');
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

-- One line each (the definitions' line breaks are not part of any text found).
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
-- 2. Rejected, subsidy used, no Rejected row in force: the full fee of the unit's own row; no joining reward row.
(N'dbo.SP_MSME_GET_PAYMENT_DETAILS', 1,
 N'ELSE IF (select count(*) from MsmeCertifications where ZedId like CONCAT(@ZedId,''[_]D%'') and Certification=@Certification)>0 AND @SubsidyUsed=1',
 N'ELSE IF (select count(*) from MsmeCertifications where ZedId like CONCAT(@ZedId,''[_]D%'') and Certification=@Certification)>0 AND @SubsidyUsed=1
		AND NOT EXISTS (SELECT 1 FROM AssessmentFee WHERE CAST(GETDATE() AS date) BETWEEN ISNULL(EffectiveFrom, ''19000101'') AND ISNULL(EffectiveTo, ''99991231'') AND EnterpriseTypee = ''REJECTED'' AND Certification = @Certification AND Coupon IS NULL)
	BEGIN
		/* V4 0195: no Rejected fee in force: the level''s full fee for the unit''s own enterprise type (0% subsidy, no joining reward). */
		SELECT TOP (0) *, ''No'' IsEligibleStateSubsidy, @PanNo UdyamPanNo, 0 Subsidy, ''(0%)'' SubsidyLabel FROM dbo.V4_FEE_ROWS;
		SELECT TOP (1) *, ''No'' IsEligibleStateSubsidy, @PanNo UdyamPanNo, 0 Subsidy, ''(0%)'' SubsidyLabel FROM dbo.V4_FEE_ROWS
		WHERE Id < 0 AND CAST(GETDATE() AS date) BETWEEN ISNULL(EffectiveFrom, ''19000101'') AND ISNULL(EffectiveTo, ''99991231'')
			AND EnterpriseTypee = @EnterpriseTypee AND Certification = @Certification
		ORDER BY CASE WHEN SpecialCategory = @SpecialCategory THEN 0 WHEN SpecialCategory = 0 THEN 1 ELSE 2 END, Id DESC;
	END
	ELSE IF (select count(*) from MsmeCertifications where ZedId like CONCAT(@ZedId,''[_]D%'') and Certification=@Certification)>0 AND @SubsidyUsed=1', 1),
-- 3. The charged row read back by PaymentRefId: the view (the Admin's rows unchanged, the full-fee twins by their negative Id).
(N'dbo.SP_MSME_PAYMENT_BASIC_DETAILS', 1,
 N'from AssessmentFee where Id=@PaymentRefId',
 N'from dbo.V4_FEE_ROWS /* V4 0195 */ where Id=@PaymentRefId', 2),
(N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS', 1,
 N'FROM AssessmentFee F, PaymentGatewayTransactions P',
 N'FROM dbo.V4_FEE_ROWS /* V4 0195 */ F, PaymentGatewayTransactions P', 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', 1,
 N'FROM AssessmentFee F, PaymentGatewayTransactions P',
 N'FROM dbo.V4_FEE_ROWS /* V4 0195 */ F, PaymentGatewayTransactions P', 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 1,
 N'FROM AssessmentFee F, PaymentGatewayTransactions P',
 N'FROM dbo.V4_FEE_ROWS /* V4 0195 */ F, PaymentGatewayTransactions P', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 1,
 N'FROM AssessmentFee ',
 N'FROM dbo.V4_FEE_ROWS /* V4 0195 */ ', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_GET_PAYMENT_DETAILS', @Marker = N'V4 0195';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_PAYMENT_BASIC_DETAILS', @Marker = N'V4 0195';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4 0195';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4 0195', @Optional = 1;
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', @Marker = N'V4 0195', @Optional = 1;
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', @Marker = N'V4 0195';
GO

-- 2b. Renewal (recertification), no Recertification and no Rejected fee in force: the full fee of the unit's own row.
DELETE #V4_EDITS;
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_GET_PAYMENT_DETAILS', 1,
 N'ELSE IF (@IsRecertification = 1 AND @Certification=@RecertificationLevel)',
 N'ELSE IF (@IsRecertification = 1 AND @Certification=@RecertificationLevel) AND NOT EXISTS (SELECT 1 FROM AssessmentFee WHERE CAST(GETDATE() AS date) BETWEEN ISNULL(EffectiveFrom, ''19000101'') AND ISNULL(EffectiveTo, ''99991231'') AND EnterpriseTypee IN (''RECERTIFICATION'', ''REJECTED'') AND Certification = @Certification AND Coupon IS NULL)
	BEGIN
		/* V4 0195 renewal: no Recertification or Rejected fee in force: the level''s full fee for the unit''s own enterprise type (0% subsidy, no joining reward). */
		SELECT TOP (0) *, ''No'' IsEligibleStateSubsidy, @PanNo UdyamPanNo, 0 Subsidy, ''(0%)'' SubsidyLabel FROM dbo.V4_FEE_ROWS;
		SELECT TOP (1) *, ''No'' IsEligibleStateSubsidy, @PanNo UdyamPanNo, 0 Subsidy, ''(0%)'' SubsidyLabel FROM dbo.V4_FEE_ROWS
		WHERE Id < 0 AND CAST(GETDATE() AS date) BETWEEN ISNULL(EffectiveFrom, ''19000101'') AND ISNULL(EffectiveTo, ''99991231'')
			AND EnterpriseTypee = @EnterpriseTypee AND Certification = @Certification
		ORDER BY CASE WHEN SpecialCategory = @SpecialCategory THEN 0 WHEN SpecialCategory = 0 THEN 1 ELSE 2 END, Id DESC;
	END
	ELSE IF (@IsRecertification = 1 AND @Certification=@RecertificationLevel)', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_GET_PAYMENT_DETAILS', @Marker = N'V4 0195 renewal';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
