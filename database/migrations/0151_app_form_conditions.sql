-- Run on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE (each has its own dbo.V4AppFormFields, 0017, 0094). Additive
-- and safe to re-run.
-- 2026-12-09 (the user: "The app form is not fully configurable ... There are some question linked with Yes and no ...
-- keep the provision for the same in App form"): new columns of the existing table:
--   WhenField  varchar(100)   a field of the Admin's own is asked only when this field (a yes/no or choice field of the
--   WhenEquals nvarchar(100)  same form) is answered WhenEquals (e.g. Yes); NULL = always asked
--   MaxLength  int            a text field of the Admin's own: most characters; NULL = 4000
--   MinValue   decimal(19,6)  a number field of the Admin's own: the smallest and largest answer; NULL = no limit
--   MaxValue   decimal(19,6)
-- MaxItems (0094) is now also stored for a standard photo field whose number of photos the Admin may change.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'WhenField') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD WhenField varchar(100) NULL;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'WhenEquals') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD WhenEquals nvarchar(100) NULL;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'MaxLength') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD MaxLength int NULL;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'MinValue') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD MinValue decimal(19,6) NULL;
GO
IF COL_LENGTH('dbo.V4AppFormFields', 'MaxValue') IS NULL
    ALTER TABLE dbo.V4AppFormFields ADD MaxValue decimal(19,6) NULL;
GO
