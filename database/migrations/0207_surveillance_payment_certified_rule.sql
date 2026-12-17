-- database\migrations\0207_surveillance_payment_certified_rule.sql  (ZEDCS_V2_LIVE only; after 0078 / 0079). Safe to re-run.
--
-- 2026-12-18 (the user: "Apply" for surveillance does nothing): the dashboard shows Bronze surveillance as due for a Bronze
-- certified after its visit (status 16 with a site certificate number, any flow with a visit since 0078), but the gate of the
-- surveillance payment page, SP_SURVEILLANCE_MSME_GET_PAYMENT_STATUS, still read the level by its name (Bronze at 6, Silver /
-- Gold at 16), so it answered 0 and the page went back to the dashboard. The web page and the app both use this gate.
-- Now the one rule of 0078 for every legacy level, as SP_MSME_GET_DETAILS' "DashboardSurStatus" columns read it:
--   certified  CertificationStatus = 6 AND DaCertificateNo IS NOT NULL  OR  CertificationStatus = 16 AND SaCertificateNo IS NOT NULL
-- and the level's surveillance fee not paid yet (Msme.IsSur{Level}PaymentDone IS NULL), as before. ZED-X and later levels are
-- not read here (LevelSurveillance in the portal).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50207, '0207 runs on ZEDCS_V2_LIVE.', 1;
GO
CREATE OR ALTER PROCEDURE [dbo].[SP_SURVEILLANCE_MSME_GET_PAYMENT_STATUS]
(
    @ZedId varchar(50) = NULL,
    @Certification varchar(50) = NULL
)
AS
BEGIN
    -- V4 0207: a level certified at the desktop (6) or after its visit (16), whatever its name; see the header of 0207.
    SET NOCOUNT ON;

    IF EXISTS (SELECT 1 FROM dbo.Msme M
               INNER JOIN dbo.MsmeCertifications C ON M.ZedId = C.ZedId AND C.Certification = @Certification
               WHERE M.ZedId = @ZedId
                 AND ((C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL)
                   OR (C.CertificationStatus = 16 AND C.SaCertificateNo IS NOT NULL))
                 AND ((@Certification = 'Bronze' AND M.IsSurBronzePaymentDone IS NULL)
                   OR (@Certification = 'Silver' AND M.IsSurSilverPaymentDone IS NULL)
                   OR (@Certification = 'Gold' AND M.IsSurGoldPaymentDone IS NULL)))
        SELECT 1 PaymentStatus;
    ELSE
        SELECT 0 PaymentStatus;
END
GO
