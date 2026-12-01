-- database\migrations\0121_case_history_backfill.sql  (ZEDCS_V2_LIVE and ZED_SURVEILLANCE). Data only, safe to re-run.
--
-- 2026-12-01 (the user, ZED ID History of ZEDM000023: "when case send back to assessor is not recorded. Check in all history
-- section"): every history view reads dbo.MsmeHistory, but three decisions were written only to dbo.BackendChangesHistory, which
-- no page reads:
--   'Send back from QC to Assessor'                              the agency's send back from its quality check (status 5 / 15,
--                                                                SP_MONITORING_SEND_BACK_TO_ASSESSOR); the remarks are on
--                                                                dbo.AssessorComments (AssessmentType 'SB', same moment)
--   'Revert to Agency for Reallocation by reset the assessment'  the Master Admin's send back to the agency for re-allocation
--                                                                (SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION, main)
--   'One Step back to Assessor in NC'                            the Master Admin's NC step back (SP_MOVING_ONE_STEP_BACK_OF_NC)
-- From today the portal writes their MsmeHistory line itself, with who acted and the remarks (CaseHistory.cs). This copies the
-- earlier ones into dbo.MsmeHistory at their own date, with the StatusType the portal now writes. A line is skipped when the unit
-- already has one of that StatusType within a minute (the portal's own line, or this script's on an earlier run), also under
-- the unit's archived IDs (ZedId_D_…, ZedId_STEPBACK), so a re-run adds nothing. The procedures did not record who acted.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50121, '0121 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
IF OBJECT_ID(N'dbo.MsmeHistory', N'U') IS NULL OR OBJECT_ID(N'dbo.BackendChangesHistory', N'U') IS NULL OR OBJECT_ID(N'dbo.AssessorComments', N'U') IS NULL
    THROW 50121, 'dbo.MsmeHistory, dbo.BackendChangesHistory or dbo.AssessorComments is missing.', 1;
GO
DECLARE @added int;

WITH B AS (
    -- One line per decision (the step back procedure writes its line twice).
    SELECT ZedId, CertificationType, StatusType, MIN(CreatedDate) AS CreatedDate, MIN(Descrip) AS Descrip
    FROM dbo.BackendChangesHistory
    WHERE StatusType IN ('Send back from QC to Assessor', 'Revert to Agency for Reallocation by reset the assessment', 'One Step back to Assessor in NC')
      AND ZedId IS NOT NULL AND CreatedDate IS NOT NULL
    GROUP BY ZedId, CertificationType, StatusType, CONVERT(char(16), CreatedDate, 120)
), M AS (
    SELECT B.ZedId, B.CertificationType, B.CreatedDate,
           CASE B.StatusType WHEN 'Send back from QC to Assessor' THEN 'Agency Send back to Assessor'
                             WHEN 'One Step back to Assessor in NC' THEN 'MasterAdmin NC Step Back'
                             ELSE 'MasterAdmin Send back to Agency for Reallocation' END AS NewType,
           CASE B.StatusType
               WHEN 'Send back from QC to Assessor' THEN CONCAT('Sent back to the assessor from the agency''s quality check.',
                   CASE WHEN NULLIF(LTRIM(RTRIM(R.AssessorRemarks)), '') IS NOT NULL
                        THEN CONCAT(' Remarks: ', REPLACE(REPLACE(LTRIM(RTRIM(R.AssessorRemarks)), CHAR(13), ''), CHAR(10), ' ')) END)
               WHEN 'One Step back to Assessor in NC' THEN CONCAT('Non-conformance round withdrawn by the Master Admin (',
                   LTRIM(RTRIM(B.Descrip)), ').')
               ELSE 'Site assessment sent back to the agency for re-allocation by the Master Admin; the site assessors were released.'
           END AS Descrip
    FROM B
    OUTER APPLY (SELECT TOP (1) A.AssessorRemarks FROM dbo.AssessorComments A
                 WHERE B.StatusType = 'Send back from QC to Assessor' AND A.AssessmentType = 'SB'
                   AND (A.ZedId = B.ZedId OR A.ZedId LIKE B.ZedId + '[_]%') AND A.Certification = B.CertificationType
                   AND A.CertificationStatusDate BETWEEN DATEADD(SECOND, -60, B.CreatedDate) AND DATEADD(SECOND, 60, B.CreatedDate)
                 ORDER BY ABS(DATEDIFF(MILLISECOND, A.CertificationStatusDate, B.CreatedDate))) R
)
INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
SELECT M.ZedId, LEFT(M.Descrip, 2000), M.CreatedDate, M.CertificationType, M.NewType
FROM M
WHERE NOT EXISTS (SELECT 1 FROM dbo.MsmeHistory H
                  WHERE (H.ZedId = M.ZedId OR H.ZedId LIKE M.ZedId + '[_]%') AND H.CertificationType = M.CertificationType
                    AND H.StatusType = M.NewType
                    AND H.CreatedDate BETWEEN DATEADD(SECOND, -60, M.CreatedDate) AND DATEADD(SECOND, 60, M.CreatedDate));
SET @added = @@ROWCOUNT;
PRINT CONCAT(N'0121: ', @added, N' send back / re-allocation / NC step back line(s) added to dbo.MsmeHistory on ', DB_NAME(), N'.');

DECLARE @note nvarchar(200) = CONCAT(N'Run ', CONVERT(nvarchar(19), SYSDATETIME(), 120), N': ', @added, N' added');
IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'dbo.MsmeHistory') AND name = N'V4_0121_CaseHistoryBackfill')
    EXEC sys.sp_updateextendedproperty @name = N'V4_0121_CaseHistoryBackfill', @value = @note, @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeHistory';
ELSE
    EXEC sys.sp_addextendedproperty @name = N'V4_0121_CaseHistoryBackfill', @value = @note, @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeHistory';
GO
