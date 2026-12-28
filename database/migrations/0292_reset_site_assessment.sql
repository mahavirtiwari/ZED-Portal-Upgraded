-- V4 0292 (2026-12-29, the user, about a co-assessor who is blocked or leaves after the closing meeting: "In this case, agency will
-- replan the assessment with the new assessment. There is no need to change. Only you provide the option to reset the assessment in
-- master admin."). Run on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Safe to re-run.
--
-- SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION (the Master Admin's Monitoring action; so far main only and only before the closing
-- meeting) resets a site / remote assessment at any time between its allotment and the certification: status 8, 9, 13 (web review),
-- 14 (site NC) and 15 (agency quality check). The case goes back to the agency's site allotment list (main 6, Surveillance 8) and the
-- new visit starts from nothing.
--   Kept as they are: the application, the payment, the unit's own data (basic information, products, raw materials, photos,
--   documents), the desktop review with its remarks and NC rounds, and the quality observations.
--   Taken out of the case, never deleted: everything of the visit. Rows of the visit move to the ZED ID + 'RESET' ('RESET2', 'RESET3'...
--   for a later reset), as the legacy resets did; rows shared with the desktop review are copied there first and only their site columns
--   are emptied. The case's own site columns are copied to dbo.MsmeCertificationsMoveback.
-- What the legacy procedure left behind and this one takes out too: NC rounds of the visit, the site answers of the checkpoints and the
-- evidences, the co-assessor's submission (0290), product and site exterior results, the comments per parameter, attendance, the submission
-- checklists of the visit, the editing windows. What it took and this one leaves: the unit's own raw materials and the desktop's
-- screenshots.
--
-- Column on the legacy case table: dbo.MsmeCertifications.SaResetCount = how often the assessment was reset (NULL = never). The ZED SA app
-- gets it with the case, so a phone never takes the earlier visit's answers for the new one.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID(N'dbo.MsmeCertifications', N'U') IS NULL OR OBJECT_ID(N'dbo.MsmeCertificationsMoveback', N'U') IS NULL
    THROW 50292, '0292 needs dbo.MsmeCertifications and dbo.MsmeCertificationsMoveback (run it on ZEDCS_V2_LIVE and ZED_SURVEILLANCE).', 1;
GO
IF COL_LENGTH('dbo.MsmeCertifications', 'SaResetCount') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD SaResetCount int NULL;
GO
CREATE OR ALTER PROCEDURE dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION
(
    @ZedId varchar(50),
    @UserId varchar(50) = NULL,
    @RoleId varchar(50) = NULL,
    @CertificationType varchar(50),
    @SendBackRemarks varchar(2000) = NULL
)
AS
BEGIN
    -- V4 0292: reset of a site / remote assessment (see the migration).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Main keeps the surveillance due dates on the case; Surveillance does not have them. Its site allotment waits at 8, main's at 6.
    DECLARE @Surveillance bit = CASE WHEN COL_LENGTH('dbo.MsmeCertifications', 'FirstSurveDueDate') IS NULL THEN 1 ELSE 0 END;
    DECLARE @CaseId int, @NcCount int, @Resets int;

    BEGIN TRANSACTION;

    SELECT @CaseId = Id, @NcCount = ISNULL(NcCount, 0), @Resets = ISNULL(SaResetCount, 0)
    FROM dbo.MsmeCertifications WITH (UPDLOCK, HOLDLOCK)
    WHERE ZedId = @ZedId AND Certification = @CertificationType AND CertificationStatus IN (8, 9, 13, 14, 15)
      AND NULLIF(LTRIM(RTRIM(SiteAssessorId)), '') IS NOT NULL;

    IF @CaseId IS NULL
    BEGIN
        ROLLBACK TRANSACTION;
        SELECT 0 AS Status, 'Invalid Details.' AS ErrorMessage;
        RETURN;
    END;

    -- 'RESET' for the first reset, then 'RESET2'...; the next free one when older rows (a legacy reset) already have it.
    DECLARE @No int = @Resets + 1, @Archive varchar(50);
    SET @Archive = @ZedId + 'RESET' + CASE WHEN @No = 1 THEN '' ELSE CAST(@No AS varchar(5)) END;
    WHILE EXISTS (SELECT 1 FROM dbo.MsmeRequirements WHERE ZedId = @Archive AND SectionType = @CertificationType)
       OR EXISTS (SELECT 1 FROM dbo.Meetings WHERE ZedId = @Archive AND CertificationType = @CertificationType)
    BEGIN
        SET @No += 1;
        SET @Archive = @ZedId + 'RESET' + CAST(@No AS varchar(5));
    END;

    -- The last round of the desktop review (0 without one): the rounds after it are the visit's.
    DECLARE @Desk int = ISNULL((SELECT MAX(ISNULL(NcCount, 0)) FROM dbo.AssessorComments
                                WHERE ZedId = @ZedId AND Certification = @CertificationType AND AssessmentType = 'DA'), 0);

    -- The visit's allotment line: what follows it in the history is the visit's.
    DECLARE @FromId bigint, @From datetime;
    SELECT TOP (1) @FromId = Id, @From = CreatedDate FROM dbo.MsmeHistory
    WHERE ZedId = @ZedId AND CertificationType = @CertificationType AND StatusType = 'ScheduledOn' ORDER BY Id;

    ---------------------------------------------------------------- the case's own site columns, then their copy is emptied below
    INSERT INTO dbo.MsmeCertificationsMoveback (Id, ZedId, Certification, CertificationBodyUserId, CertificationStatus, CertificationStatusDate,
        SiteAssessorId, CoAssessorId, ModeOfAssessment, AssessmentDate, SaAuditsConducted, SaDomesticCustomers, SaInternationalCustomers,
        SaRawMaterialImported, SaOutsourcedProcesses, SaEnergySources, SaManufacturingCapacityUnits, SaManufacturingCapacityValue,
        SaMonthlyUtilizationUnits, SaMonthlyUtilizationValue, SaCertificateNo, SaAssessorRemarks, IsSaVerified, IsSaSelfieSubmitted, JoinRoomStatus,
        NcCount, NcStatus, Nc1Status, Nc2Status, Nc3Status, Nc4Status, Nc5Status, NcFinalClosureDt, CreatedDate)
    SELECT Id, @Archive, Certification, CertificationBodyUserId, CertificationStatus, CertificationStatusDate,
        SiteAssessorId, CoAssessorId, ModeOfAssessment, AssessmentDate, SaAuditsConducted, SaDomesticCustomers, SaInternationalCustomers,
        SaRawMaterialImported, SaOutsourcedProcesses, SaEnergySources, SaManufacturingCapacityUnits, SaManufacturingCapacityValue,
        SaMonthlyUtilizationUnits, SaMonthlyUtilizationValue, SaCertificateNo, SaAssessorRemarks, IsSaVerified, IsSaSelfieSubmitted, JoinRoomStatus,
        NcCount, NcStatus, Nc1Status, Nc2Status, Nc3Status, Nc4Status, Nc5Status, NcFinalClosureDt, GETDATE()
    FROM dbo.MsmeCertifications WHERE Id = @CaseId;

    ---------------------------------------------------------------- rows shared with the desktop review: a copy, then the site columns empty
    INSERT INTO dbo.MsmeSections (SectionId, ZedId, SectionCode, SectionName, OrderNo, iButton, SectionImage, SectionType, IsAssessmentExcempted,
        UpdatedDate, NcCount, AssessorId, OfiComments, FieldOfiComments, SecCertId)
    SELECT SectionId, @Archive, SectionCode, SectionName, OrderNo, iButton, SectionImage, SectionType, IsAssessmentExcempted,
        UpdatedDate, NcCount, AssessorId, OfiComments, FieldOfiComments, SecCertId
    FROM dbo.MsmeSections WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk;

    INSERT INTO dbo.MsmeRequirements (RequirementId, ZedId, SectionCode, SectionName, QuestionCode, QuestionName, RequirementCode, RequirementName,
        OrderNo, SectionType, Conformance, AssessorRemarks, UpdatedDate, NcCount, PreviousAssessorRemarks, MsmeRemarks, OpenedFlag, SaConformance,
        SaAssessorRemarks, SaUpdatedDate, PreviousAssessorUpdatedDate, MsmeUpdatedDate, ReqCertId, SaAppConformance)
    SELECT RequirementId, @Archive, SectionCode, SectionName, QuestionCode, QuestionName, RequirementCode, RequirementName,
        OrderNo, SectionType, Conformance, AssessorRemarks, UpdatedDate, NcCount, PreviousAssessorRemarks, MsmeRemarks, OpenedFlag, SaConformance,
        SaAssessorRemarks, SaUpdatedDate, PreviousAssessorUpdatedDate, MsmeUpdatedDate, ReqCertId, SaAppConformance
    FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk;

    INSERT INTO dbo.MsmeOptions (OptionId, ZedId, SectionCode, QuestionCode, OptionCode, OptionName, OptionImage, RequirementCode, SectionType, NcCount,
        OptCertId, DaAnswer, DaActions, DaRemarks, SaAnswer, SaActions, SaRemarks, AnsweredBy, AnsweredOn, SaAppAnswer, PaidActionsNeeded, MsmeReply,
        MsmeRepliedOn)
    SELECT OptionId, @Archive, SectionCode, QuestionCode, OptionCode, OptionName, OptionImage, RequirementCode, SectionType, NcCount,
        OptCertId, DaAnswer, DaActions, DaRemarks, SaAnswer, SaActions, SaRemarks, AnsweredBy, AnsweredOn, SaAppAnswer, PaidActionsNeeded, MsmeReply,
        MsmeRepliedOn
    FROM dbo.MsmeOptions WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk
        AND (SaAnswer IS NOT NULL OR SaActions IS NOT NULL OR SaRemarks IS NOT NULL OR SaAppAnswer IS NOT NULL);

    INSERT INTO dbo.MsmeEvidences (EvidenceId, ZedId, SectionCode, RequirementCode, EvidenceCode, EvidenceName, SectionType, EvidenceType, NcCount,
        RequirementId, EviCertId, SaAvailable, SaPhotoIds, SaAnsweredBy, SaAnsweredOn, PaidOptionCode)
    SELECT EvidenceId, @Archive, SectionCode, RequirementCode, EvidenceCode, EvidenceName, SectionType, EvidenceType, NcCount,
        RequirementId, EviCertId, SaAvailable, SaPhotoIds, SaAnsweredBy, SaAnsweredOn, PaidOptionCode
    FROM dbo.MsmeEvidences WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk
        AND (SaAvailable IS NOT NULL OR SaPhotoIds IS NOT NULL OR SaAnsweredOn IS NOT NULL);

    INSERT INTO dbo.MsmeProducts (ZedId, Certification, ProductName, Exported, NcCount, SaProductPhoto, SaProductDescriptionPhoto, IsSaVerified,
        SaAssessorRemarks, SaUpdatedDate, ProductParentId, MsPrdCertId)
    SELECT @Archive, Certification, ProductName, Exported, NcCount, SaProductPhoto, SaProductDescriptionPhoto, IsSaVerified,
        SaAssessorRemarks, SaUpdatedDate, ProductParentId, MsPrdCertId
    FROM dbo.MsmeProducts WHERE ZedId = @ZedId AND Certification = @CertificationType AND ISNULL(NcCount, 0) <= @Desk
        AND (SaProductPhoto IS NOT NULL OR SaProductDescriptionPhoto IS NOT NULL OR IsSaVerified IS NOT NULL OR SaAssessorRemarks IS NOT NULL);

    UPDATE dbo.MsmeSections SET AssessorId = NULL, OfiComments = NULL, FieldOfiComments = NULL
    WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk;

    UPDATE dbo.MsmeRequirements SET SaConformance = NULL, SaAssessorRemarks = NULL, SaUpdatedDate = NULL, SaAppConformance = NULL
    WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk;

    UPDATE dbo.MsmeOptions SET SaAnswer = NULL, SaActions = NULL, SaRemarks = NULL, SaAppAnswer = NULL,
        AnsweredBy = NULL, AnsweredOn = NULL   -- the last who answered: the site assessor
    WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk
        AND (SaAnswer IS NOT NULL OR SaActions IS NOT NULL OR SaRemarks IS NOT NULL OR SaAppAnswer IS NOT NULL);

    UPDATE dbo.MsmeEvidences SET SaAvailable = NULL, SaPhotoIds = NULL, SaAnsweredBy = NULL, SaAnsweredOn = NULL
    WHERE ZedId = @ZedId AND SectionType = @CertificationType AND ISNULL(NcCount, 0) <= @Desk;

    UPDATE dbo.MsmeProducts SET SaProductPhoto = NULL, SaProductDescriptionPhoto = NULL, IsSaVerified = NULL, SaAssessorRemarks = NULL, SaUpdatedDate = NULL
    WHERE ZedId = @ZedId AND Certification = @CertificationType AND ISNULL(NcCount, 0) <= @Desk;

    ---------------------------------------------------------------- the NC rounds of the visit
    UPDATE dbo.MsmeSections SET ZedId = @Archive WHERE ZedId = @ZedId AND SectionType = @CertificationType AND NcCount > @Desk;
    UPDATE dbo.MsmeRequirements SET ZedId = @Archive WHERE ZedId = @ZedId AND SectionType = @CertificationType AND NcCount > @Desk;
    UPDATE dbo.MsmeOptions SET ZedId = @Archive WHERE ZedId = @ZedId AND SectionType = @CertificationType AND NcCount > @Desk;
    UPDATE dbo.MsmeSubOptions SET ZedId = @Archive WHERE ZedId = @ZedId AND SectionType = @CertificationType AND NcCount > @Desk;
    UPDATE dbo.MsmeEvidences SET ZedId = @Archive WHERE ZedId = @ZedId AND SectionType = @CertificationType AND NcCount > @Desk;
    UPDATE dbo.MsmeProducts SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType AND NcCount > @Desk;
    UPDATE dbo.MsmePhotos SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType AND NcCount > @Desk;

    ---------------------------------------------------------------- the visit's own rows
    UPDATE dbo.SaRequirementPhotos SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType;
    UPDATE dbo.SaPhotos SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType;
    UPDATE dbo.SaProducts SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType;
    UPDATE dbo.SaRawMaterials SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType;
    UPDATE dbo.MsmeLocations SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType;
    UPDATE dbo.MsmeSelfies SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType;
    UPDATE dbo.MeetingParticipants SET ZedId = @Archive WHERE ZedId = @ZedId AND CertificationType = @CertificationType;
    UPDATE dbo.Meetings SET ZedId = @Archive WHERE ZedId = @ZedId AND CertificationType = @CertificationType;
    UPDATE dbo.ZedDailyAttendance SET ZedId = @Archive WHERE ZedId = @ZedId AND Certification = @CertificationType;
    IF OBJECT_ID(N'dbo.MeetingRecordingLinks', N'U') IS NOT NULL
        EXEC sys.sp_executesql N'UPDATE dbo.MeetingRecordingLinks SET ZedId = @Archive WHERE ZedId = @ZedId AND CertificationType = @Level;',
            N'@Archive varchar(50), @ZedId varchar(50), @Level varchar(50)', @Archive, @ZedId, @CertificationType;

    -- The visit's remarks, send-back notes and submission checklists; the desktop's and the quality observations stay.
    UPDATE dbo.AssessorComments SET ZedId = @Archive
    WHERE ZedId = @ZedId AND Certification = @CertificationType
      AND (AssessmentType = 'SA' OR (AssessmentType IN ('SB', 'SubmitChk') AND CertificationStatusDate >= @From));

    -- The Admin's form answers are the unit's: only the visit's results on them go.
    IF OBJECT_ID(N'dbo.V4AppFormValues', N'U') IS NOT NULL
        UPDATE dbo.V4AppFormValues SET ValidStatus = NULL, ValidRemarks = NULL, ValidStage = NULL, ValidRound = NULL, ValidBy = NULL, ValidOn = NULL,
            NcRound = CASE WHEN NcRound > @Desk THEN NULL ELSE NcRound END, NcValue = CASE WHEN NcRound > @Desk THEN NULL ELSE NcValue END,
            NcRemarks = CASE WHEN NcRound > @Desk THEN NULL ELSE NcRemarks END, NcAnsweredOn = CASE WHEN NcRound > @Desk THEN NULL ELSE NcAnsweredOn END
        WHERE ZedId = @ZedId AND CertificationType = @CertificationType AND ValidStage = 'SA';

    UPDATE dbo.NcClosureDateHistory SET ZedId = @Archive
    WHERE ZedId = @ZedId AND Certification = @CertificationType AND (@Desk = 0 OR CreatedDate >= @From);

    -- The history keeps every line; the visit's steps get another type, so no screen counts them as steps of the new visit.
    UPDATE dbo.MsmeHistory SET StatusType = 'Reset ' + StatusType
    WHERE ZedId = @ZedId AND CertificationType = @CertificationType AND Id >= @FromId
      AND (StatusType IN ('ScheduledOn', 'NcClosed', 'NcFinalClosureDate', 'Completed') OR StatusType LIKE 'Nc[1-9]Raised' OR StatusType LIKE 'Nc[1-9]Submitted');

    ---------------------------------------------------------------- the case: back in the agency's site allotment list
    UPDATE dbo.MsmeCertifications SET
        CertificationStatus = CASE WHEN @Surveillance = 1 THEN 8 ELSE 6 END, CertificationStatusDate = GETDATE(),
        SiteAssessorId = NULL, CoAssessorId = NULL, ModeOfAssessment = NULL, AssessmentDate = NULL, MeetingLink = NULL, JoinRoomStatus = 0,
        SaAuditsConducted = NULL, SaDomesticCustomers = NULL, SaInternationalCustomers = NULL, SaRawMaterialImported = NULL,
        SaOutsourcedProcesses = NULL, SaEnergySources = NULL, SaManufacturingCapacityUnits = NULL, SaManufacturingCapacityValue = NULL,
        SaMonthlyUtilizationUnits = NULL, SaMonthlyUtilizationValue = NULL,
        SaCertificateNo = NULL, SaAssessorRemarks = NULL, IsSaVerified = NULL, IsSaSelfieSubmitted = 0, AllowFinalSubmitManual = 0, SendBackStatus = 0,
        NcCount = CASE WHEN @NcCount > @Desk THEN @Desk ELSE @NcCount END,
        NcStatus = CASE WHEN @Desk = 0 THEN 0 ELSE 2 END,
        Nc1Status = CASE WHEN @Desk < 1 THEN 0 ELSE Nc1Status END, Nc2Status = CASE WHEN @Desk < 2 THEN 0 ELSE Nc2Status END,
        Nc3Status = CASE WHEN @Desk < 3 THEN 0 ELSE Nc3Status END, Nc4Status = CASE WHEN @Desk < 4 THEN 0 ELSE Nc4Status END,
        Nc5Status = CASE WHEN @Desk < 5 THEN 0 ELSE Nc5Status END,
        NcFinalClosureDt = CASE WHEN @Desk = 0 THEN NULL ELSE NcFinalClosureDt END,
        AgencyWindowAgency = NULL, AgencyWindowFrom = NULL, AgencyWindowAuto = NULL, AgencyWindowReminders = NULL,
        EditLeaseUserId = NULL, EditLeaseToken = NULL, EditLeaseUntil = NULL,
        CoSubmittedRound = NULL, CoSubmittedBy = NULL, CoSubmittedOn = NULL, CoSubmittedRemarks = NULL,
        CoEditLeaseUserId = NULL, CoEditLeaseToken = NULL, CoEditLeaseUntil = NULL,
        SaResetCount = @Resets + 1
    WHERE Id = @CaseId;

    -- Surveillance: the visit chosen by the agency (0075) and the app's "started" mark.
    IF COL_LENGTH('dbo.MsmeCertifications', 'AssessmentVisit') IS NOT NULL
        EXEC sys.sp_executesql N'UPDATE dbo.MsmeCertifications SET AssessmentVisit = NULL WHERE Id = @Id;', N'@Id int', @CaseId;
    IF COL_LENGTH('dbo.MsmeCertifications', 'IsSelfieSynced') IS NOT NULL
        EXEC sys.sp_executesql N'UPDATE dbo.MsmeCertifications SET IsSelfieSynced = 0 WHERE Id = @Id;', N'@Id int', @CaseId;

    INSERT INTO dbo.BackendChangesHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
    VALUES (@ZedId, CONCAT('Revert to Agency by reset the assessment for Re-Allocation On ', FORMAT(GETDATE(), 'MMMM d, yyyy'), ' by ', @UserId,
        '; earlier assessment kept under ', @Archive), GETDATE(), @CertificationType, 'Revert to Agency for Reallocation by reset the assessment');

    COMMIT TRANSACTION;

    SELECT 1 AS Status, 'Data Reset Successfully.' AS ErrorMessage;
END;
GO
