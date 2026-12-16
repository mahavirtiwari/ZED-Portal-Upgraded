-- V4 0189 (2026-12-16, the user: "Go ahead" to S1-S5, the surveillance database's gaps against the live database of the old
-- portal). Runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE. Safe to re-run: an edited procedure is left as it is.
--   S1 (ZED_SURVEILLANCE) a surveillance result sets the financial flag of 0184 too (main did the same in 0186):
--      SP_MONITORING_DA_FINAL_SUBMIT / _RA_FINAL_SUBMIT: passing gives IsEligibleForFinancial back with the benefits;
--      SP_MONITORING_REJECT_FINAL_SUBMIT: a rejection clears IsEligibleForFinancial, and IsEligibleForBenefits stays while the
--      unit's handholding runs (ZEDCS_V2_LIVE.dbo.fn_IsHandholdingInProgress, 0184).
--   S2 (ZED_SURVEILLANCE) the TAN of a failed transaction that has one can be corrected (as 0186 main, 0187 consultancy):
--      SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO gets @TanNumber; the old TAN goes to the new
--      ManualUpdatePaymentDetails.OldTanNumber.
--   S3 (all three) the ERP receipt of a manually updated payment (NEFT ...) sends the payment mode and UTR the staff entered
--      (PgType, TrackingId), not the empty gateway response: SP_API_FINANCE_GET_RECEIPT_DETAILS of each database (main's
--      SP_API_FINANCE_SURVEILLANCE_ / _CONSULTANCY_GET_RECEIPT_DETAILS call the copies of the other two). Old manual values
--      'Internet Banking' / 'UPI' are sent as the ERP's 'Net Banking' / 'Unified Payments'.
--   S4 (ZED_SURVEILLANCE) "List Of ZED Rejected MSME": a [Rejection Type] column, without or with assessment (live; Bronze
--      rejected at status 1-2, every other level at 1, 2, 8 or 9 is "without").
--   S5 (ZED_SURVEILLANCE) "List of ZED Payment Received": a [TA/DA Invoice No] column (live).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_CONSULTANT' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50189, '0189 runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE.', 1;
GO
IF DB_NAME() LIKE N'%ZED_SURVEILLANCE' AND COL_LENGTH('dbo.ManualUpdatePaymentDetails', 'OldTanNumber') IS NULL
    ALTER TABLE dbo.ManualUpdatePaymentDetails ADD OldTanNumber varchar(50) NULL;
GO

IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400)
AS
-- Expect -1: optional (the first version's text or the original's, whichever this database has); at least one change is required.
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50180, @msg, 1;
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
        IF @expect <> -1 AND @count <> @expect
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ', @expect,
                N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50181, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50184, @msg, 1;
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
        THROW 50182, @msg, 1;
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
        THROW 50183, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_API_FINANCE_GET_RECEIPT_DETAILS', 1,
 N'AS TDS_Deducted,
		  SUBSTRING(',
 N'AS TDS_Deducted,
		  CASE WHEN T.IsManuallyUpdated = 1 AND T.PgType IS NOT NULL   -- V4 0189 ERP: a manual update sends the mode entered (live)
		  THEN CASE T.PgType WHEN ''Internet Banking'' THEN ''Net Banking'' WHEN ''UPI'' THEN ''Unified Payments'' ELSE T.PgType END
		  ELSE SUBSTRING(',
 1),
(N'dbo.SP_API_FINANCE_GET_RECEIPT_DETAILS', 2,
 N'AS  Payment_Mode,',
 N'END AS Payment_Mode,',
 1),
(N'dbo.SP_API_FINANCE_GET_RECEIPT_DETAILS', 3,
 N'Payment_Date,
		SUBSTRING(',
 N'Payment_Date,
		CASE WHEN T.IsManuallyUpdated = 1 AND T.TrackingId IS NOT NULL THEN T.TrackingId   -- V4 0189 ERP: and the UTR entered
		ELSE SUBSTRING(',
 1),
(N'dbo.SP_API_FINANCE_GET_RECEIPT_DETAILS', 4,
 N') AS UTR_No,',
 N') END AS UTR_No,',
 1);
IF DB_NAME() LIKE N'%ZED_SURVEILLANCE'
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MONITORING_DA_FINAL_SUBMIT', 1,
 N'UPDATE B SET IsEligibleForBenefits=1  from',
 N'UPDATE B SET IsEligibleForBenefits=1, IsEligibleForFinancial=1 /* V4 0189 financial: both come back with the certificate (live) */ from',
 1),
(N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', 1,
 N'UPDATE B SET IsEligibleForBenefits=1  from',
 N'UPDATE B SET IsEligibleForBenefits=1, IsEligibleForFinancial=1 /* V4 0189 financial: both come back with the certificate (live) */ from',
 1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', 1,
 N'SET IsEligibleForBenefits = 0 WHERE ZedId = @ZedId AND IsEligibleForBenefits = 1;',
 N'SET IsEligibleForFinancial = 0,
					IsEligibleForBenefits = CASE WHEN ZEDCS_V2_LIVE.dbo.fn_IsHandholdingInProgress(ZedId) = 1 THEN 1 ELSE 0 END
				WHERE ZedId = @ZedId AND (IsEligibleForBenefits = 1 OR IsEligibleForFinancial = 1);   -- V4 0189 financial: benefits stay while handholding runs (live)',
 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 1,
 N'@GstNumber varchar(50) = NULL',
 N'@GstNumber varchar(50) = NULL,
	@TanNumber varchar(50) = NULL   -- V4 0189 TAN: corrected only where the transaction had one (live)',
 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 2,
 N'UPDATE PaymentGatewayTransactions',
 N'DECLARE @OldTanNumber varchar(50) = NULL;
		SELECT @OldTanNumber = TanNumber
		FROM PaymentGatewayTransactions
		WHERE ZedId = @ZedId AND TransactionId = @TransactionId AND Certification = @Certification;
		SET @TanNumber = NULLIF(UPPER(LTRIM(RTRIM(@TanNumber))), '''');
		IF NULLIF(LTRIM(RTRIM(@OldTanNumber)), '''') IS NULL SET @TanNumber = NULL;

		UPDATE PaymentGatewayTransactions',
 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 3,
 N'Gstin=ISNULL(Gstin,@GstNumber)',
 N'Gstin=ISNULL(Gstin,@GstNumber),
			TanNumber = ISNULL(@TanNumber, TanNumber)',
 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 4,
 N'TdsPercentage,IsGstinManualUpdated,PaymentRemarks)',
 N'TdsPercentage,IsGstinManualUpdated,PaymentRemarks,OldTanNumber)',
 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 5,
 N'@IsGstinManualUpdated,@PaymentRemarks FROM PaymentGatewayTransactions',
 N'@IsGstinManualUpdated,@PaymentRemarks,CASE WHEN @TanNumber IS NOT NULL AND @TanNumber <> ISNULL(@OldTanNumber, '''') THEN @OldTanNumber END FROM PaymentGatewayTransactions',
 1),
(N'dbo.SP_DYNAMIC_REPORT_LIST_OF_REJECTED_MSME', 1,
 N'end as IsAutoReject, M.CreatedDate as RegistrationDate,',
 N'end as IsAutoReject,
		CASE WHEN P.PreviousCertificationStatus IS NULL THEN NULL   /* V4 0189 report: rejected without or with assessment (live) */
			WHEN P.Certification = ''Bronze'' AND P.PreviousCertificationStatus IN (1, 2) THEN ''Case Rejected Without Assessment''
			WHEN P.Certification <> ''Bronze'' AND P.PreviousCertificationStatus IN (1, 2, 8, 9) THEN ''Case Rejected Without Assessment''
			ELSE ''Case Rejected With Assessment'' END AS [Rejection Type],
		M.CreatedDate as RegistrationDate,',
 2),
(N'dbo.SP_DYNAMIC_REPORT_LIST_OF_PAYMENT_RECEIVED', 1,
 N'        END AS SurveillanceNo',
 N'        END AS SurveillanceNo,
		P.TaDaInvoiceNo AS [TA/DA Invoice No]   -- V4 0189 report: the ERP invoice number (live)',
 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_API_FINANCE_GET_RECEIPT_DETAILS', @Marker = N'V4 0189 ERP';
GO
IF DB_NAME() LIKE N'%ZED_SURVEILLANCE'
BEGIN
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_DA_FINAL_SUBMIT', @Marker = N'V4 0189 financial';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', @Marker = N'V4 0189 financial';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', @Marker = N'V4 0189 financial';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', @Marker = N'V4 0189 TAN';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_DYNAMIC_REPORT_LIST_OF_REJECTED_MSME', @Marker = N'V4 0189 report';
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_DYNAMIC_REPORT_LIST_OF_PAYMENT_RECEIVED', @Marker = N'V4 0189 report';
END
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
