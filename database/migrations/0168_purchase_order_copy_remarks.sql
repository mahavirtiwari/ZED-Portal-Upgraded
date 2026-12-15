-- V4 0168 (2026-12-15, the user approved the "Purchase orders" side panel design: "Please go ahead", with its two new optional
-- fields "PO copy (PDF)" and "Remarks", and "the same arrangement for other modules also"). Two columns on the legacy PO table:
--   dbo.PurchaseOrders.PoFile   nvarchar(400) NULL  the PO copy (PDF, up to 5 MB), the path under the portal's storage root
--                                                   (Uploads/PurchaseOrders/{party}/...); NULL = no copy uploaded
--   dbo.PurchaseOrders.Remarks  nvarchar(500) NULL  the master admin's remarks on the PO (e.g. the file no. of an amendment)
-- Run on ZEDCS_V2_LIVE and ZED_CONSULTANT (agencies' and consultant organisations' POs; Surveillance has none), after 0098.
-- Additive and safe to re-run.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT')
    THROW 50168, '0168 runs on ZEDCS_V2_LIVE and ZED_CONSULTANT.', 1;
GO
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT') AND OBJECT_ID(N'dbo.PurchaseOrders', N'U') IS NULL
    THROW 50168, '0168 needs dbo.PurchaseOrders (migration 0098).', 1;
GO
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT') AND COL_LENGTH(N'dbo.PurchaseOrders', N'PoFile') IS NULL
    ALTER TABLE dbo.PurchaseOrders ADD PoFile nvarchar(400) NULL;
GO
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT') AND COL_LENGTH(N'dbo.PurchaseOrders', N'Remarks') IS NULL
    ALTER TABLE dbo.PurchaseOrders ADD Remarks nvarchar(500) NULL;
GO
