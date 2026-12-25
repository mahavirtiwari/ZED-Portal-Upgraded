-- database\migrations\0286_state_share_of_full_fee.sql  (ZED_CONSULTANT and ZEDCS_V2_LIVE; after 0282 and 0283). Safe to re-run.
--
-- 2026-12-25 (the user: "The AP subsidy is additional above the Central Government subsidy. For example, if any MSME is getting 90%
-- subsidy from Central Government, remaining 10% will be paid by AP"). The state's share (20 / 40 / 50 for Micro / Small / Medium in
-- Andhra Pradesh) is a percent of the full fee, added to the central subsidy, as the original system stored it. 0282 and 0283 took
-- it as a percent of what is left after the central subsidy, so a Micro unit at 80% was asked for 16% of the fee, not for nothing.
--   dbo.V4_STATE_FEE_ROWS (both databases): the state pays its percent of the full fee (the fee after the joining reward on such a
--   row), at most what is left after the central subsidy: 80 + 20, 90 + 10 (of 20), 100 + 0. StateSubsidyPercentage is the percent
--   the state really pays, as the payment page, the receipt and the reports show it. The settings themselves do not change.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZED_CONSULTANT', N'ZEDCS_V2_LIVE')
    THROW 50286, '0286 runs on ZED_CONSULTANT and ZEDCS_V2_LIVE only.', 1;
IF COL_LENGTH('dbo.StateAssessmentFee', 'StateSubsidyOn') IS NULL
    THROW 50286, '0286 needs 0282 and 0283 first.', 1;
GO
DECLARE @Handholding bit = CASE WHEN DB_NAME() = N'ZED_CONSULTANT' THEN 1 ELSE 0 END;
DECLARE @sql nvarchar(max) = N'CREATE OR ALTER VIEW dbo.V4_STATE_FEE_ROWS
AS
/* V4 0286 (first made by ' + CASE WHEN @Handholding = 1 THEN N'V4 0282' ELSE N'V4 0283' END + N'): the Admin''s fee rows with a state''s share. The state pays its percent of the full fee on top
   of the central subsidy, at most what is left; the unit the rest. StateSubsidyPercentage: the percent the state really pays.
   Id = the setting row''s Id * 100000 + the fee row''s Id (never a fee row''s own Id). */
SELECT TRY_CAST(CAST(S.Id AS bigint) * 100000 + F.Id AS int) AS Id, S.Id AS StateRuleId, S.StateCode, S.StateName,
       F.EnterpriseTypee, F.Certification, F.AssessmentFee, F.Gst, F.Total, F.Coupon, F.AssessmentFeeAfterCoupon, F.GstAfterCoupon, F.TotalAfterCoupon,
       CAST(ROUND(F.SubsidyPer * U.Part, 2) AS decimal(10, 2)) AS SubsidyPer,
       CAST(ROUND(F.SubsidyAmount * U.Part, 2) AS decimal(10, 2)) AS SubsidyAmount,
       CAST(ROUND(F.GstAfterSubsidy * U.Part, 2) AS decimal(10, 2)) AS GstAfterSubsidy,
       A.Applicant AS ApplicantContributionAfterSubsidy,
       CAST(F.ApplicantContributionAfterSubsidy - A.Applicant AS decimal(10, 2)) AS StateContributionAfterSubsidy,
       A.Tds15, A.Tds75, CAST(A.Applicant - A.Tds15 AS decimal(10, 2)) AS NetPaybleTds15, CAST(A.Applicant - A.Tds75 AS decimal(10, 2)) AS NetPaybleTds75,
       F.IsActive, F.SpecialCategory, F.SubsidyPercentage,
       CAST(CASE WHEN B.Central + S.StateSubsidyPercentage > 100 THEN 100 - B.Central ELSE S.StateSubsidyPercentage END AS decimal(10, 2)) AS StateSubsidyPercentage,
       F.SubsidyOff, F.SubsidyOffReason, F.SubsidyOffBy, F.SubsidyOffOn,
       F.EffectiveFrom, F.EffectiveTo' + CASE WHEN @Handholding = 1 THEN N', F.MileStone' ELSE N'' END + N'
FROM dbo.StateAssessmentFee S
JOIN dbo.AssessmentFee F ON F.EnterpriseTypee = S.EnterpriseTypee' + CASE WHEN @Handholding = 1 THEN N'' ELSE N' AND F.Certification = S.Certification' END + N' AND F.Id BETWEEN 1 AND 99999
CROSS APPLY (VALUES (ISNULL(F.SubsidyPercentage, 0), ISNULL(F.ApplicantContributionAfterSubsidy, 0),
                     ISNULL(ROUND(CASE WHEN F.Coupon IS NOT NULL THEN ISNULL(F.TotalAfterCoupon, F.Total) ELSE F.Total END * S.StateSubsidyPercentage / 100, 2), 0))) B (Central, Rest, Share)
CROSS APPLY (VALUES (CASE WHEN B.Central + S.StateSubsidyPercentage >= 100 OR B.Share >= B.Rest THEN 0 ELSE B.Rest - B.Share END)) P (Pays)
CROSS APPLY (VALUES (CAST(CASE WHEN B.Rest > 0 THEN P.Pays / B.Rest ELSE 0 END AS decimal(18, 12)))) U (Part)
CROSS APPLY (VALUES (CAST(P.Pays AS decimal(10, 2)),
                     CAST(ROUND(F.Tds15 * U.Part, 2) AS decimal(10, 2)), CAST(ROUND(F.Tds75 * U.Part, 2) AS decimal(10, 2)))) A (Applicant, Tds15, Tds75)
WHERE S.StateSubsidyOn IS NOT NULL AND S.StateSubsidyPercentage BETWEEN 0 AND 100' + CASE WHEN @Handholding = 1 THEN N'
  AND ISNULL(F.PayAllAtMilestone1, 0) = 0' ELSE N'' END + N';';
EXEC sys.sp_executesql @sql;
GO
