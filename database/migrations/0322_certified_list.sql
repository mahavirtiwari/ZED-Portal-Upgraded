-- database\migrations\0322_certified_list.sql  (ZEDCS_V2_LIVE). Safe to re-run.
--
-- 2027-01-02 (rule 107): the public list of certified units. It must open at once with more than 10 lakh units, so each unit's line of the
-- list is kept ready in new columns of the legacy table dbo.Msme and read through two indexes. Nothing else reads or writes them.
--   PublicName             the unit's name in capitals, to search and sort by; NULL = the unit is not in the list
--   PublicLevel            level of the unit's current certificate
--   PublicStatus           Active, Suspended, Withdrawn, Expired
--   PublicReason           completed (surveillance not completed), cleared (surveillance not cleared); NULL = none known
--   PublicCertificationId  dbo.MsmeCertifications.Id of that certificate
--   PublicState, PublicDistrict   of the plant, else of the unit
--   PublicSector           NIC code (2 digits)
--   PublicSize             Micro, Small, Medium
--   PublicWords            its name and the names of its products in capitals, to search (one text: half the work of two)
--   PublicOwnProducts      1 = the unit gave them itself (no visit at its level)
-- A unit blocked because it has shifted (0326: BlockedOn, BlockReason) is not in the list; any other block leaves the certificate's own status.
-- dbo.SP_V4_CERTIFIED_LIST_REFRESH keeps them up to date: the portal runs it in small steps (CertifiedListService).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50322, '0322 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH('dbo.Msme', 'PublicName') IS NULL
    ALTER TABLE dbo.Msme ADD
        PublicName varchar(250) COLLATE Latin1_General_BIN2 NULL,
        PublicLevel varchar(50) NULL,
        PublicStatus varchar(10) NULL,
        PublicReason varchar(10) NULL,
        PublicCertificationId int NULL,
        PublicState varchar(100) NULL,
        PublicDistrict varchar(100) NULL,
        PublicSector varchar(2) NULL,
        PublicSize varchar(10) NULL,
        PublicWords varchar(1300) COLLATE Latin1_General_BIN2 NULL,
        PublicOwnProducts bit NULL;
GO
-- The list by name (a page is read straight from it) and the numbers of a filter.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Msme') AND name = 'IX_Msme_PublicList')
    CREATE INDEX IX_Msme_PublicList ON dbo.Msme (PublicName, ZedId)
        INCLUDE (PublicLevel, PublicStatus, PublicState, PublicDistrict, PublicSector, PublicSize, PublicWords, PublicOwnProducts);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Msme') AND name = 'IX_Msme_PublicNumbers')
    CREATE INDEX IX_Msme_PublicNumbers ON dbo.Msme (PublicLevel, PublicState, PublicDistrict) INCLUDE (PublicStatus, PublicSector, PublicSize);
-- The products of one case: both tables had no index on the unit.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.MsmeProducts') AND name = 'IX_MsmeProducts_ZedId')
    CREATE INDEX IX_MsmeProducts_ZedId ON dbo.MsmeProducts (ZedId, Certification);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.SaProducts') AND name = 'IX_SaProducts_ZedId')
    CREATE INDEX IX_SaProducts_ZedId ON dbo.SaProducts (ZedId, Certification);
-- The reason of a suspension or withdrawal, and the certificates changed since the last refresh.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.CertificationPhaseChangeHistory') AND name = 'IX_CertificationPhaseChangeHistory_ZedId')
    CREATE INDEX IX_CertificationPhaseChangeHistory_ZedId ON dbo.CertificationPhaseChangeHistory (ZedId, Certification);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.SurveillanceAutoMailHistory') AND name = 'IX_SurveillanceAutoMailHistory_ZedId')
    CREATE INDEX IX_SurveillanceAutoMailHistory_ZedId ON dbo.SurveillanceAutoMailHistory (ZedId, Certification) INCLUDE (MailType);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.MsmeCertifications') AND name = 'IX_MsmeCertifications_StatusDate')
    CREATE INDEX IX_MsmeCertifications_StatusDate ON dbo.MsmeCertifications (CertificationStatusDate) INCLUDE (ZedId);
GO
-- One step of the refresh: the next @Units units after @After (by ZED ID), or, with @Since, those whose certificate changed
-- or that were blocked as shifted since then.
-- Only units whose line changed are written. Answers the last ZED ID done, the units looked at and the units changed.
CREATE OR ALTER PROCEDURE dbo.SP_V4_CERTIFIED_LIST_REFRESH
    @After varchar(50) = '',
    @Units int = 2000,
    @Since datetime = NULL
AS
BEGIN
    -- Each statement starts from the units of this step and seeks the rest by ZED ID (FORCESEEK, LOOP JOIN, FORCE ORDER): left to itself,
    -- SQL Server at times reads a whole table for each unit, minutes instead of milliseconds.
    SET NOCOUNT ON;
    DECLARE @Today date = GETDATE();

    -- The columns of 0326 are read by SQL of their own: this script also runs where 0326 has not run yet.
    DECLARE @Blocks bit = CASE WHEN COL_LENGTH('dbo.Msme', 'BlockedOn') IS NOT NULL AND COL_LENGTH('dbo.Msme', 'BlockReason') IS NOT NULL THEN 1 ELSE 0 END;
    CREATE TABLE #B (ZedId varchar(50) NOT NULL);
    IF @Since IS NOT NULL AND @Blocks = 1
        EXEC sys.sp_executesql N'INSERT INTO #B (ZedId) SELECT M.ZedId FROM dbo.Msme M WHERE M.BlockedOn >= @Since AND M.BlockReason = ''SHIFTED'' AND M.ZedId IS NOT NULL;',
            N'@Since datetime', @Since = @Since;

    -- A unit is one ZED ID (of two rows with the same one, the first).
    CREATE TABLE #U (ZedId varchar(50) NOT NULL PRIMARY KEY, MsmeId int NOT NULL);
    IF @Since IS NULL
        INSERT INTO #U (ZedId, MsmeId)
        SELECT TOP (@Units) M.ZedId, MIN(M.MsmeId) FROM dbo.Msme M WHERE M.ZedId > @After GROUP BY M.ZedId ORDER BY M.ZedId;
    ELSE
        INSERT INTO #U (ZedId, MsmeId)
        SELECT TOP (@Units) M.ZedId, MIN(M.MsmeId) FROM dbo.Msme M
        WHERE M.ZedId > @After AND M.ZedId IN (
            SELECT LEFT(C.ZedId, CHARINDEX('_', C.ZedId + '_') - 1) FROM dbo.MsmeCertifications C WHERE C.CertificationStatusDate >= @Since
            UNION ALL
            SELECT LEFT(H.ZedId, CHARINDEX('_', H.ZedId + '_') - 1) FROM dbo.CertificationPhaseChangeHistory H WHERE H.ChangeDate >= @Since
            UNION ALL
            SELECT B.ZedId FROM #B B)
        GROUP BY M.ZedId ORDER BY M.ZedId;
    DECLARE @Seen int = @@ROWCOUNT, @Last varchar(50) = (SELECT MAX(ZedId) FROM #U);

    -- The certified records of each unit: its own, and the one kept while a level is renewed (ZedId_R_n). Never a rejected one (ZedId_D_n).
    CREATE TABLE #C (Unit varchar(50) NOT NULL, Kept bit NOT NULL, Id int NOT NULL, ZedId varchar(50) NOT NULL, Certification varchar(50) NOT NULL,
        AtVisit bit NOT NULL, Phase varchar(50) NOT NULL, CertifiedOn datetime NULL);
    INSERT INTO #C (Unit, Kept, Id, ZedId, Certification, AtVisit, Phase, CertifiedOn)
    SELECT X.Unit, X.Kept, X.Id, X.ZedId, LTRIM(RTRIM(X.Certification)), CASE WHEN X.CertificationStatus = 16 THEN 1 ELSE 0 END,
        UPPER(LTRIM(RTRIM(ISNULL(X.CertificationPhase, '')))), X.CertificationStatusDate
    FROM (SELECT U.ZedId AS Unit, CAST(0 AS bit) AS Kept, K.Id, K.ZedId, K.Certification, K.CertificationStatus, K.CertificationPhase, K.CertificationStatusDate, K.DaCertificateNo
          FROM #U U INNER JOIN dbo.MsmeCertifications K WITH (FORCESEEK) ON K.ZedId = U.ZedId
          UNION ALL
          SELECT U.ZedId, 1, K.Id, K.ZedId, K.Certification, K.CertificationStatus, K.CertificationPhase, K.CertificationStatusDate, K.DaCertificateNo
          FROM #U U INNER JOIN dbo.MsmeCertifications K WITH (FORCESEEK) ON K.ZedId BETWEEN U.ZedId + '_R_0' AND U.ZedId + '_R_9999999999') X
    WHERE ISNULL(X.Certification, '') <> '' AND (X.CertificationStatus = 16
        OR (X.CertificationStatus = 6 AND (X.DaCertificateNo IS NOT NULL OR ISNULL(X.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
    OPTION (LOOP JOIN, FORCE ORDER);

    -- The current one (CurrentCertificate.OrderSql): the highest level, the unit's own record before the kept one, then the newest.
    CREATE TABLE #N (Unit varchar(50) NOT NULL PRIMARY KEY, Id int NOT NULL, ZedId varchar(50) NOT NULL, Certification varchar(50) NOT NULL, AtVisit bit NOT NULL,
        Status varchar(10) NULL, Reason varchar(10) NULL, Products varchar(1000) COLLATE Latin1_General_BIN2 NULL);
    WITH R AS (
        SELECT C.*, T.ValidityMonths, ROW_NUMBER() OVER (PARTITION BY C.Unit ORDER BY
            ISNULL(T.OrderNo, CASE C.Certification WHEN 'ZEDX' THEN 40 WHEN 'Gold' THEN 30 WHEN 'Silver' THEN 20 ELSE 10 END) DESC, C.Kept, C.CertifiedOn DESC, C.Id DESC) AS No
        FROM #C C LEFT JOIN (SELECT SectionType, MAX(OrderNo) AS OrderNo, MAX(ValidityMonths) AS ValidityMonths FROM dbo.SectionTypes
            WHERE IsCertificationLevel = 1 GROUP BY SectionType) T ON T.SectionType = C.Certification
        WHERE T.SectionType IS NOT NULL OR C.Certification IN ('Bronze', 'Silver', 'Gold', 'ZEDX'))
    INSERT INTO #N (Unit, Id, ZedId, Certification, AtVisit, Status)
    SELECT Unit, Id, ZedId, Certification, AtVisit,
        -- The status shown (CertificateValidity.Status); an upgraded certificate is not in the list.
        CASE WHEN Phase = 'WITHDRAWN' THEN 'Withdrawn' WHEN Phase IN ('UPGRADED', 'GOLD CERTIFIED', 'SILVER CERTIFIED') THEN NULL
             WHEN DATEADD(MONTH, ISNULL(ValidityMonths, 36), CAST(CertifiedOn AS date)) < @Today THEN 'Expired' WHEN Phase = 'SUSPENDED' THEN 'Suspended' ELSE 'Active' END
    FROM R WHERE No = 1;

    -- Why suspended or withdrawn: the newest reason recorded with the phase, else the mail of the surveillance schedule.
    UPDATE N SET Reason = CASE WHEN H.Reason LIKE '%non-conformit%' OR H.Reason LIKE '%rejected%' THEN 'cleared' WHEN H.Reason LIKE '%surveillance%' THEN 'completed'
            WHEN NULLIF(LTRIM(H.Reason), '') IS NULL AND EXISTS (SELECT 1 FROM dbo.SurveillanceAutoMailHistory A WITH (FORCESEEK) WHERE A.ZedId = N.ZedId AND A.Certification = N.Certification
                AND (N.Status = 'Suspended' AND A.MailType IN ('SUSPENSION', 'SUSPENDED') OR N.Status = 'Withdrawn' AND A.MailType IN ('WITHDRAWAL', 'WITHDRAWN'))) THEN 'completed' END
    FROM #N N OUTER APPLY (SELECT TOP (1) P.Reason FROM dbo.CertificationPhaseChangeHistory P WITH (FORCESEEK)
        WHERE P.ZedId = N.ZedId AND P.Certification = N.Certification AND P.NewPhase = UPPER(N.Status) ORDER BY P.ChangeDate DESC, P.Id DESC) H
    WHERE N.Status IN ('Suspended', 'Withdrawn');

    -- The products the pop-up shows: the assessor's at a visit (onsite dbo.SaProducts, remote the Sa... columns), else the unit's own.
    UPDATE N SET Products = P.Names
    FROM #N N CROSS APPLY (SELECT LEFT(STRING_AGG(CAST(UPPER(X.Name) AS varchar(max)), '|'), 1000) AS Names FROM (
        SELECT LTRIM(RTRIM(S.ProductName)) AS Name FROM dbo.SaProducts S WITH (FORCESEEK) WHERE N.AtVisit = 1 AND S.ZedId = N.ZedId AND S.Certification = N.Certification AND ISNULL(S.NcCount, 0) = 0
        UNION
        SELECT LTRIM(RTRIM(D.ProductName)) FROM dbo.MsmeProducts D WITH (FORCESEEK) WHERE D.ZedId = N.ZedId AND D.Certification = N.Certification AND ISNULL(D.NcCount, 0) = 0
            AND (N.AtVisit = 0 OR COALESCE(NULLIF(D.SaProductPhoto, ''), NULLIF(D.SaProductDescriptionPhoto, ''), NULLIF(D.SaDomesticCustomers, ''), NULLIF(D.SaInternationalCustomers, ''),
                NULLIF(D.SaManufacturingCapacityValue, ''), NULLIF(D.SaMonthlyUtilizationValue, '')) IS NOT NULL)) X WHERE X.Name <> '') P
    WHERE N.Status IS NOT NULL;

    -- The units the old counters left out as test units are not certified units either.
    UPDATE N SET Status = NULL FROM #N N INNER JOIN dbo.MsmeBasicInformation B ON B.ZedId = N.Unit
    WHERE B.UdyogAadharNo IN ('UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915');

    -- A unit that has shifted: its certificate is not valid at the address on it.
    IF @Blocks = 1
        EXEC sys.sp_executesql N'UPDATE N SET Status = NULL FROM #N N INNER JOIN dbo.Msme M WITH (FORCESEEK) ON M.ZedId = N.Unit
            WHERE M.BlockedOn IS NOT NULL AND M.BlockReason = ''SHIFTED'' OPTION (LOOP JOIN, FORCE ORDER);';

    UPDATE M SET PublicName = V.Name, PublicLevel = V.Level, PublicStatus = V.Status, PublicReason = V.Reason, PublicCertificationId = V.Id, PublicState = V.State,
        PublicDistrict = V.District, PublicSector = V.Sector, PublicSize = V.Size, PublicWords = V.Words, PublicOwnProducts = V.Own
    FROM #U U INNER JOIN dbo.Msme M WITH (FORCESEEK) ON M.ZedId = U.ZedId LEFT JOIN #N N ON N.Unit = U.ZedId AND M.MsmeId = U.MsmeId
    CROSS APPLY (SELECT CASE WHEN N.Status IS NOT NULL AND NULLIF(LTRIM(M.EnterpriseName), '') IS NOT NULL THEN 1 ELSE 0 END AS Listed) L
    CROSS APPLY (SELECT
        CASE WHEN L.Listed = 1 THEN UPPER(LTRIM(RTRIM(M.EnterpriseName))) COLLATE Latin1_General_BIN2 END AS Name,
        CASE WHEN L.Listed = 1 THEN N.Certification END AS Level, CASE WHEN L.Listed = 1 THEN N.Status END AS Status,
        CASE WHEN L.Listed = 1 THEN N.Reason END AS Reason, CASE WHEN L.Listed = 1 THEN N.Id END AS Id,
        CASE WHEN L.Listed = 1 THEN UPPER(COALESCE(NULLIF(LTRIM(RTRIM(M.PStateName)), ''), NULLIF(LTRIM(RTRIM(M.StateName)), ''))) END AS State,
        CASE WHEN L.Listed = 1 THEN UPPER(COALESCE(NULLIF(LTRIM(RTRIM(M.PDistrictName)), ''), NULLIF(LTRIM(RTRIM(M.DistrictName)), ''))) END AS District,
        CASE WHEN L.Listed = 1 AND LTRIM(M.TwoDigitActivity) LIKE '[0-9][0-9]%' THEN LEFT(LTRIM(M.TwoDigitActivity), 2) END AS Sector,
        CASE WHEN L.Listed = 1 THEN NULLIF(LTRIM(RTRIM(M.EnterpriseType)), '') END AS Size,
        CASE WHEN L.Listed = 1 THEN UPPER(LTRIM(RTRIM(M.EnterpriseName))) COLLATE Latin1_General_BIN2 + ISNULL('|' + N.Products COLLATE Latin1_General_BIN2, '') END AS Words, CASE WHEN L.Listed = 1 THEN CAST(1 - N.AtVisit AS bit) END AS Own) V
    WHERE EXISTS (SELECT V.Name, V.Level, V.Status, V.Reason, V.Id, V.State, V.District, V.Sector, V.Size, V.Words, V.Own
        EXCEPT SELECT M.PublicName, M.PublicLevel, M.PublicStatus, M.PublicReason, M.PublicCertificationId, M.PublicState, M.PublicDistrict, M.PublicSector, M.PublicSize,
            M.PublicWords, M.PublicOwnProducts)
    OPTION (LOOP JOIN, FORCE ORDER);

    SELECT @Last AS LastZedId, @Seen AS Seen, @@ROWCOUNT AS Changed;
END;
GO
