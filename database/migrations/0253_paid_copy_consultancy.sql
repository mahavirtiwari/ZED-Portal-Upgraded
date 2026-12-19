-- V4 0253: handholding cases keep the Admin's settings of their payment. Runs on ZED_CONSULTANT (after 0039, 0113, 0151).
-- 2026-12-19 (the user: "Whatever I am adding in between will not be applicable for the application paid. It will be applicable to
-- the new ones", for parameters, requirements, checkpoints, action items, evidences, site tour sections and app forms): an
-- application keeps what the Admin had set when it was PAID; the Admin's changes after that apply to applications paid later.
-- The parameters, requirements, checkpoints and evidences were already the unit's copy made at payment (0092, 0150); still read
-- live were a checkpoint's actions needed (dbo.Options.ActionsNeeded), the checkpoint each evidence belongs to
-- (dbo.Evidences.OptionCode, 0034), the site tour sections (dbo.V4Settings 'SiteTour.Sections') and the App Forms fields
-- (dbo.V4AppFormFields). Additive and safe to re-run (columns when missing, CREATE OR ALTER, the backfill once).
--
--  1. New nullable columns of the existing tables (the unit's copy of the questionnaire, made by the payment procedures, and the
--     case's record):
--       dbo.MsmeOptions.PaidActionsNeeded nvarchar(max)  the checkpoint's actions needed (dbo.Options.ActionsNeeded; '' = none);
--       dbo.MsmeEvidences.PaidOptionCode  varchar(50)    the checkpoint the evidence belongs to (dbo.Evidences.OptionCode;
--                                                        '' = the whole requirement);
--       dbo.MsmeCertifications.PaidSiteTour nvarchar(max) the Admin's site tour sections (dbo.V4Settings 'SiteTour.Sections', JSON;
--                                                        '[]' = the standard sections);
--       dbo.MsmeCertifications.PaidAppForms nvarchar(max) the Admin's App Forms rows (dbo.V4AppFormFields as JSON; '[]' = none).
--     NULL = no copy (a row written by a path that does not copy, or before this migration): the portal reads the Admin's now.
--     The names are new on these tables so the legacy procedures' unqualified columns (ActionsNeeded, OptionCode) stay unambiguous.
--  2. dbo.SP_V4_PAID_COPY @ZedId, @Certification: fills what has no copy yet. A checkpoint / evidence row takes the case's own
--     earlier copy of the same checkpoint / evidence first (the rows an NC round or a later milestone copies), so a case keeps
--     one set of values; the case's newest record of the level takes the site tour sections and App Forms rows once.
--     The Consultancy questionnaire (its own copy, 0113), site tour sections (the consultant app's milestone 1 and 3 visits)
--     and App Forms; run by Zed.Portal ConsultancyParameters after every milestone payment. The site tour and App Forms are
--     taken at the first milestone payment and kept; a later milestone's questionnaire rows take the case's milestone 1 copy.
--  3. Once: every case already paid (a payment row of its level) gets a copy of the Admin's settings now.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_CONSULTANT'
    THROW 50253, '0253_paid_copy_consultancy runs on ZED_CONSULTANT only.', 1;
IF COL_LENGTH(N'dbo.Options', N'ActionsNeeded') IS NULL OR COL_LENGTH(N'dbo.Evidences', N'OptionCode') IS NULL OR COL_LENGTH(N'dbo.V4AppFormFields', N'WhenField') IS NULL
    THROW 50253, 'Run 0113 and 0151 on ZED_CONSULTANT first.', 1;
GO
-- 1. The columns.
IF COL_LENGTH(N'dbo.MsmeOptions', N'PaidActionsNeeded') IS NULL
    ALTER TABLE dbo.MsmeOptions ADD PaidActionsNeeded nvarchar(max) NULL;
IF COL_LENGTH(N'dbo.MsmeEvidences', N'PaidOptionCode') IS NULL
    ALTER TABLE dbo.MsmeEvidences ADD PaidOptionCode varchar(50) NULL;
IF COL_LENGTH(N'dbo.MsmeCertifications', N'PaidSiteTour') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD PaidSiteTour nvarchar(max) NULL;
IF COL_LENGTH(N'dbo.MsmeCertifications', N'PaidAppForms') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD PaidAppForms nvarchar(max) NULL;
GO

-- ---------------------------------------------------------------------------------------------------------
-- The Admin's App Forms rows (dbo.V4AppFormFields, as Zed.Core AppFormFieldRow reads them) and site tour sections
--  (dbo.V4Settings 'SiteTour.Sections'; none = the standard sections) as a case keeps them.
-- ---------------------------------------------------------------------------------------------------------
CREATE OR ALTER FUNCTION dbo.FN_V4_PAID_APP_FORMS ()
RETURNS nvarchar(max)
AS
BEGIN
    -- V4 0253: every row of every form; the case's level and NIC sector are applied when a form is read, as for the rows now.
    RETURN ISNULL((SELECT f.FormKey, f.FieldKey, f.Custom, f.Label, f.Help, f.Type, f.Required, f.Enabled, f.SortOrder, f.Section, f.OptionsJson,
                          f.Levels, f.NicSectors, f.NeedsVerification AS ValidationRequired, f.MaxItems, f.WhenField, f.WhenEquals, f.MaxLength,
                          f.MinValue, f.MaxValue
                   FROM dbo.V4AppFormFields f ORDER BY f.FormKey, f.FieldKey FOR JSON PATH), N'[]');
END
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_PAID_SITE_TOUR ()
RETURNS nvarchar(max)
AS
BEGIN
    -- V4 0253: the Admin's list as saved (the case's level and NIC sector are applied when it is read); '[]' = the standard sections.
    RETURN ISNULL((SELECT TOP (1) NULLIF(LTRIM(RTRIM(SettingValue)), N'') FROM dbo.V4Settings WHERE SettingKey = 'SiteTour.Sections'), N'[]');
END
GO
-- ---------------------------------------------------------------------------------------------------------
-- 2. The copy, after every recorded payment of the case (see the header). Only what has no copy yet is copied.
-- ---------------------------------------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE dbo.SP_V4_PAID_COPY
    @ZedId varchar(50),
    @Certification varchar(50)
AS
BEGIN
    -- V4 0253: the case keeps what the Admin had set when it was paid (migration 0253's header).
    SET NOCOUNT ON;
    SET @ZedId = LTRIM(RTRIM(@ZedId));
    SET @Certification = LTRIM(RTRIM(@Certification));
    IF ISNULL(@ZedId, '') = '' OR ISNULL(@Certification, '') = '' RETURN;

    -- Each checkpoint's actions needed: the case's own earlier copy of the same checkpoint (an earlier milestone's or NC round's
    -- rows), else the questionnaire's checkpoint (matched within the requirement as the portal reads it: id and text, text, id, number).
    UPDATE x SET PaidActionsNeeded = COALESCE(s.PaidActionsNeeded, m.ActionsNeeded, N'')
    FROM dbo.MsmeOptions x
    OUTER APPLY (SELECT TOP (1) c.PaidActionsNeeded FROM dbo.MsmeOptions c
        WHERE c.ZedId = x.ZedId AND c.SectionType = x.SectionType AND LTRIM(RTRIM(c.SectionCode)) = LTRIM(RTRIM(x.SectionCode))
          AND LTRIM(RTRIM(c.RequirementCode)) = LTRIM(RTRIM(x.RequirementCode)) AND LTRIM(RTRIM(c.OptionCode)) = LTRIM(RTRIM(x.OptionCode))
          AND c.PaidActionsNeeded IS NOT NULL
        ORDER BY ISNULL(c.NcCount, 0), c.Id) s
    OUTER APPLY (SELECT TOP (1) o.ActionsNeeded FROM dbo.Options o
        WHERE s.PaidActionsNeeded IS NULL AND o.SectionType = x.SectionType AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(x.SectionCode))
          AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(x.RequirementCode))
          AND (o.Id = x.OptionId OR o.OptionName = x.OptionName OR LTRIM(RTRIM(o.OptionCode)) = LTRIM(RTRIM(x.OptionCode)))
        ORDER BY CASE WHEN o.Id = x.OptionId AND o.OptionName = x.OptionName THEN 0 WHEN o.OptionName = x.OptionName THEN 1
                      WHEN o.Id = x.OptionId THEN 2 ELSE 3 END) m
    WHERE x.ZedId = @ZedId AND x.SectionType = @Certification AND x.PaidActionsNeeded IS NULL;

    -- Each evidence's checkpoint ('' = of the whole requirement): the case's earlier copy of the same evidence, else the questionnaire's.
    UPDATE x SET PaidOptionCode = COALESCE(s.PaidOptionCode, LTRIM(RTRIM(m.OptionCode)), '')
    FROM dbo.MsmeEvidences x
    OUTER APPLY (SELECT TOP (1) c.PaidOptionCode FROM dbo.MsmeEvidences c
        WHERE c.ZedId = x.ZedId AND c.SectionType = x.SectionType AND LTRIM(RTRIM(c.SectionCode)) = LTRIM(RTRIM(x.SectionCode))
          AND LTRIM(RTRIM(c.RequirementCode)) = LTRIM(RTRIM(x.RequirementCode)) AND c.EvidenceName = x.EvidenceName
          AND c.PaidOptionCode IS NOT NULL
        ORDER BY ISNULL(c.NcCount, 0), c.Id) s
    OUTER APPLY (SELECT TOP (1) e.OptionCode FROM dbo.Evidences e
        WHERE s.PaidOptionCode IS NULL AND e.SectionType = x.SectionType AND LTRIM(RTRIM(e.SectionCode)) = LTRIM(RTRIM(x.SectionCode))
          AND LTRIM(RTRIM(e.RequirementCode)) = LTRIM(RTRIM(x.RequirementCode))
          AND (e.Id = x.EvidenceId OR e.EvidenceName = x.EvidenceName)
        ORDER BY CASE WHEN e.Id = x.EvidenceId AND e.EvidenceName = x.EvidenceName THEN 0
                      WHEN e.EvidenceCode = x.EvidenceCode AND e.EvidenceName = x.EvidenceName THEN 1
                      WHEN e.Id = x.EvidenceId THEN 2 ELSE 3 END) m
    WHERE x.ZedId = @ZedId AND x.SectionType = @Certification AND x.PaidOptionCode IS NULL;

    -- The case's record (the newest of its level: each milestone has one): its site tour sections and App Forms rows, kept once
    -- taken; a later milestone's record takes the case's earlier copy (milestone 1's), so the case keeps one set.
    DECLARE @CertId int = (SELECT TOP (1) Id FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC);
    IF @CertId IS NOT NULL
        UPDATE c
        SET PaidSiteTour = COALESCE(c.PaidSiteTour, (SELECT TOP (1) p.PaidSiteTour FROM dbo.MsmeCertifications p WHERE p.ZedId = c.ZedId
                               AND p.Certification = c.Certification AND p.Id <> c.Id AND p.PaidSiteTour IS NOT NULL ORDER BY p.Id), dbo.FN_V4_PAID_SITE_TOUR()),
            PaidAppForms = COALESCE(c.PaidAppForms, (SELECT TOP (1) p.PaidAppForms FROM dbo.MsmeCertifications p WHERE p.ZedId = c.ZedId
                               AND p.Certification = c.Certification AND p.Id <> c.Id AND p.PaidAppForms IS NOT NULL ORDER BY p.Id), dbo.FN_V4_PAID_APP_FORMS())
        FROM dbo.MsmeCertifications c
        WHERE c.Id = @CertId AND (c.PaidSiteTour IS NULL OR c.PaidAppForms IS NULL);
END
GO

-- ---------------------------------------------------------------------------------------------------------
-- 3. Once (extended property V4_0253_PaidCopy on dbo.MsmeCertifications): the applications already paid get a copy of the
--    Admin's settings now (there is no history of earlier ones). Here the cases with a payment
--    row of their level.
--    In batches; a run cut short goes on where it stopped (only rows without a copy are written).
-- ---------------------------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.MsmeCertifications') AND minor_id = 0
               AND name = N'V4_0253_PaidCopy')
BEGIN
    DECLARE @n int = 1, @options int = 0, @evidences int = 0, @cases int = 0;
    WHILE @n > 0
    BEGIN
        UPDATE TOP (20000) x SET PaidActionsNeeded = COALESCE(m.ActionsNeeded, N'')
        FROM dbo.MsmeOptions x
        OUTER APPLY (SELECT TOP (1) o.ActionsNeeded FROM dbo.Options o
            WHERE o.SectionType = x.SectionType AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(x.SectionCode))
              AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(x.RequirementCode))
              AND (o.Id = x.OptionId OR o.OptionName = x.OptionName OR LTRIM(RTRIM(o.OptionCode)) = LTRIM(RTRIM(x.OptionCode)))
            ORDER BY CASE WHEN o.Id = x.OptionId AND o.OptionName = x.OptionName THEN 0 WHEN o.OptionName = x.OptionName THEN 1
                          WHEN o.Id = x.OptionId THEN 2 ELSE 3 END) m
        WHERE x.PaidActionsNeeded IS NULL
          AND EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo p WHERE p.ZedId = x.ZedId AND p.Certification = x.SectionType);
        SET @n = @@ROWCOUNT;
        SET @options += @n;
    END
    SET @n = 1;
    WHILE @n > 0
    BEGIN
        UPDATE TOP (20000) x SET PaidOptionCode = COALESCE(LTRIM(RTRIM(m.OptionCode)), '')
        FROM dbo.MsmeEvidences x
        OUTER APPLY (SELECT TOP (1) e.OptionCode FROM dbo.Evidences e
            WHERE e.SectionType = x.SectionType AND LTRIM(RTRIM(e.SectionCode)) = LTRIM(RTRIM(x.SectionCode))
              AND LTRIM(RTRIM(e.RequirementCode)) = LTRIM(RTRIM(x.RequirementCode))
              AND (e.Id = x.EvidenceId OR e.EvidenceName = x.EvidenceName)
            ORDER BY CASE WHEN e.Id = x.EvidenceId AND e.EvidenceName = x.EvidenceName THEN 0
                          WHEN e.EvidenceCode = x.EvidenceCode AND e.EvidenceName = x.EvidenceName THEN 1
                          WHEN e.Id = x.EvidenceId THEN 2 ELSE 3 END) m
        WHERE x.PaidOptionCode IS NULL
          AND EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo p WHERE p.ZedId = x.ZedId AND p.Certification = x.SectionType);
        SET @n = @@ROWCOUNT;
        SET @evidences += @n;
    END
    DECLARE @tour nvarchar(max) = dbo.FN_V4_PAID_SITE_TOUR(), @forms nvarchar(max) = dbo.FN_V4_PAID_APP_FORMS();
    SET @n = 1;
    WHILE @n > 0
    BEGIN
        UPDATE TOP (20000) c SET PaidSiteTour = ISNULL(c.PaidSiteTour, @tour), PaidAppForms = ISNULL(c.PaidAppForms, @forms)
        FROM dbo.MsmeCertifications c
        WHERE (c.PaidSiteTour IS NULL OR c.PaidAppForms IS NULL)
          AND EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo p WHERE p.ZedId = c.ZedId AND p.Certification = c.Certification);
        SET @n = @@ROWCOUNT;
        SET @cases += @n;
    END
    EXEC sys.sp_addextendedproperty @name = N'V4_0253_PaidCopy',
        @value = N'Applications paid before migration 0253 got a copy of the Admin''s settings then (actions needed, evidence ties, site tour, App Forms)',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeCertifications';
    PRINT CONCAT(DB_NAME(), N': 0253 copied the Admin''s settings into ', @cases, N' applications (', @options, N' checkpoints, ', @evidences, N' evidences).');
END
ELSE
    PRINT CONCAT(DB_NAME(), N': 0253 applications already paid were given their copy before.');
GO
