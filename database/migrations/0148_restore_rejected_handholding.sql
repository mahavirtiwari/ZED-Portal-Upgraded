-- V4 0148 (2026-12-07, the product owner: "Please remove this reject button. This is not required in hand-rolling quality
-- check screen of any user. And whatever cases in archive, return back to the quality check."). Run on ZED_CONSULTANT only.
-- Runs once: an extended property on dbo.MsmeCertifications (V4_0148_RestoreRejectedHandholding) records that it ran; later
-- runs change nothing.
--
-- The Consultant Organisation's Reject on the handholding milestone page (removed in this release) ran
-- SP_MONITORING_REJECT_FINAL_SUBMIT (every milestone row of the level to status 99, the level's payment flag on dbo.Msme
-- cleared, a history line) and then SP_MONITORING_REJECT_CERTIFICATION (the level's rows of 22 tables renamed ZedId -> ZedId_D).
-- This puts every such case back into the Consultant Organisation quality check:
--   * the 22 tables' rows of the level are renamed back from ZedId_D to the ZED ID;
--   * the current milestone row (highest NcCount) gets status 15 (CO quality check), earlier milestone rows 16 (completed),
--     CertificationStatusDate = now;
--   * dbo.Msme.Is{Bronze|Silver|Gold}PaymentDone = 1 again;
--   * a dbo.MsmeHistory line (StatusType 'V4RejectionWithdrawn') says so.
-- A case is skipped (and listed) when the unit already has a live handholding record of that level (it started again), or
-- when its ZED ID was archived twice (ZedId_D_D). One transaction per case.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF DB_NAME() <> N'ZED_CONSULTANT'
    THROW 50148, '0148 runs on ZED_CONSULTANT only.', 1;
GO
IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.MsmeCertifications') AND minor_id = 0
           AND name = N'V4_0148_RestoreRejectedHandholding')
BEGIN
    PRINT 'Rejected handholding cases: already returned to the quality check (0148 ran before).';
    RETURN;
END

DECLARE @Cases TABLE (Archived varchar(50), Base varchar(50), Level varchar(50), Skip nvarchar(200) NULL);
INSERT INTO @Cases (Archived, Base, Level)
SELECT DISTINCT C.ZedId, LEFT(C.ZedId, LEN(C.ZedId) - 2), C.Certification
FROM dbo.MsmeCertifications C
WHERE C.ZedId LIKE '%[_]D' AND C.CertificationStatus = 99 AND C.Certification IN ('Bronze', 'Silver', 'Gold');

UPDATE @Cases SET Skip = N'archived twice (ZedId_D_D): left archived' WHERE Base LIKE '%[_]D';
UPDATE K SET Skip = N'the unit has a live handholding record of this level: left archived'
FROM @Cases K
WHERE K.Skip IS NULL AND EXISTS (SELECT 1 FROM dbo.MsmeCertifications L WHERE L.ZedId = K.Base AND L.Certification = K.Level);

DECLARE @Restored int = 0, @Archived varchar(50), @Base varchar(50), @Level varchar(50), @Milestone int;
DECLARE cases CURSOR LOCAL FAST_FORWARD FOR SELECT Archived, Base, Level FROM @Cases WHERE Skip IS NULL ORDER BY Base, Level;
OPEN cases;
FETCH NEXT FROM cases INTO @Archived, @Base, @Level;
WHILE @@FETCH_STATUS = 0
BEGIN
    BEGIN TRANSACTION;

    UPDATE dbo.SaRequirementPhotos        SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmeCertifications         SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.SaRawMaterials             SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.AssessorComments           SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmeLocations              SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.ScreenshotPhotos           SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmeRawMaterials           SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.PaymentGateWayTransactions SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmePaymentInfo            SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmeSections               SET ZedId = @Base WHERE ZedId = @Archived AND SectionType = @Level;
    UPDATE dbo.MsmeRequirements           SET ZedId = @Base WHERE ZedId = @Archived AND SectionType = @Level;
    UPDATE dbo.MsmeOptions                SET ZedId = @Base WHERE ZedId = @Archived AND SectionType = @Level;
    UPDATE dbo.MsmeSubOptions             SET ZedId = @Base WHERE ZedId = @Archived AND SectionType = @Level;
    UPDATE dbo.MsmeEvidences              SET ZedId = @Base WHERE ZedId = @Archived AND SectionType = @Level;
    UPDATE dbo.MsmePhotos                 SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmeProducts               SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.SaPhotos                   SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.SaProducts                 SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmeSelfies                SET ZedId = @Base WHERE ZedId = @Archived AND Certification = @Level;
    UPDATE dbo.MsmeHistory                SET ZedId = @Base WHERE ZedId = @Archived AND CertificationType = @Level;
    UPDATE dbo.MeetingParticipants        SET ZedId = @Base WHERE ZedId = @Archived AND CertificationType = @Level;
    UPDATE dbo.Meetings                   SET ZedId = @Base WHERE ZedId = @Archived AND CertificationType = @Level;

    SELECT @Milestone = MAX(ISNULL(NcCount, 0)) FROM dbo.MsmeCertifications WHERE ZedId = @Base AND Certification = @Level;
    UPDATE dbo.MsmeCertifications
    SET CertificationStatus = CASE WHEN ISNULL(NcCount, 0) = @Milestone THEN 15 ELSE 16 END, CertificationStatusDate = GETDATE()
    WHERE ZedId = @Base AND Certification = @Level AND CertificationStatus = 99;

    IF @Level = 'Bronze' UPDATE dbo.Msme SET IsBronzePaymentDone = 1 WHERE ZedId = @Base;
    IF @Level = 'Silver' UPDATE dbo.Msme SET IsSilverPaymentDone = 1 WHERE ZedId = @Base;
    IF @Level = 'Gold'   UPDATE dbo.Msme SET IsGoldPaymentDone = 1 WHERE ZedId = @Base;

    INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
    VALUES (@Base, CONCAT('Rejection withdrawn: Milestone ', @Milestone, ' returned to the Consultant Organisation quality check On ',
                          FORMAT(GETDATE(), 'MMMM d, yyyy')), GETDATE(), @Level, 'V4RejectionWithdrawn');

    COMMIT;
    SET @Restored += 1;
    PRINT CONCAT('Returned to the quality check: ', @Base, ' ', @Level, ' (Milestone ', @Milestone, ')');
    FETCH NEXT FROM cases INTO @Archived, @Base, @Level;
END
CLOSE cases;
DEALLOCATE cases;

DECLARE @Skipped int = (SELECT COUNT(*) FROM @Cases WHERE Skip IS NOT NULL);
DECLARE @line nvarchar(400);
DECLARE skipped CURSOR LOCAL FAST_FORWARD FOR SELECT CONCAT(N'Skipped: ', Archived, N' ', Level, N' - ', Skip) FROM @Cases WHERE Skip IS NOT NULL;
OPEN skipped;
FETCH NEXT FROM skipped INTO @line;
WHILE @@FETCH_STATUS = 0 BEGIN PRINT @line; FETCH NEXT FROM skipped INTO @line; END
CLOSE skipped;
DEALLOCATE skipped;

EXEC sys.sp_addextendedproperty @name = N'V4_0148_RestoreRejectedHandholding',
    @value = N'Rejected handholding cases returned to the Consultant Organisation quality check (migration 0148)',
    @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeCertifications';

PRINT CONCAT(DB_NAME(), N': 0148 rejected handholding cases returned to the quality check: ', @Restored, N'; skipped: ', @Skipped, N'.');
GO
