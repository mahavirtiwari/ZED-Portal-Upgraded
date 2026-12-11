-- 2026-12-11 (the user: "If there is no PO, no one can do any allotment. In fact, keep switch on/off in master admin"): main's automatic
-- allotment (FN_V4_AGENCY_ELIGIBLE, the ratings' picks, the facilitator branches) leaves out an agency without a purchase order for the
-- level while the Admin's rule is on (dbo.V4Settings 'Expenditure.PoRequired.Main'; missing = on, 'false' = off). The portal's own
-- lists read the same row (PoLimits.RequiredAsync); the Consultancy portal's rule is 'Expenditure.PoRequired.Consultancy' (C# only).
-- Run on ZEDCS_V2_LIVE after 0140 (others: nothing). Safe to re-run: the function's full body (0116 / 0140 re-create it on a re-run,
-- then this file again).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE' AND (OBJECT_ID(N'dbo.FN_V4_AGENCY_PO_STOPPED') IS NULL OR OBJECT_ID(N'dbo.V4Settings', N'U') IS NULL)
    THROW 50161, '0161 on ZEDCS_V2_LIVE needs migrations 0140 and dbo.V4Settings.', 1;
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_PO_STOPPED (@AgencyId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0116: the agency''s purchase orders for the level are used up (PoLimits: cases counted since the first PO, surveillance
    -- visits left out, plus the cases allotted and not finished). No PO = no limit (0161: stopped while the Admin rule is on).
    -- V4 0140: a PO ticked as a test record counts as if it were not there; a test agency (dbo.Users.IsTestRecord) has no room at
    -- all, so the facilitator ("Direct") branches, which ask only this function, never pick it either.
    DECLARE @Agency varchar(50) = LTRIM(RTRIM(@AgencyId)), @Cases int, @FirstPo datetime;
    IF EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Agency AND IsTestRecord = 1) RETURN 1;
    SELECT @Cases = SUM(Cases), @FirstPo = MIN(PoDate) FROM dbo.PurchaseOrders
    WHERE PartyId = @Agency AND Level = @Level AND ISNULL(IsTestRecord, 0) = 0;
    -- V4 0161 (2026-12-11, the user: "If there is no PO, no one can do any allotment"): no PO = stopped, unless the Admin turned the
    -- rule off (Admin -> Fees -> Expenditure rates; dbo.V4Settings ''Expenditure.PoRequired.Main'' = ''false'': no PO = no limit, as before).
    IF @FirstPo IS NULL
        RETURN CASE WHEN EXISTS (SELECT 1 FROM dbo.V4Settings WHERE SettingKey = ''Expenditure.PoRequired.Main''
                                 AND LTRIM(RTRIM(SettingValue)) = ''false'') THEN 0 ELSE 1 END;
    DECLARE @Used int = (SELECT COUNT(*) FROM dbo.MsmeCertifications C
                         WHERE LTRIM(RTRIM(C.ExpAgencyId)) = @Agency AND C.Certification = @Level AND C.ExpCountedOn >= @FirstPo
                           AND ISNULL(C.ExpCaseKind, '''') <> ''Surveillance'');
    DECLARE @Open int = (SELECT COUNT(*) FROM dbo.MsmeCertifications C
                         WHERE LTRIM(RTRIM(C.CertificationBodyUserId)) = @Agency AND C.Certification = @Level AND C.ExpCountedOn IS NULL
                           AND C.CertificationStatus BETWEEN 2 AND 98 AND C.CertificationStatus <> 16
                           AND NOT (C.CertificationStatus = 6 AND (NULLIF(LTRIM(RTRIM(C.DaCertificateNo)), '''') IS NOT NULL
                                    OR ISNULL(C.CertificationPhase, ''PENDING'') NOT IN (''PENDING'', ''REJECTED''))));
    RETURN CASE WHEN @Used + @Open >= ISNULL(@Cases, 0) THEN 1 ELSE 0 END;
END';
GO
