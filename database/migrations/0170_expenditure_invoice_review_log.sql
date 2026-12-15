-- V4 0170 (2026-12-15, the user approved the fixes found by the invoice flow's end-to-end test: "Please go ahead with fixes").
-- The approval overwrote the return's remarks and an invoice kept no history. One column on the legacy invoices table:
--   dbo.ExpenditureInvoices.ReviewLog  nvarchar(max) NULL  every step of the invoice as a JSON array, oldest first:
--       {"step":"Uploaded","on":"2026-12-05T10:00:00Z","by":"...","invoiceNo":"MA/26-27/031","amount":495600}
--       {"step":"Returned","on":"...","by":"...","remarks":"Wrong GSTIN on the invoice"}
--       {"step":"Approved","on":"...","by":"...","remarks":null,"amount":495600}
--   NULL on the invoices uploaded before 0170 (the portal shows their upload and last review from the row itself).
-- Run on ZEDCS_V2_LIVE and ZED_CONSULTANT (agencies' and consultant organisations' invoices), after 0098.
-- Additive and safe to re-run.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT')
    THROW 50170, '0170 runs on ZEDCS_V2_LIVE and ZED_CONSULTANT.', 1;
GO
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT') AND OBJECT_ID(N'dbo.ExpenditureInvoices', N'U') IS NULL
    THROW 50170, '0170 needs dbo.ExpenditureInvoices (migration 0098).', 1;
GO
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT') AND COL_LENGTH(N'dbo.ExpenditureInvoices', N'ReviewLog') IS NULL
    ALTER TABLE dbo.ExpenditureInvoices ADD ReviewLog nvarchar(max) NULL;
GO
