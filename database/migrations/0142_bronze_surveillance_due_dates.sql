-- V4 0142 (2026-12-05, the product owner after the Master Admin audit: Bronze certificates issued before 1 Dec were due
-- 27 Jul 2028 while later ones were due one month after certification; "put some dates i will edit later", then the choice
-- "Rule date + edit screen"). Run on ZEDCS_V2_LIVE only, after 0048 / 0049. Runs once: an extended property on
-- dbo.MsmeCertifications (V4_0142_BronzeSurveDueDate) records that it ran; later runs change nothing.
--
-- Every current Bronze certificate whose first surveillance has not started gets the date of today's Admin rule: the
-- certification date + the months set for Bronze (Admin -> Certification Levels, through 0048's
-- dbo.FN_V4_FIRST_SURVEILLANCE_MONTHS). Same certificates as 0049: certified (status 6) with a certification date, phase
-- ACTIVE (or none), the current record (not a renamed _D / _R / _S copy), the first round not opened (EnableSurveillance1
-- not set) and no Bronze record in ZED_SURVEILLANCE; nothing changes when Bronze surveillance is off (no months).
-- Each certificate's date can then be changed on the Registered MSMEs list (Edit surveillance date, Dashboard Admin).
-- Every change is written to dbo.MsmeHistory (StatusType 'V4FirstSurveDueDate': the old and the new date), which is also
-- the undo. One transaction.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50142, '0142 runs on ZEDCS_V2_LIVE only.', 1;
IF OBJECT_ID(N'dbo.FN_V4_FIRST_SURVEILLANCE_MONTHS') IS NULL
    THROW 50142, 'Run 0048 first.', 1;
GO
IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.MsmeCertifications') AND minor_id = 0
           AND name = N'V4_0142_BronzeSurveDueDate')
BEGIN
    PRINT 'Bronze surveillance due dates: already set (0142 ran before).';
    RETURN;
END

BEGIN TRANSACTION;

DECLARE @Changed TABLE (Id int PRIMARY KEY, ZedId varchar(50), Certification varchar(50), OldDue datetime NULL, NewDue datetime);
UPDATE C SET FirstSurveDueDate = X.NewDue
OUTPUT inserted.Id, inserted.ZedId, inserted.Certification, deleted.FirstSurveDueDate, inserted.FirstSurveDueDate INTO @Changed
FROM dbo.MsmeCertifications C
CROSS APPLY (SELECT DATEADD(MONTH, dbo.FN_V4_FIRST_SURVEILLANCE_MONTHS(C.Certification), C.CertificationStatusDate) AS NewDue) X
WHERE C.Certification = 'Bronze' AND C.CertificationStatus = 6
  AND C.CertificationStatusDate IS NOT NULL
  AND ISNULL(C.CertificationPhase, 'ACTIVE') = 'ACTIVE'
  AND C.ZedId NOT LIKE '%[_]%'
  AND ISNULL(C.EnableSurveillance1, 0) = 0
  AND NOT EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.dbo.MsmeCertifications S
                  WHERE (S.ZedId = C.ZedId OR S.ZedId LIKE C.ZedId + '[_]%') AND S.Certification = C.Certification)
  AND X.NewDue IS NOT NULL
  AND (C.FirstSurveDueDate IS NULL OR CAST(C.FirstSurveDueDate AS date) <> CAST(X.NewDue AS date));

INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
SELECT ZedId,
       CONCAT('Surveillance due date set to ', FORMAT(NewDue, 'MMMM d, yyyy'), ' from the Bronze setting (was ',
              ISNULL(FORMAT(OldDue, 'MMMM d, yyyy'), 'not set'), ')'),
       GETDATE(), Certification, 'V4FirstSurveDueDate'
FROM @Changed;

EXEC sys.sp_addextendedproperty @name = N'V4_0142_BronzeSurveDueDate', @value = N'Bronze surveillance due dates set from the level setting (migration 0142)',
    @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeCertifications';

COMMIT;

DECLARE @n int = (SELECT COUNT(*) FROM @Changed);
PRINT CONCAT('Bronze surveillance due dates set: ', @n, ' certificate(s).');
GO
