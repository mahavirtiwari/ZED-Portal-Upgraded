-- V4 0180 (2026-12-15, the user: "In system admin Validation required is checked which is for exemption of that respective
-- parameter and should be decided by assessor during desktop verification. The same is missing"). Runs on ZEDCS_V2_LIVE and
-- ZED_SURVEILLANCE. Data only (no column, no procedure); the copy is made by the first run only, so a re-run changes nothing.
--
-- The payment copies the questionnaire's evidences to the unit (dbo.Evidences -> dbo.MsmeEvidences, legacy procedures), with
-- their "Validation required" tick (ValidationRequired). A tick the Admin gave after a unit paid never reached its copy, so the
-- desktop assessor saw no validation for that evidence and the parameter offered no exemption. From now on the Admin's save
-- copies the tick to the first-round evidences of every case whose desktop verification is not final-submitted yet (the latest
-- dbo.MsmeCertifications row of the unit and level below status 4), matched by level + parameter + requirement + evidence name
-- as dbo.Evidences.AskInApp is (0132: the save renumbers evidence codes). This migration does the same once for the cases open now.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50180, '0180 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'dbo.MsmeEvidences') AND name = N'V4_0180_ValidationSync')
BEGIN
    UPDATE X SET X.ValidationRequired = ISNULL(E.ValidationRequired, 0)
    FROM dbo.MsmeEvidences X
    JOIN dbo.Evidences E ON E.SectionType = X.SectionType AND LTRIM(RTRIM(E.SectionCode)) = LTRIM(RTRIM(X.SectionCode))
        AND LTRIM(RTRIM(E.RequirementCode)) = LTRIM(RTRIM(X.RequirementCode)) AND LTRIM(RTRIM(E.EvidenceName)) = LTRIM(RTRIM(X.EvidenceName))
    WHERE ISNULL(X.NcCount, 0) = 0
      AND ISNULL(X.ValidationRequired, 0) <> ISNULL(E.ValidationRequired, 0)
      AND EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId = X.ZedId AND C.Certification = X.SectionType AND C.CertificationStatus < 4
                  AND C.Id = (SELECT MAX(C2.Id) FROM dbo.MsmeCertifications C2 WHERE C2.ZedId = X.ZedId AND C2.Certification = X.SectionType));
    PRINT CONCAT(DB_NAME(), N': Validation required copied to ', @@ROWCOUNT, N' evidence(s) of open cases.');
    EXEC sys.sp_addextendedproperty @name = N'V4_0180_ValidationSync', @value = N'Validation required copied to open cases, migration 0180',
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeEvidences';
END
ELSE
    PRINT CONCAT(DB_NAME(), N': 0180 already applied.');
GO
