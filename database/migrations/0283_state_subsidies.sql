-- database\migrations\0283_state_subsidies.sql  (ZEDCS_V2_LIVE; after 0282). Safe to re-run.
--
-- 2026-12-24 (the user: see 0282): a state's subsidy is an Admin setting per state and level (Fees & Finance -> State Subsidies),
-- here for the certification fee of every level. Before, only state 28 and only Silver and Gold, with stored amounts that did not
-- follow the Admin's fee.
--   1. dbo.StateAssessmentFee: the setting rows, as in 0282.
--   2. dbo.V4_STATE_FEE_ROWS, dbo.FN_V4_STATE_SUBSIDY_RULE: as in 0282. As before: not for a recertification of the level nor for a
--      unit rejected at it (they pay the full fee).
--   3. dbo.V4_FEE_ROWS (0195): the state rows too, so an amount the unit still pays goes through the gateway on its own row; before,
--      the gateway procedures read AssessmentFee's row of the same number.
--   4. The certification payment procedures: SP_MSME_GET_PAYMENT_DETAILS, SP_MSME_ZERO_PAYMENT_DETAILS,
--      SP_MSME_PAYMENT_GATEWAY_DETAILS and the two manual updates (the state's share is recorded).
--   5. The handholding payment procedures of this database: SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS, _PAYMENT_BASIC_DETAILS and
--      _PAYMENT_GATEWAY_DETAILS read 0282's rows.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50283, '0283 runs on ZEDCS_V2_LIVE only.', 1;
GO
-- ---------------------------------------------------------------------------------------------------------
-- 1. The Admin's setting rows, in the existing table: one per state, level and enterprise type.
-- ---------------------------------------------------------------------------------------------------------
IF COL_LENGTH('dbo.StateAssessmentFee', 'StateSubsidyOn') IS NULL ALTER TABLE dbo.StateAssessmentFee ADD StateSubsidyOn bit NULL;
IF COL_LENGTH('dbo.StateAssessmentFee', 'StateSubsidyUpdatedBy') IS NULL ALTER TABLE dbo.StateAssessmentFee ADD StateSubsidyUpdatedBy varchar(50) NULL;
IF COL_LENGTH('dbo.StateAssessmentFee', 'StateSubsidyUpdatedOn') IS NULL ALTER TABLE dbo.StateAssessmentFee ADD StateSubsidyUpdatedOn datetime NULL;
GO
-- ---------------------------------------------------------------------------------------------------------
-- 2. Andhra Pradesh as it was: on, with the share of its present rows, for Silver and Gold; Bronze and ZED-X
--    are there, switched off. A row the Admin
--    has (or has switched off) is never changed by a re-run.
-- ---------------------------------------------------------------------------------------------------------
INSERT dbo.StateAssessmentFee (StateCode, StateName, EnterpriseTypee, Certification, StateSubsidyPercentage, StateSubsidyOn)
SELECT '28', ISNULL((SELECT TOP (1) UPPER(LTRIM(RTRIM(StateName))) FROM dbo.States WHERE TRY_CAST(StateCode AS int) = 28), 'ANDHRA PRADESH'), T.Type, L.Level,
       COALESCE(O.Share, CASE WHEN N.Rows = 0 THEN 100 WHEN L.Level IN ('Silver', 'Gold') THEN 0 END, G.Share, 0),
       CASE WHEN V.Rows > 0 THEN 1 ELSE 0 END
FROM (VALUES ('Micro'), ('Small'), ('Medium')) T (Type)
CROSS JOIN (VALUES ('Bronze'), ('Silver'), ('Gold'), ('ZEDX')) L (Level)
CROSS APPLY (SELECT COUNT(*) FROM dbo.StateAssessmentFee R WHERE R.StateSubsidyOn IS NULL AND R.StateSubsidyPercentage > 0) N (Rows)
CROSS APPLY (SELECT COUNT(*) FROM dbo.StateAssessmentFee R WHERE R.StateSubsidyOn IS NULL AND R.StateSubsidyPercentage > 0 AND R.Certification = L.Level) V (Rows)
-- the share the state pays now: the level's own rows, else (a level that had none) Gold's or Silver's
OUTER APPLY (SELECT MAX(R.StateSubsidyPercentage) FROM dbo.StateAssessmentFee R
             WHERE R.StateSubsidyOn IS NULL AND R.Coupon IS NULL AND R.EnterpriseTypee = T.Type AND R.Certification = L.Level) O (Share)
OUTER APPLY (SELECT MAX(R.StateSubsidyPercentage) FROM dbo.StateAssessmentFee R
             WHERE R.StateSubsidyOn IS NULL AND R.Coupon IS NULL AND R.EnterpriseTypee = T.Type AND R.Certification IN ('Silver', 'Gold')) G (Share)
WHERE NOT EXISTS (SELECT 1 FROM dbo.StateAssessmentFee X WHERE X.StateSubsidyOn IS NOT NULL AND TRY_CAST(X.StateCode AS int) = 28
                  AND X.EnterpriseTypee = T.Type AND X.Certification = L.Level)
ORDER BY L.Level, T.Type;
GO
CREATE OR ALTER VIEW dbo.V4_STATE_FEE_ROWS
AS
/* V4 0283: the Admin's fee rows with a state's share: the state pays StateSubsidyPercentage of what is left after the central
   subsidy, the unit the rest. Id = the setting row's Id * 100000 + the fee row's Id (never a fee row's own Id). */
SELECT TRY_CAST(CAST(S.Id AS bigint) * 100000 + F.Id AS int) AS Id, S.Id AS StateRuleId, S.StateCode, S.StateName,
       F.EnterpriseTypee, F.Certification, F.AssessmentFee, F.Gst, F.Total, F.Coupon, F.AssessmentFeeAfterCoupon, F.GstAfterCoupon, F.TotalAfterCoupon,
       CAST(ROUND(F.SubsidyPer * U.Part, 2) AS decimal(10, 2)) AS SubsidyPer,
       CAST(ROUND(F.SubsidyAmount * U.Part, 2) AS decimal(10, 2)) AS SubsidyAmount,
       CAST(ROUND(F.GstAfterSubsidy * U.Part, 2) AS decimal(10, 2)) AS GstAfterSubsidy,
       A.Applicant AS ApplicantContributionAfterSubsidy,
       CAST(F.ApplicantContributionAfterSubsidy - A.Applicant AS decimal(10, 2)) AS StateContributionAfterSubsidy,
       A.Tds15, A.Tds75, CAST(A.Applicant - A.Tds15 AS decimal(10, 2)) AS NetPaybleTds15, CAST(A.Applicant - A.Tds75 AS decimal(10, 2)) AS NetPaybleTds75,
       F.IsActive, F.SpecialCategory, F.SubsidyPercentage, S.StateSubsidyPercentage, F.SubsidyOff, F.SubsidyOffReason, F.SubsidyOffBy, F.SubsidyOffOn,
       F.EffectiveFrom, F.EffectiveTo
FROM dbo.StateAssessmentFee S
JOIN dbo.AssessmentFee F ON F.EnterpriseTypee = S.EnterpriseTypee AND F.Certification = S.Certification AND F.Id BETWEEN 1 AND 99999
CROSS APPLY (VALUES (CAST((100 - S.StateSubsidyPercentage) / 100 AS decimal(9, 6)))) U (Part)
CROSS APPLY (VALUES (CAST(ROUND(F.ApplicantContributionAfterSubsidy * U.Part, 2) AS decimal(10, 2)),
                     CAST(ROUND(F.Tds15 * U.Part, 2) AS decimal(10, 2)), CAST(ROUND(F.Tds75 * U.Part, 2) AS decimal(10, 2)))) A (Applicant, Tds15, Tds75)
WHERE S.StateSubsidyOn IS NOT NULL AND S.StateSubsidyPercentage BETWEEN 0 AND 100;
GO
CREATE OR ALTER VIEW dbo.V4_FEE_ROWS
AS
/* V4 0195: the Admin's fee rows, and the full fee (0% subsidy) of each enterprise-type row, Id = -Id, for a rejected unit.
   V4 0283: and the rows with a state's share (dbo.V4_STATE_FEE_ROWS, Id from 100000). */
SELECT Id, EnterpriseTypee, Certification, AssessmentFee, Gst, Total, Coupon, AssessmentFeeAfterCoupon, GstAfterCoupon, TotalAfterCoupon,
       SubsidyPer, SubsidyAmount, GstAfterSubsidy, ApplicantContributionAfterSubsidy, Tds15, Tds75, NetPaybleTds15, NetPaybleTds75,
       IsActive, SpecialCategory, SubsidyPercentage, SubsidyOff, SubsidyOffReason, SubsidyOffBy, SubsidyOffOn, EffectiveFrom, EffectiveTo,
       CAST(NULL AS decimal(10, 2)) AS StateContributionAfterSubsidy, CAST(NULL AS decimal(10, 2)) AS StateSubsidyPercentage
FROM dbo.AssessmentFee
UNION ALL
SELECT -Id, EnterpriseTypee, Certification, AssessmentFee, Gst, Total, CAST(NULL AS decimal(10, 2)), CAST(NULL AS decimal(10, 2)),
       CAST(NULL AS decimal(10, 2)), CAST(NULL AS decimal(10, 2)),
       AssessmentFee, AssessmentFee, Gst, Total,
       CAST(ROUND(AssessmentFee * 0.02, 2) AS decimal(10, 2)), CAST(ROUND(AssessmentFee * 0.10, 2) AS decimal(10, 2)),
       CAST(Total - ROUND(AssessmentFee * 0.02, 2) AS decimal(10, 2)), CAST(Total - ROUND(AssessmentFee * 0.10, 2) AS decimal(10, 2)),
       IsActive, SpecialCategory, CAST(0 AS decimal(10, 2)), SubsidyOff, SubsidyOffReason, SubsidyOffBy, SubsidyOffOn, EffectiveFrom, EffectiveTo,
       CAST(NULL AS decimal(10, 2)) AS StateContributionAfterSubsidy, CAST(NULL AS decimal(10, 2)) AS StateSubsidyPercentage
FROM dbo.AssessmentFee
WHERE Coupon IS NULL AND Id > 0 AND ISNULL(EnterpriseTypee, '') NOT IN ('REJECTED', 'RECERTIFICATION')
UNION ALL
SELECT Id, EnterpriseTypee, Certification, AssessmentFee, Gst, Total, Coupon, AssessmentFeeAfterCoupon, GstAfterCoupon, TotalAfterCoupon,
       SubsidyPer, SubsidyAmount, GstAfterSubsidy, ApplicantContributionAfterSubsidy, Tds15, Tds75, NetPaybleTds15, NetPaybleTds75,
       IsActive, SpecialCategory, SubsidyPercentage, SubsidyOff, SubsidyOffReason, SubsidyOffBy, SubsidyOffOn, EffectiveFrom, EffectiveTo,
       StateContributionAfterSubsidy, StateSubsidyPercentage
FROM dbo.V4_STATE_FEE_ROWS WHERE Id IS NOT NULL;
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_STATE_SUBSIDY_RULE
(
    @ZedId varchar(50),
    @Certification varchar(50)
)
RETURNS int
AS
BEGIN
    -- V4 0283: the StateAssessmentFee setting row the unit's certification fee of the level is charged with; NULL: none.
    DECLARE @State int, @Type varchar(50), @Recertification int = 0, @RecertificationLevel varchar(50) = '';
    SELECT @Recertification = Recertification, @RecertificationLevel = ReCertificationLevel FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId;
    IF NOT (@Recertification = 0 OR (@Recertification = 1 AND @RecertificationLevel <> @Certification)) OR @Recertification IS NULL RETURN NULL;
    IF EXISTS (SELECT 1 FROM dbo.MsmeCertifications WHERE ZedId LIKE CONCAT(@ZedId, '[_]D%') AND Certification = @Certification) RETURN NULL;
    SELECT @Type = EnterpriseTypee FROM dbo.Msme WHERE ZedId = @ZedId;
    SELECT @State = TRY_CAST(StateCode AS int) FROM dbo.Districts WHERE DistrictCode IN (SELECT PLgDistrictCode FROM dbo.Msme WHERE ZedId = @ZedId);
    RETURN (SELECT TOP (1) Id FROM dbo.StateAssessmentFee
            WHERE StateSubsidyOn = 1 AND TRY_CAST(StateCode AS int) = @State AND EnterpriseTypee = @Type AND Certification = @Certification
              AND StateSubsidyPercentage > 0
            ORDER BY Id);
END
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
        IF @Object LIKE N'%MANUAL_UPDATE%' BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': not in this database, skipped.'); RETURN; END;
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50290, @msg, 1;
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
            THROW 50291, @msg, 1;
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
        THROW 50292, @msg, 1;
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
        THROW 50293, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_GET_PAYMENT_DETAILS', 1,
 N'IF @StateCode=28 AND (@IsRecertification = 0 OR (@IsRecertification = 1 AND @ReCertificationLevel!=@Certification)) and @Certification in (''Silver'',''Gold'') AND NOT EXISTS (SELECT 1 FROM MsmeCertifications WHERE ZedId LIKE CONCAT(@ZedId, ''[_]D%'') AND Certification = @Certification)',
 N'/* V4 0283: the state subsidy the Admin set for the unit''s state and this level (was: state 28, Silver and Gold) */
	DECLARE @StateRule int = dbo.FN_V4_STATE_SUBSIDY_RULE(@ZedId, @Certification)
	IF @StateRule IS NOT NULL', 1),
(N'dbo.SP_MSME_GET_PAYMENT_DETAILS', 2,
 N'FROM StateAssessmentFee  WHERE EnterpriseTypee=@EnterpriseTypee',
 N'FROM dbo.V4_STATE_FEE_ROWS WHERE CAST(GETDATE() AS date) BETWEEN ISNULL(EffectiveFrom, ''19000101'') AND ISNULL(EffectiveTo, ''99991231'') AND StateRuleId=@StateRule AND EnterpriseTypee=@EnterpriseTypee', 2);
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 1,
 N'IF @StateCode=28 AND (@IsRecertification = 0 OR (@IsRecertification = 1 AND @ReCertificationLevel!=@Certification)) and @Certification in (''Silver'',''Gold'') AND NOT EXISTS (SELECT 1 FROM MsmeCertifications WHERE ZedId LIKE CONCAT(@ZedId, ''[_]D%'') AND Certification = @Certification)',
 N'IF TRY_CAST(@PaymentRefId AS int) >= 100000 /* V4 0283: a row with a state''s share (dbo.V4_STATE_FEE_ROWS) */', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 2,
 N'FROM StateAssessmentFee ',
 N'FROM dbo.V4_STATE_FEE_ROWS ', 1);
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS', 1,
 N'[SubsidyPercentage], PaymentVersion, TaDaInvoiceNo',
 N'[SubsidyPercentage], PaymentVersion, TaDaInvoiceNo, StateContributionAfterSubsidy, StateSubsidyPercentage', 1),
(N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS', 2,
 N'[SubsidyPercentage], ''V2'', @NewInvoiceNumber',
 N'[SubsidyPercentage], ''V2'', @NewInvoiceNumber, F.StateContributionAfterSubsidy, F.StateSubsidyPercentage /* V4 0283 */', 1);
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', 1,
 N'[SubsidyPercentage], PaymentVersion, TaDaInvoiceNo',
 N'[SubsidyPercentage], PaymentVersion, TaDaInvoiceNo, StateContributionAfterSubsidy, StateSubsidyPercentage', 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', 2,
 N'[SubsidyPercentage], ''V2'', @NewInvoiceNumber',
 N'[SubsidyPercentage], ''V2'', @NewInvoiceNumber, F.StateContributionAfterSubsidy, F.StateSubsidyPercentage /* V4 0283 */', 1);
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 1,
 N'[SubsidyPercentage], PaymentVersion, TaDaInvoiceNo',
 N'[SubsidyPercentage], PaymentVersion, TaDaInvoiceNo, StateContributionAfterSubsidy, StateSubsidyPercentage', 1),
(N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', 2,
 N'[SubsidyPercentage], ''V2'', @NewInvoiceNumber',
 N'[SubsidyPercentage], ''V2'', @NewInvoiceNumber, F.StateContributionAfterSubsidy, F.StateSubsidyPercentage /* V4 0283 */', 1);
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS', 1,
 N'IF @StateCode=28 AND (@MileStoneNo=1 OR EXISTS',
 N'/* V4 0283: the state subsidy the Admin set for the unit''s state and this level (was: state 28) */
			DECLARE @StateRule int = ZED_CONSULTANT.dbo.FN_V4_STATE_SUBSIDY_RULE(@ZedId, @Certification)
			IF @StateRule IS NOT NULL AND (@MileStoneNo=1 OR EXISTS', 1),
(N'dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS', 2,
 N'FROM ZED_CONSULTANT.dbo.StateAssessmentFee  WHERE EnterpriseTypee=@EnterpriseTypee AND Coupon IS NULL AND SpecialCategory = @SpecialCategory AND Milestone=@MileStoneNo AND Certification = ISNULL((SELECT TOP 1 L.Certification FROM ZED_CONSULTANT.dbo.StateAssessmentFee L WHERE L.EnterpriseTypee = @EnterpriseTypee AND L.Coupon IS NULL AND L.Milestone = @MileStoneNo AND L.Certification = @Certification), Certification) /* V4 0085 */ ORDER BY Id',
 N'FROM ZED_CONSULTANT.dbo.V4_STATE_FEE_ROWS WHERE CAST(GETDATE() AS date) BETWEEN ISNULL(EffectiveFrom, ''19000101'') AND ISNULL(EffectiveTo, ''99991231'') AND StateRuleId=@StateRule AND EnterpriseTypee=@EnterpriseTypee AND Coupon IS NULL AND SpecialCategory = @SpecialCategory AND Milestone=@MileStoneNo AND (@FeeLevel IS NULL OR Certification = @FeeLevel) /* V4 0283, was V4 0085: (... L.Certification = @Certification), Certification) */ ORDER BY Id', 2);
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS', 1,
 N'DECLARE @StateFee bit = ZED_CONSULTANT.dbo.FN_V4_STATE_HANDHOLDING_FEE(@ZedId, @Certification)',
 N'DECLARE @StateFee bit = CASE WHEN TRY_CAST(@PaymentRefId AS int) >= 100000 THEN 1 ELSE 0 END /* V4 0283: the row''s Id says it (was FN_V4_STATE_HANDHOLDING_FEE) */', 1),
(N'dbo.SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS', 2,
 N'FROM ZED_CONSULTANT.dbo.StateAssessmentFee WHERE @StateFee = 1',
 N'FROM ZED_CONSULTANT.dbo.V4_STATE_FEE_ROWS WHERE @StateFee = 1', 2);
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS', 1,
 N'DECLARE @StateFee bit = ZED_CONSULTANT.dbo.FN_V4_STATE_HANDHOLDING_FEE(@ZedId, @Certification)',
 N'DECLARE @StateFee bit = CASE WHEN EXISTS (SELECT 1 FROM ZED_CONSULTANT.dbo.PaymentGatewayTransactions WHERE ZedId=@ZedId AND TransactionId=@TransactionId AND TRY_CAST(PaymentRefId AS int) >= 100000) THEN 1 ELSE 0 END /* V4 0283: the paid row''s Id says it (was FN_V4_STATE_HANDHOLDING_FEE) */', 1),
(N'dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS', 2,
 N'FROM ZED_CONSULTANT.dbo.StateAssessmentFee WHERE @StateFee = 1',
 N'FROM ZED_CONSULTANT.dbo.V4_STATE_FEE_ROWS WHERE @StateFee = 1', 1),
(N'dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS', 3,
 N'IF @StateCode=28 AND @NcCount=1',
 N'IF @StateFee=1 AND @NcCount=1', 1);
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_GET_PAYMENT_DETAILS', @Marker = N'V4 0283';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', @Marker = N'V4 0283';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4 0283';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4 0283';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', @Marker = N'V4 0283';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS', @Marker = N'V4 0283';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS', @Marker = N'V4 0283';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4 0283';
COMMIT;
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
