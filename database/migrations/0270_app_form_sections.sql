-- Run on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE (each has its own dbo.V4AppFormFields, 0017, 0151). Additive
-- and safe to re-run.
-- 2026-12-23 (the user: "I want to disable the highlighted section ... I want to add new section also", "in milestone 3, I want to
-- add some additional field ... Like savings from energy ... Those fields should be the part of final report of case study"): new
-- columns of the existing table. They are used on the forms with several sections (the handholding consultant app's).
--   Milestones      varchar(10)  a field or section of the Admin's own is asked at this handholding milestone only ('1' or '3');
--                                NULL = both
--   CaseStudy       varchar(20)  what the handholding case study does with the answer: 'saving' (rupees a year, added to the
--                                total) or 'compare' (before and after); NULL = nothing
--   CaseStudyBetter varchar(10)  'compare': the better way, 'lower' or 'higher'
--   CaseStudyFigure varchar(50)  'saving': the standard figure behind the saving (a column of ConsultancyBasicInformation)
-- A section the Admin changed or added is a row of the same table: FieldKey 'section:<key>', Type 'section', Custom 1 for an added
-- one, with Label, Help (a note for the consultant), Enabled, SortOrder and Milestones. The older portal code leaves such rows out.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'Milestones') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD Milestones varchar(10) NULL;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'CaseStudy') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD CaseStudy varchar(20) NULL;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'CaseStudyBetter') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD CaseStudyBetter varchar(10) NULL;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'CaseStudyFigure') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD CaseStudyFigure varchar(50) NULL;
GO
