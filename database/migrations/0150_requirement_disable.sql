-- Run on ZEDCS_V2_LIVE (after 0092, which this replaces SP_V4_CERTIFICATION_PAID of). Additive and safe to re-run.
-- 2026-12-09 (the user: "keep option to disable requirements also"): Questionnaire → a parameter's requirements can be disabled,
-- as parameters can (0092). A disabled requirement is left out of NEW applications only: the unit's own copy of the
-- questionnaire (MsmeRequirements / MsmeOptions / MsmeSubOptions / MsmeEvidences, made by the payment procedures) loses it
-- when the level is first paid. Applications already paid keep their copy, so their answers, scores and reports stay as
-- they are. A new column of the existing table: dbo.Requirements.IsDisabled (1 = disabled; NULL or 0 = in use).
-- The procedure keeps 0065's and 0092's markers (V4_0065, V4_0092), so their re-runs are recognised; a re-run of 0092 alone
-- would put back its version, and this file (run after it) puts this one back.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50150, '0150_requirement_disable runs on ZEDCS_V2_LIVE only.', 1;
GO
IF COL_LENGTH('dbo.Requirements', 'IsDisabled') IS NULL
    ALTER TABLE dbo.Requirements ADD IsDisabled bit NULL;
GO
CREATE OR ALTER PROCEDURE dbo.SP_V4_CERTIFICATION_PAID
    @ZedId varchar(50),
    @Certification varchar(50)
AS
BEGIN
    -- V4_0065: the payment flag of every V4 level (was ZED-X only, 0029).
    -- V4_0092: a first payment also leaves out the parameters the Admin disabled (whatever the unit's NIC sector).
    -- V4_0150: and the requirements the Admin disabled (dbo.Requirements.IsDisabled), unless all of a parameter's are.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo WHERE ZedId = @ZedId AND Certification = @Certification) RETURN;

    BEGIN TRANSACTION;
    IF @Certification = 'ZEDX'
        UPDATE dbo.Msme SET IsZEDXPaymentDone = 1 WHERE ZedId = @ZedId AND ISNULL(IsZEDXPaymentDone, 0) = 0;
    ELSE IF dbo.FN_V4_LEVEL_MODE(@Certification) IS NOT NULL AND @Certification NOT LIKE '%[^A-Za-z0-9]%'
        AND COL_LENGTH('dbo.Msme', 'Is' + @Certification + 'PaymentDone') IS NOT NULL
    BEGIN
        DECLARE @Flag sysname = QUOTENAME('Is' + LTRIM(RTRIM(@Certification)) + 'PaymentDone');
        DECLARE @Set nvarchar(max) = N'UPDATE dbo.Msme SET ' + @Flag + N' = 1 WHERE ZedId = @z AND ISNULL(' + @Flag + N', 0) = 0;';
        EXEC sys.sp_executesql @Set, N'@z varchar(50)', @z = @ZedId;
    END

    DECLARE @Nic varchar(10) = (SELECT TOP 1 LEFT(LTRIM(TwoDigitActivity), 2) FROM dbo.Msme WHERE ZedId = @ZedId);
    IF NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification)
    BEGIN
        DECLARE @NotApplicable TABLE (SectionCode varchar(50) PRIMARY KEY);
        INSERT INTO @NotApplicable (SectionCode)
        SELECT DISTINCT SectionCode FROM dbo.Sections
        WHERE SectionType = @Certification AND SectionCode IS NOT NULL
          AND (ISNULL(IsDisabled, 0) = 1
               OR (@Nic IS NOT NULL AND LEN(@Nic) = 2
                   AND NULLIF(LTRIM(RTRIM(NicSectors)), '') IS NOT NULL
                   AND CHARINDEX(',' + @Nic + ',', ',' + REPLACE(NicSectors, ' ', '') + ',') = 0));

        IF EXISTS (SELECT 1 FROM @NotApplicable)
        BEGIN
            DELETE e FROM dbo.MsmeEvidences e JOIN @NotApplicable n ON n.SectionCode = e.SectionCode WHERE e.ZedId = @ZedId AND e.SectionType = @Certification;
            DELETE s FROM dbo.MsmeSubOptions s JOIN @NotApplicable n ON n.SectionCode = s.SectionCode WHERE s.ZedId = @ZedId AND s.SectionType = @Certification;
            DELETE o FROM dbo.MsmeOptions o JOIN @NotApplicable n ON n.SectionCode = o.SectionCode WHERE o.ZedId = @ZedId AND o.SectionType = @Certification;
            DELETE r FROM dbo.MsmeRequirements r JOIN @NotApplicable n ON n.SectionCode = r.SectionCode WHERE r.ZedId = @ZedId AND r.SectionType = @Certification;
            DELETE m FROM dbo.MsmeSections m JOIN @NotApplicable n ON n.SectionCode = m.SectionCode WHERE m.ZedId = @ZedId AND m.SectionType = @Certification;
        END

        DECLARE @OffRequirements TABLE (SectionCode varchar(50) NOT NULL, RequirementCode varchar(50) NOT NULL, PRIMARY KEY (SectionCode, RequirementCode));
        INSERT INTO @OffRequirements (SectionCode, RequirementCode)
        SELECT DISTINCT LTRIM(RTRIM(SectionCode)), LTRIM(RTRIM(RequirementCode)) FROM dbo.Requirements
        WHERE SectionType = @Certification AND ISNULL(IsDisabled, 0) = 1 AND SectionCode IS NOT NULL AND RequirementCode IS NOT NULL;
        -- A parameter whose requirements are all disabled keeps them (the portal refuses that; the Admin disables the parameter).
        DELETE o FROM @OffRequirements o
        WHERE NOT EXISTS (SELECT 1 FROM dbo.Requirements r WHERE r.SectionType = @Certification AND LTRIM(RTRIM(r.SectionCode)) = o.SectionCode
                          AND ISNULL(r.IsDisabled, 0) = 0);
        IF EXISTS (SELECT 1 FROM @OffRequirements)
        BEGIN
            DELETE e FROM dbo.MsmeEvidences e JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(e.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(e.RequirementCode))
                WHERE e.ZedId = @ZedId AND e.SectionType = @Certification;
            DELETE s FROM dbo.MsmeSubOptions s JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(s.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(s.RequirementCode))
                WHERE s.ZedId = @ZedId AND s.SectionType = @Certification;
            DELETE p FROM dbo.MsmeOptions p JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(p.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(p.RequirementCode))
                WHERE p.ZedId = @ZedId AND p.SectionType = @Certification;
            DELETE r FROM dbo.MsmeRequirements r JOIN @OffRequirements o ON o.SectionCode = LTRIM(RTRIM(r.SectionCode)) AND o.RequirementCode = LTRIM(RTRIM(r.RequirementCode))
                WHERE r.ZedId = @ZedId AND r.SectionType = @Certification;
        END
    END
    COMMIT;
END
GO
