-- V4 0165 (2026-12-13, Admin audit follow-up B2). Run on ZED_CONSULTANT only. Safe to re-run (CREATE OR ALTER; the same text
-- every time).
--
-- Consultancy -> "Recommend technologies" (SP_TECHNOLOGIES_GET_LIST) never offered a technology tied to sectors: it looked
-- for the unit's whole sector text in the technology's list, CHARINDEX(M.TwoDigitActivity, T.Sectors), but Masters ->
-- Technologies stores "24-Manufacture of basic metals,25-..." while the unit has "24 - Manufacture of basic metals". As
-- main's reader (SchemeApplicantService.TechnologiesSql, 2026-11-23), the technology is now matched by the unit's NIC code
-- (the digits at the start of Msme.TwoDigitActivity) against the codes of its list ("{code}-{name}", spaces ignored, so
-- older "24 - Name" labels match as well). A technology without sectors (NULL or empty) is offered to every unit, as on main.
-- Nothing else of the procedure changes (marker: V4_0165).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_CONSULTANT'
    THROW 50165, '0165 runs on ZED_CONSULTANT only.', 1;
GO
CREATE OR ALTER PROCEDURE [dbo].[SP_TECHNOLOGIES_GET_LIST]
(
	@ZedId varchar(50) = NULL,
	@Certification varchar(50) = NULL,
	@CertId varchar(50) = NULL,
	@UserId varchar(50) = NULL,
	@Roleid varchar(50) = NULL
)
AS
BEGIN
	-- V4_0165: technologies of the unit's NIC sector matched by its code ("24 - Name" of the unit, "24-Name,25-..." of
	-- Masters -> Technologies); a technology without sectors is offered to every unit.

	Declare @TuStatus int = null

	select @TuStatus=TuStatus from MsmeCertifications where ZedId=@ZedId and Certification=@Certification and Id=@CertId

	SET NOCOUNT ON;

	DECLARE @Activity varchar(500) = (SELECT TOP (1) LTRIM(RTRIM(TwoDigitActivity)) FROM Msme WHERE ZedId=@ZedId);
	DECLARE @Sector varchar(10) = NULLIF(LEFT(@Activity, PATINDEX('%[^0-9]%', @Activity + 'x') - 1), '');

	IF @Roleid=3
	BEGIN
		select T.Id, T.TechnologyCode,T.TechnologyName,T.Description,T.Sectors,T.Categories,T.OrderNo,
		CASE WHEN R.TechnologyCode is not null THEN 'Yes' ELSE 'No'END AS IsSelected
		from ZEDCS_V2_LIVE.dbo.Technologies T
		LEFT join RecommandedTechnologies R on (T.TechnologyCode=R.TechnologyCode and R.CertId=@CertId and R.ZedId=@ZedId and R.Certification=@Certification)
		INNER JOIN Msme M on M.ZedId=@ZedId
		WHERE (T.Sectors IS NULL OR LTRIM(RTRIM(T.Sectors)) = '' OR (@Sector IS NOT NULL AND ',' + REPLACE(T.Sectors, ' ', '') LIKE '%,' + @Sector + '-%')) and IsActive=1
		order by T.TechnologyCode

		IF EXISTS (select * from FinancialAssistance where ZedId=@ZedId and CertificationType!=@Certification and TechUpgradeStatus not in (16,17) )
		BEGIN
			select 'Previous recommendations are in progress. Please try later.' PreviousRecomInProgress
		END
		ELSE
		BEGIN
			select '' PreviousRecomInProgress
		END

	END
	ELSE
	BEGIN
		select T.Id, T.TechnologyCode,T.TechnologyName,T.Description,T.Sectors,T.Categories,T.OrderNo,
		CASE WHEN R.TechnologyCode is not null THEN 'Yes' ELSE 'No'END AS IsSelected
		from ZEDCS_V2_LIVE.dbo.Technologies T
		LEFT join RecommandedTechnologies R on (T.TechnologyCode=R.TechnologyCode and R.CertId=@CertId and R.ZedId=@ZedId and R.Certification=@Certification)
		INNER JOIN Msme M on M.ZedId=@ZedId
		WHERE (T.Sectors IS NULL OR LTRIM(RTRIM(T.Sectors)) = '' OR (@Sector IS NOT NULL AND ',' + REPLACE(T.Sectors, ' ', '') LIKE '%,' + @Sector + '-%')) and IsActive=1 and @TuStatus=1
		order by T.TechnologyCode

			IF EXISTS (select * from FinancialAssistance where ZedId=@ZedId and CertificationType!=@Certification and TechUpgradeStatus not in (16,17) )
		BEGIN
			select 'Previous recommendations are in progress. Please try later.' PreviousRecomInProgress
		END
		ELSE
		BEGIN
			select '' PreviousRecomInProgress
		END

	END

END
GO
