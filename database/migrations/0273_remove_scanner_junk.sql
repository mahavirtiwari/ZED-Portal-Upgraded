-- V4 0273: removes the rows a security scan of the old site left in two masters. Runs on ZEDCS_V2_LIVE. Safe to re-run.
-- 2026-12-24 (Admin audit; the user: "clear it"). On production that day: 488 incentives (all of type Common, all switched off) and
-- 652 categories. Only rows that match exactly are removed:
--   dbo.Incentives  switched off, no scheme, no dashboard card, and the details, ministry, contact person, web link and mobile
--                   number are all "1234" with the scanner's e-mail address test@altoromutual.com.
--   dbo.Categories  the code or the name starts with "1234" or is the scanner's own attack text, or both are empty; and no
--                   technology uses the category.
-- Everything else stays (the category "5678 Energy" is kept: a person may have typed it). The removed rows are kept as they were in
-- dbo.Incentives_Removed20261224 and dbo.Categories_Removed20261224; nothing reads those tables.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50273, '0273_remove_scanner_junk runs on ZEDCS_V2_LIVE only.', 1;
IF COL_LENGTH(N'dbo.Incentives', N'SchemeCode') IS NULL OR COL_LENGTH(N'dbo.Incentives', N'DashboardCard') IS NULL
    THROW 50273, 'Run the earlier incentive migrations first (dbo.Incentives.SchemeCode, DashboardCard).', 1;
GO
IF OBJECT_ID(N'dbo.Incentives_Removed20261224', N'U') IS NULL
    SELECT TOP (0) CAST(Id AS bigint) + 0 AS Id, IncentiveType, Incentive, Details, MinistryOrDepartment, ContactPerson, WebLink, Email,
           MobileNo, VideoLink, Document1, Document2, ApplicableForBronze, ApplicableForSilver, ApplicableForGold, ActiveStatus, OrderNo,
           GETDATE() AS RemovedOn
    INTO dbo.Incentives_Removed20261224 FROM dbo.Incentives;
IF OBJECT_ID(N'dbo.Categories_Removed20261224', N'U') IS NULL
    SELECT TOP (0) CAST(Id AS bigint) + 0 AS Id, CategoryCode, CategoryName, OrderNo, GETDATE() AS RemovedOn
    INTO dbo.Categories_Removed20261224 FROM dbo.Categories;
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @n int;
DELETE i
OUTPUT deleted.Id, deleted.IncentiveType, deleted.Incentive, deleted.Details, deleted.MinistryOrDepartment, deleted.ContactPerson,
       deleted.WebLink, deleted.Email, deleted.MobileNo, deleted.VideoLink, deleted.Document1, deleted.Document2, deleted.ApplicableForBronze,
       deleted.ApplicableForSilver, deleted.ApplicableForGold, deleted.ActiveStatus, deleted.OrderNo, GETDATE()
INTO dbo.Incentives_Removed20261224 (Id, IncentiveType, Incentive, Details, MinistryOrDepartment, ContactPerson, WebLink, Email, MobileNo,
       VideoLink, Document1, Document2, ApplicableForBronze, ApplicableForSilver, ApplicableForGold, ActiveStatus, OrderNo, RemovedOn)
FROM dbo.Incentives i
WHERE ISNULL(i.ActiveStatus, 0) = 0 AND i.SchemeCode IS NULL AND i.DashboardCard IS NULL
  AND i.Email = 'test@altoromutual.com' AND i.Details = '1234' AND i.MinistryOrDepartment = '1234' AND i.ContactPerson = '1234'
  AND i.WebLink = '1234' AND i.MobileNo = '1234';
SET @n = @@ROWCOUNT;
PRINT CONCAT('Incentives: ', @n, ' scanner row(s) removed.');

DELETE c
OUTPUT deleted.Id, deleted.CategoryCode, deleted.CategoryName, deleted.OrderNo, GETDATE()
INTO dbo.Categories_Removed20261224 (Id, CategoryCode, CategoryName, OrderNo, RemovedOn)
FROM dbo.Categories c
CROSS APPLY (SELECT LTRIM(RTRIM(ISNULL(c.CategoryCode, ''))) AS Code, LTRIM(RTRIM(ISNULL(c.CategoryName, ''))) AS Name) x
WHERE ((x.Code = '' AND x.Name = '')
    OR x.Code LIKE '1234%' OR x.Code LIKE '%AppScan%' OR x.Code LIKE '%<script>alert(%' OR x.Code LIKE '%jndi:ldap%'
    OR x.Name LIKE '1234%' OR x.Name LIKE '%AppScan%' OR x.Name LIKE '%<script>alert(%' OR x.Name LIKE '%jndi:ldap%')
  AND NOT EXISTS (SELECT 1 FROM dbo.Technologies t
                  WHERE x.Code <> '' AND CHARINDEX(',' + x.Code + '-', ',' + REPLACE(REPLACE(ISNULL(t.Categories, ''), ', ', ','), ' -', '-')) > 0);
SET @n = @@ROWCOUNT;
PRINT CONCAT('Categories: ', @n, ' scanner row(s) removed.');
GO
