-- V4 0186 (2026-12-16, the user: "From the live database schema, In main system (certification) what validations are missing in
-- main (ZEDV4)? ... suggest how to incorporate now", then "Yes, start ... for main"; decisions: a TAN is corrected only where one
-- already existed, as on live; the suspension and expiry jobs stay off until this is in). Runs on ZEDCS_V2_LIVE after 0184. Merges
-- the old portal's rules (schema of 15-12-2026) into procedures V4 changed too: only live's lines are edited, V4's own changes stay.
-- Safe to re-run (an edited procedure is left as it is: marker "V4 0186").
--
-- 1. Financial assistance stops, benefits stay while handholding runs (live; dbo.fn_IsHandholdingInProgress, 0184). A suspended,
--    withdrawn or expired certificate sets IsEligibleForFinancial = 0, and IsEligibleForBenefits = 0 only when no handholding of
--    the unit is running (before: benefits 0 always, so a unit lost its handholding's benefits in the middle of it):
--      SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION, _WITHDRAW, SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED (live's jobs),
--      SP_V4_LEVEL_SURVEILLANCE_SCHEDULE (V4's surveillance schedule, steps 3 suspension / 4 withdrawal; 0042).
--    A new certificate gives both back (before: only benefits, and only when benefits were 0):
--      SP_MONITORING_RA_FINAL_SUBMIT (live), SP_V4_RA_FINAL_SUBMIT and SP_V4_DA_FINAL_SUBMIT (V4's, 0078).
-- 2. SP_MOVING_CERTIFIED_MSME_TO_CONSULTANCY: the old Financial Assistance option is re-opened at certification only when the
--    unit has no claim (not rejected) of that level and none in progress at any level (the user, 2026-12-16: blocked while
--    another level's claim is open).
-- 3. SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO (Payments dashboard, manual update): new @TanNumber; the TAN is
--    corrected (trimmed, upper case) only on a transaction that already had one; the TAN before is kept in
--    ManualUpdatePaymentDetails.OldTanNumber (0184). Live's @PanNumber is not taken: live does nothing with it.
-- Not taken from live: SP_CONSULTANCY_APP_MSME_STATUS's Gold handholding for a Gold-certified unit (V4 decides EnableGold in
-- HandholdingEligibility: a Gold-certified unit goes on to ZED-X).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50186, '0186 runs on ZEDCS_V2_LIVE.', 1;
GO
IF OBJECT_ID(N'dbo.fn_IsHandholdingInProgress', N'FN') IS NULL OR COL_LENGTH('dbo.MsmeBasicInformation', 'IsEligibleForFinancial') IS NULL
    OR COL_LENGTH('dbo.ManualUpdatePaymentDetails', 'OldTanNumber') IS NULL
    THROW 50186, '0186 needs 0184 (IsEligibleForFinancial, OldTanNumber, fn_IsHandholdingInProgress).', 1;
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
-- 1. stop: suspension / withdrawal / expiry
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION', 1,
 N'UPDATE MsmeBasicInformation SET IsEligibleForBenefits = 0 WHERE ZedId = @ZedId AND IsEligibleForBenefits = 1;',
 N'-- V4 0186 handholding: financial assistance stops; benefits stay while the unit''s handholding runs (live)
		UPDATE MsmeBasicInformation
		SET IsEligibleForFinancial = 0,
			IsEligibleForBenefits  = CASE WHEN dbo.fn_IsHandholdingInProgress(ZedId) = 1 THEN 1 ELSE 0 END
		WHERE ZedId = @ZedId AND (IsEligibleForBenefits = 1 OR IsEligibleForFinancial = 1);',
 1),
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_WITHDRAW', 1,
 N'UPDATE MsmeBasicInformation SET IsEligibleForBenefits = 0 WHERE ZedId = @ZedId AND IsEligibleForBenefits = 1;',
 N'-- V4 0186 handholding: financial assistance stops; benefits stay while the unit''s handholding runs (live)
		UPDATE MsmeBasicInformation
		SET IsEligibleForFinancial = 0,
			IsEligibleForBenefits  = CASE WHEN dbo.fn_IsHandholdingInProgress(ZedId) = 1 THEN 1 ELSE 0 END
		WHERE ZedId = @ZedId AND (IsEligibleForBenefits = 1 OR IsEligibleForFinancial = 1);',
 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 1,
 N'SET BI.IsEligibleForBenefits = 0',
 N'SET BI.IsEligibleForFinancial = 0,   -- V4 0186 handholding: benefits stay while the unit''s handholding runs (live)
        BI.IsEligibleForBenefits  = CASE WHEN dbo.fn_IsHandholdingInProgress(BI.ZedId) = 1 THEN 1 ELSE 0 END',
 1),
(N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', 2,
 N'WHERE BI.IsEligibleForBenefits = 1;',
 N'WHERE (BI.IsEligibleForBenefits = 1 OR BI.IsEligibleForFinancial = 1);',
 1),
(N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', 1,
 N'UPDATE dbo.MsmeBasicInformation SET IsEligibleForBenefits = 0 WHERE ZedId = @ZedId AND IsEligibleForBenefits = 1;',
 N'UPDATE dbo.MsmeBasicInformation SET IsEligibleForFinancial = 0,   -- V4 0186 handholding: benefits stay while the unit''s handholding runs
                        IsEligibleForBenefits = CASE WHEN dbo.fn_IsHandholdingInProgress(ZedId) = 1 THEN 1 ELSE 0 END
                    WHERE ZedId = @ZedId AND (IsEligibleForBenefits = 1 OR IsEligibleForFinancial = 1);',
 2),

-- 1. give back: a new certificate
(N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', 1,
 N'SET BI.IsEligibleForBenefits = 1',
 N'SET BI.IsEligibleForBenefits = 1, BI.IsEligibleForFinancial = 1   -- V4 0186 financial: both come back with the certificate (live)',
 1),
(N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', 2,
 N'AND BI.IsEligibleForBenefits = 0;',
 N'AND (BI.IsEligibleForBenefits = 0 OR BI.IsEligibleForFinancial = 0);',
 1),
(N'dbo.SP_V4_RA_FINAL_SUBMIT', 1,
 N'SET BI.IsEligibleForBenefits = 1',
 N'SET BI.IsEligibleForBenefits = 1, BI.IsEligibleForFinancial = 1   -- V4 0186 financial: both come back with the certificate',
 1),
(N'dbo.SP_V4_RA_FINAL_SUBMIT', 2,
 N'AND BI.IsEligibleForBenefits = 0;',
 N'AND (BI.IsEligibleForBenefits = 0 OR BI.IsEligibleForFinancial = 0);',
 1),
(N'dbo.SP_V4_DA_FINAL_SUBMIT', 1,
 N'SET BI.IsEligibleForBenefits = 1',
 N'SET BI.IsEligibleForBenefits = 1, BI.IsEligibleForFinancial = 1   -- V4 0186 financial: both come back with the certificate',
 1),
(N'dbo.SP_V4_DA_FINAL_SUBMIT', 2,
 N'AND BI.IsEligibleForBenefits = 0;',
 N'AND (BI.IsEligibleForBenefits = 0 OR BI.IsEligibleForFinancial = 0);',
 1),

-- 2. the old Financial Assistance option at certification
(N'dbo.SP_MOVING_CERTIFIED_MSME_TO_CONSULTANCY', 1,
 N'UPDATE Msme SET FinancialAssistanceStatus=1 WHERE ZedId=@ZedId',
 N'UPDATE Msme SET FinancialAssistanceStatus=1 WHERE ZedId=@ZedId   -- V4 0186 open claim: no claim of the level, none in progress (live)
			AND NOT EXISTS (SELECT 1 FROM FinancialAssistance F WHERE F.ZedId=@ZedId
			                AND F.CertificationType=@CertificationType
			                AND ISNULL(F.VerificationStatus,0)<>5)
			AND NOT EXISTS (SELECT 1 FROM FinancialAssistance F WHERE F.ZedId=@ZedId
			                AND ISNULL(F.VerificationStatus,0) NOT IN (5,6))',
 1),

-- 3. TAN correction on a manual payment update
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 1,
 N'@GstNumber varchar(50) = NULL',
 N'@GstNumber varchar(50) = NULL,
	@TanNumber varchar(50) = NULL   -- V4 0186 TAN: corrected only where the transaction had one (live)',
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
 N'TdsPercentage, IsGstinManualUpdated,PaymentRemarks)',
 N'TdsPercentage, IsGstinManualUpdated,PaymentRemarks,OldTanNumber)',
 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 5,
 N'@IsGstinManualUpdated,@PaymentRemarks FROM PaymentGatewayTransactions',
 N'@IsGstinManualUpdated,@PaymentRemarks,CASE WHEN @TanNumber IS NOT NULL AND @TanNumber <> ISNULL(@OldTanNumber, '''') THEN @OldTanNumber END FROM PaymentGatewayTransactions',
 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION', @Marker = N'V4 0186 handholding';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_WITHDRAW', @Marker = N'V4 0186 handholding';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED', @Marker = N'V4 0186 handholding';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', @Marker = N'V4 0186 handholding';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', @Marker = N'V4 0186 financial';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_RA_FINAL_SUBMIT', @Marker = N'V4 0186 financial';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_DA_FINAL_SUBMIT', @Marker = N'V4 0186 financial';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MOVING_CERTIFIED_MSME_TO_CONSULTANCY', @Marker = N'V4 0186 open claim';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', @Marker = N'V4 0186 TAN';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
