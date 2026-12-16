-- V4 0187 (2026-12-16, the user: "From the live database schema, In consultancy system (database) what validations are missing
-- in consultancy (ZEDV4)? ... suggest how to incorporate now", then "Go ahead"). Runs on ZED_CONSULTANT. Of the eight gaps (C1-C8)
-- six belong to the consultancy Technology Upgradation flow, which V4 took off the consultancy portal on 2026-11-26 (TU runs on
-- the incentive schemes, whose own rules cover them); the two that still apply here:
--   C4  SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO (Payments dashboard, Failed Transactions, manual update): new
--       @TanNumber, as on the main database (0186) and the old portal: the TAN is corrected only where the transaction had one
--       (the user, 2026-12-16: "Yes"); the old TAN is kept in ManualUpdatePaymentDetails.OldTanNumber (new column, as main's 0184).
--   C8  SP_INSERT_USER (new CO, consultant, technical expert): the ID number keeps all its digits past 9999 (the old portal's
--       FORMAT(n, '0000')); RIGHT(..., 4) would turn 10000 into ZEDCT0000 and repeat the IDs of the first users. The consultants'
--       counter was at 4680 on 2026-12-16.
-- Safe to re-run: the column is added once; an edited procedure is left as it is (marker "V4 0187").
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZED_CONSULTANT')
    THROW 50187, '0187 runs on ZED_CONSULTANT.', 1;
GO
IF COL_LENGTH('dbo.ManualUpdatePaymentDetails', 'OldTanNumber') IS NULL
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
-- C4. TAN correction on a manual payment update
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 1,
 N'@GstNumber varchar(50) = NULL',
 N'@GstNumber varchar(50) = NULL,
	@TanNumber varchar(50) = NULL   -- V4 0187 TAN: corrected only where the transaction had one (live)',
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
 N'TdsPercentage,IsGstinManualUpdated, PaymentRemarks)',
 N'TdsPercentage,IsGstinManualUpdated, PaymentRemarks,OldTanNumber)',
 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 5,
 N'@IsGstinManualUpdated, @PaymentRemarks FROM PaymentGatewayTransactions',
 N'@IsGstinManualUpdated, @PaymentRemarks,CASE WHEN @TanNumber IS NOT NULL AND @TanNumber <> ISNULL(@OldTanNumber, '''') THEN @OldTanNumber END FROM PaymentGatewayTransactions',
 1),

-- C8. user IDs past 9999
(N'dbo.SP_INSERT_USER', 1,
 N'SET @BodiesUserId =concat (''ZEDCO'',RIGHT(concat(''00'',convert(varchar(200),Next Value For BodiesSequence)),4))',
 N'SET @BodiesUserId = CONCAT(''ZEDCO'', FORMAT(NEXT VALUE FOR BodiesSequence, ''0000''))   -- V4 0187 IDs: all digits past 9999 (live)',
 1),
(N'dbo.SP_INSERT_USER', 2,
 N'SET @AssessorsUserId = CONCAT(''ZEDCT'', RIGHT(CONCAT(''00'', CONVERT(varchar(200), NEXT VALUE FOR AssessorsSequence)), 4))',
 N'SET @AssessorsUserId = CONCAT(''ZEDCT'', FORMAT(NEXT VALUE FOR AssessorsSequence, ''0000''))   -- V4 0187 IDs',
 1),
(N'dbo.SP_INSERT_USER', 3,
 N'SET @AssessorsUserId = CONCAT(''ZEDCC'', RIGHT(CONCAT(''00'', CONVERT(varchar(200), NEXT VALUE FOR AssessorsSequence)), 4))',
 N'SET @AssessorsUserId = CONCAT(''ZEDCC'', FORMAT(NEXT VALUE FOR AssessorsSequence, ''0000''))   -- V4 0187 IDs',
 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', @Marker = N'V4 0187 TAN';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_INSERT_USER', @Marker = N'V4 0187 IDs';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
