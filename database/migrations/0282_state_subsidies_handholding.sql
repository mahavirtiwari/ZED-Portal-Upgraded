-- database\migrations\0282_state_subsidies_handholding.sql  (ZED_CONSULTANT; before 0283). Safe to re-run.
--
-- 2026-12-24 (the user: "add switch on switch off button for Andhra Pradesh subsidy ... keep the similar type of provision for other
-- states ... only for bronze I can switch off, switch on, only for silver, only for gold, only for ZED-X, handholding, set everything").
-- A state's subsidy on handholding becomes an Admin setting per state and level (Fees & Finance -> State Subsidies) and is worked
-- out from the Admin's own fee in force. Before, only state 28 was looked for, and its amounts were stored rows of
-- StateAssessmentFee, which had none for ZED-X: a ZED-X unit was charged Silver's fee.
--   1. dbo.StateAssessmentFee: a setting row (StateSubsidyOn 1 or 0) per state, level and enterprise type, with the state's share
--      (StateSubsidyPercentage: of what is left after the central subsidy). The old rows (StateSubsidyOn NULL) stay, unread.
--   2. dbo.V4_STATE_FEE_ROWS: the fee rows with each state's share taken off.
--   3. dbo.FN_V4_STATE_SUBSIDY_RULE: the setting row a unit's next milestone is charged with, or NULL. As before: the state of the
--      plant's district, one handholding level per unit, and a unit whose milestone 1 the state paid keeps it for milestones 2 and
--      3, also when the level is switched off meanwhile. (It replaces FN_V4_STATE_HANDHOLDING_FEE, no longer called.)
--   4. SP_MSME_ZERO_PAYMENT_DETAILS: the fee row chosen says whether it is a state row (its Id), not the state's number.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50282, '0282 runs on ZED_CONSULTANT only.', 1;
GO
-- ---------------------------------------------------------------------------------------------------------
-- 1. The Admin's setting rows, in the existing table: one per state, level and enterprise type.
-- ---------------------------------------------------------------------------------------------------------
IF COL_LENGTH('dbo.StateAssessmentFee', 'StateSubsidyOn') IS NULL ALTER TABLE dbo.StateAssessmentFee ADD StateSubsidyOn bit NULL;
IF COL_LENGTH('dbo.StateAssessmentFee', 'StateSubsidyUpdatedBy') IS NULL ALTER TABLE dbo.StateAssessmentFee ADD StateSubsidyUpdatedBy varchar(50) NULL;
IF COL_LENGTH('dbo.StateAssessmentFee', 'StateSubsidyUpdatedOn') IS NULL ALTER TABLE dbo.StateAssessmentFee ADD StateSubsidyUpdatedOn datetime NULL;
GO
-- ---------------------------------------------------------------------------------------------------------
-- 2. Andhra Pradesh as it was: on, with the share of its present rows, for Silver and Gold; ZED-X too (the
--    user, 2026-12-24). A row the Admin
--    has (or has switched off) is never changed by a re-run.
-- ---------------------------------------------------------------------------------------------------------
INSERT dbo.StateAssessmentFee (StateCode, StateName, EnterpriseTypee, Certification, StateSubsidyPercentage, StateSubsidyOn)
SELECT '28', ISNULL((SELECT TOP (1) UPPER(LTRIM(RTRIM(StateName))) FROM dbo.States WHERE TRY_CAST(StateCode AS int) = 28), 'ANDHRA PRADESH'), T.Type, L.Level,
       COALESCE(O.Share, CASE WHEN N.Rows = 0 THEN 100 WHEN L.Level IN ('Silver', 'Gold') THEN 0 END, G.Share, 0),
       CASE WHEN N.Rows > 0 AND (V.Rows > 0 OR L.Level = 'ZEDX') THEN 1 ELSE 0 END
FROM (VALUES ('Micro'), ('Small'), ('Medium')) T (Type)
CROSS JOIN (VALUES ('Silver'), ('Gold'), ('ZEDX')) L (Level)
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
/* V4 0282: the Admin's fee rows with a state's share: the state pays StateSubsidyPercentage of what is left after the central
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
       F.EffectiveFrom, F.EffectiveTo, F.MileStone
FROM dbo.StateAssessmentFee S
JOIN dbo.AssessmentFee F ON F.EnterpriseTypee = S.EnterpriseTypee AND F.Id BETWEEN 1 AND 99999
CROSS APPLY (VALUES (CAST((100 - S.StateSubsidyPercentage) / 100 AS decimal(9, 6)))) U (Part)
CROSS APPLY (VALUES (CAST(ROUND(F.ApplicantContributionAfterSubsidy * U.Part, 2) AS decimal(10, 2)),
                     CAST(ROUND(F.Tds15 * U.Part, 2) AS decimal(10, 2)), CAST(ROUND(F.Tds75 * U.Part, 2) AS decimal(10, 2)))) A (Applicant, Tds15, Tds75)
WHERE S.StateSubsidyOn IS NOT NULL AND S.StateSubsidyPercentage BETWEEN 0 AND 100
  AND ISNULL(F.PayAllAtMilestone1, 0) = 0;
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_STATE_SUBSIDY_RULE
(
    @ZedId varchar(50),
    @Certification varchar(50)
)
RETURNS int
AS
BEGIN
    -- V4 0282: the StateAssessmentFee setting row the unit's next handholding milestone of the level is charged with; NULL: none.
    DECLARE @State int, @Type varchar(50), @Milestone int, @Started bit = 0;
    IF EXISTS (SELECT 1 FROM dbo.StateHandholdingPaymentDates WHERE ZedId = @ZedId AND CertificationLevel <> @Certification) RETURN NULL;
    SELECT @Milestone = ISNULL(MAX(NcCount), 0) + 1 FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification;
    IF EXISTS (SELECT 1 FROM dbo.StateHandholdingPaymentDates WHERE ZedId = @ZedId AND CertificationLevel = @Certification AND MileStoneNum = 1) SET @Started = 1;
    IF @Milestone > 1 AND @Started = 0 RETURN NULL;
    SELECT @Type = EnterpriseTypee FROM dbo.Msme WHERE ZedId = @ZedId;
    SELECT @State = TRY_CAST(StateCode AS int) FROM dbo.Districts WHERE DistrictCode IN (SELECT PLgDistrictCode FROM dbo.Msme WHERE ZedId = @ZedId);
    RETURN (SELECT TOP (1) Id FROM dbo.StateAssessmentFee
            WHERE StateSubsidyOn IS NOT NULL AND TRY_CAST(StateCode AS int) = @State AND EnterpriseTypee = @Type AND Certification = @Certification
              AND StateSubsidyPercentage > 0 AND (StateSubsidyOn = 1 OR @Started = 1)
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
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50280, @msg, 1;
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
            THROW 50281, @msg, 1;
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
        THROW 50282, @msg, 1;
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
        THROW 50283, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 1,
 N'	DECLARE @NcCount int = NULL',
 N'	-- V4 0282: a state row is known by its Id (dbo.V4_STATE_FEE_ROWS), for any state; was: state 28.
	DECLARE @StateFee bit = CASE WHEN TRY_CAST(@PaymentRefId AS int) >= 100000 THEN 1 ELSE 0 END
	DECLARE @NcCount int = NULL', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 2,
 N'IF @StateCode=28 AND (@NcCount=1 OR EXISTS',
 N'IF @StateFee=1 AND (@NcCount=1 OR EXISTS', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 3,
 N'FROM StateAssessmentFee ',
 N'FROM dbo.V4_STATE_FEE_ROWS ', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 4,
 N'ZED_CONSULTANT.dbo.FN_V4_STATE_HANDHOLDING_FEE(@ZedId, @Certification) = 0',
 N'@StateFee = 0', 1),
(N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', 5,
 N'IF @StateCode=28 AND @NcCount=1',
 N'IF @StateFee=1 AND @NcCount=1', 2);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_ZERO_PAYMENT_DETAILS', @Marker = N'V4 0282';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
