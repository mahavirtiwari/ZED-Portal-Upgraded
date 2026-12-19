-- Run on ZEDCS_V2_LIVE. Additive and safe to re-run.
-- 2026-12-19 (security review M-08): which partner API groups a partner (a row of dbo.ApiClientTokens) may call:
--   AllowedApiGroups   NULL or empty = every group (as before); otherwise the keys of
--                      Zed.Portal/Features/ExternalApi/PartnerApiGroups.cs, comma separated, e.g. 'udyami' for the Udyami
--                      Bharat portal or 'lookups' for a bank. The partner's secret and tokens are refused on the others.
-- The old site is not affected: SP_API_KEY_MAKER inserts with a column list (see 0027).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH('dbo.ApiClientTokens', 'AllowedApiGroups') IS NULL ALTER TABLE dbo.ApiClientTokens ADD AllowedApiGroups varchar(200) NULL;
GO
