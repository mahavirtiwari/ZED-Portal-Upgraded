-- 2026-12-13 (code review): the desktop assessor's reason for rejecting a unit (Staff → Desktop Verification → Reject) was cut to
-- 100 characters without a word: SP_ASSESSMENT_REJECT_UNIT_FOR_DA_VERIFICATION declared @ReasonForRejection varchar(100), while
-- MsmeCertifications.DesktopReasonForRejection holds 5000 and the history line (MsmeHistory.Descrip) 2000. The parameter now takes
-- 1900 characters (the history line's prefix fits in the rest); the portal refuses a longer reason instead of cutting it.
-- Run on every database that has the procedure (ZEDCS_V2_LIVE, ZED_CONSULTANT, ZED_SURVEILLANCE). Safe to re-run: the same
-- full body each time.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'dbo.SP_ASSESSMENT_REJECT_UNIT_FOR_DA_VERIFICATION', N'P') IS NOT NULL
    EXEC sys.sp_executesql N'CREATE OR ALTER PROC dbo.SP_ASSESSMENT_REJECT_UNIT_FOR_DA_VERIFICATION
(
    @ZedId varchar(50) = NULL,
    @Certification varchar(50) = NULL,
    -- V4 0163: was varchar(100), which cut the assessor''s reason without a word.
    @ReasonForRejection varchar(1900) = NULL
)
AS
BEGIN
    UPDATE MsmeCertifications SET DesktopReasonForRejection = @ReasonForRejection, DesktopAcceptOrRejectDate = GETDATE()
    WHERE ZedId = @ZedId AND Certification = @Certification;

    INSERT INTO MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
    VALUES (@ZedId, CONCAT(''DA for '', @Certification, '' Rejected by Assessor due to '', @ReasonForRejection), GETDATE(), @Certification, NULL);
END';
GO
