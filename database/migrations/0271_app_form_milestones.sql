-- V4 0271: a handholding case's answers per milestone, and what the Admin asks at milestone 3 only. Runs on ZED_CONSULTANT
-- (after 0253 and 0270; 0253 writes SP_V4_PAID_COPY again on every deploy, so this one always follows it). Safe to re-run.
-- 2026-12-23 (the user: savings asked at milestone 3 for the case study; "Go ahead" to asking the units that have not started
-- milestone 3 yet too):
--  1. dbo.V4AppFormValues.Milestone int NOT NULL (default 0), part of the primary key: the consultant fills the basic information in
--     at milestones 1 and 3, and milestone 3's answers to the Admin's own fields replaced milestone 1's. The answers already there
--     (0) are of the last milestone whose basic information was sent (dbo.ConsultancyBasicInformation).
--  2. dbo.FN_V4_PAID_APP_FORMS_AT(@Milestone): the Admin's App Forms rows as a case keeps them, with the columns of 0270:
--     1 = without the rows asked at milestone 3 only, 3 = those rows only, 4 = the added sections such a field is in, 0 = every row.
--  3. dbo.SP_V4_PAID_COPY: a case takes the rows asked at milestone 3 only when its milestone 3 is paid; everything else is
--     its milestone 1 copy, as before.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_CONSULTANT'
    THROW 50271, '0271_app_form_milestones runs on ZED_CONSULTANT only.', 1;
IF COL_LENGTH(N'dbo.V4AppFormFields', N'Milestones') IS NULL OR COL_LENGTH(N'dbo.MsmeCertifications', N'PaidAppForms') IS NULL
    THROW 50271, 'Run 0253_paid_copy_consultancy and 0270 on ZED_CONSULTANT first.', 1;
GO
-- 1. The milestone of an answer.
IF COL_LENGTH(N'dbo.V4AppFormValues', N'Milestone') IS NULL
    ALTER TABLE dbo.V4AppFormValues ADD Milestone int NOT NULL CONSTRAINT DF_V4AppFormValues_Milestone DEFAULT 0;
GO
IF NOT EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
               WHERE i.name = N'PK_V4AppFormValues' AND i.object_id = OBJECT_ID(N'dbo.V4AppFormValues')
                 AND COL_NAME(ic.object_id, ic.column_id) = N'Milestone')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    ALTER TABLE dbo.V4AppFormValues DROP CONSTRAINT PK_V4AppFormValues;
    ALTER TABLE dbo.V4AppFormValues ADD CONSTRAINT PK_V4AppFormValues PRIMARY KEY (FormKey, ZedId, CertificationType, FieldKey, Milestone);
    COMMIT;
END
GO
UPDATE v SET Milestone = m.Milestone
FROM dbo.V4AppFormValues v
CROSS APPLY (SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.ConsultancyBasicInformation b WHERE b.ZedId = v.ZedId AND b.CertificationType = v.CertificationType
                                      AND b.NcCount = 3) THEN 3 ELSE 1 END AS Milestone) m
WHERE v.Milestone = 0
  AND NOT EXISTS (SELECT 1 FROM dbo.V4AppFormValues o WHERE o.FormKey = v.FormKey AND o.ZedId = v.ZedId AND o.CertificationType = v.CertificationType
                  AND o.FieldKey = v.FieldKey AND o.Milestone = m.Milestone);
GO
-- 2. The Admin's rows as a case keeps them.
CREATE OR ALTER FUNCTION dbo.FN_V4_PAID_APP_FORMS_AT (@Milestone int)
RETURNS nvarchar(max)
AS
BEGIN
    -- V4 0271: 1 = without the rows asked at milestone 3 only, 3 = those only, 4 = the added sections (of both milestones) that hold
    -- one of them, 0 = every row (Zed.Core AppFormFieldRow reads them).
    RETURN ISNULL((SELECT f.FormKey, f.FieldKey, f.Custom, f.Label, f.Help, f.Type, f.Required, f.Enabled, f.SortOrder, f.Section, f.OptionsJson,
                          f.Levels, f.NicSectors, f.NeedsVerification AS ValidationRequired, f.MaxItems, f.WhenField, f.WhenEquals, f.MaxLength,
                          f.MinValue, f.MaxValue, f.Milestones, f.CaseStudy, f.CaseStudyBetter, f.CaseStudyFigure
                   FROM dbo.V4AppFormFields f
                   WHERE @Milestone = 0 OR (@Milestone = 3 AND f.Milestones = '3') OR (@Milestone = 1 AND ISNULL(f.Milestones, '') <> '3')
                         OR (@Milestone = 4 AND f.Custom = 1 AND f.Type = 'section' AND ISNULL(f.Milestones, '') <> '3'
                             AND EXISTS (SELECT 1 FROM dbo.V4AppFormFields x WHERE x.FormKey = f.FormKey AND x.Milestones = '3' AND f.FieldKey = 'section:' + x.Section))
                   ORDER BY f.FormKey, f.FieldKey FOR JSON PATH), N'[]');
END
GO
-- 3. The copy, after every recorded payment of the case.
CREATE OR ALTER PROCEDURE dbo.SP_V4_PAID_COPY
    @ZedId varchar(50),
    @Certification varchar(50)
AS
BEGIN
    -- V4 0253: the case keeps what the Admin had set when it was paid (migration 0253's header). V4 0271: milestone 3's own fields.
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
    -- V4 0271: only what the Admin asks at milestone 3 alone is taken when milestone 3 is paid, and added to that copy.
    DECLARE @CertId int, @Nc int;
    SELECT TOP (1) @CertId = Id, @Nc = ISNULL(NcCount, 1) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;
    IF @CertId IS NULL RETURN;
    DECLARE @Earlier nvarchar(max), @EarlierNc int;
    SELECT TOP (1) @Earlier = p.PaidAppForms, @EarlierNc = ISNULL(p.NcCount, 1) FROM dbo.MsmeCertifications p
    WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.Id <> @CertId AND p.PaidAppForms IS NOT NULL
    ORDER BY CASE WHEN ISNULL(p.NcCount, 1) = @Nc THEN 0 ELSE 1 END, p.Id;
    IF @Earlier IS NULL
        SET @Earlier = dbo.FN_V4_PAID_APP_FORMS_AT(CASE WHEN @Nc >= 3 THEN 0 ELSE 1 END);
    ELSE IF @Nc = 3 AND @EarlierNc <> 3
    BEGIN
        -- The copy is read top to bottom and a later row of the same key wins: a section the case already has stays as it was paid.
        DECLARE @Sections nvarchar(max) = dbo.FN_V4_PAID_APP_FORMS_AT(4), @Last nvarchar(max) = dbo.FN_V4_PAID_APP_FORMS_AT(3);
        IF @Last <> N'[]'
            SET @Earlier = N'[' + CONCAT_WS(N',', NULLIF(SUBSTRING(@Sections, 2, LEN(@Sections) - 2), N''),
                                 NULLIF(SUBSTRING(@Earlier, 2, LEN(@Earlier) - 2), N''), SUBSTRING(@Last, 2, LEN(@Last) - 2)) + N']';
    END
    UPDATE c
    SET PaidSiteTour = COALESCE(c.PaidSiteTour, (SELECT TOP (1) p.PaidSiteTour FROM dbo.MsmeCertifications p WHERE p.ZedId = c.ZedId
                           AND p.Certification = c.Certification AND p.Id <> c.Id AND p.PaidSiteTour IS NOT NULL ORDER BY p.Id), dbo.FN_V4_PAID_SITE_TOUR()),
        PaidAppForms = ISNULL(c.PaidAppForms, @Earlier)
    FROM dbo.MsmeCertifications c
    WHERE c.Id = @CertId AND (c.PaidSiteTour IS NULL OR c.PaidAppForms IS NULL);
END
GO
