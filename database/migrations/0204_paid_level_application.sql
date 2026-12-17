-- V4 0204 (2026-12-17, the user: "If anyone is paid for bronze, automatically a bronze application should be created ... If it is
-- not there, you make it"). Runs on ZEDCS_V2_LIVE. Safe to re-run.
--
-- Until now a paid level had no application (dbo.MsmeCertifications row) until the unit first saved its basic information in the
-- ZED MSME app (SP_APP_MSME_INSERT_BASIC_INFO inserts it; the payment procedures' own INSERTs were commented out long ago).
--
--   1. dbo.SP_V4_PAID_APPLICATION @ZedId, @Certification: the level's application as a fresh one: ZedId, Certification and
--      CertificationStatus 1 ("Payment done", the status the staff pages, TAT ("Payment done, documents pending") and the app
--      give a paid level before its final submit; the column's default, as SP_APP_MSME_INSERT_BASIC_INFO's row). Everything else
--      is the table's defaults; AssessmentFlow stays NULL: the case takes its level's flow at the documents' final submit (0117).
--      Only when the unit has paid the level (dbo.MsmePaymentInfo and its Is{Level}PaymentDone flag) after its last case of that
--      level (a rejected case is renamed ZedId_D_n with its payment rows, a re-certified one ZedId_R_n), and never a second row: the unit's row of that level
--      (any status) leaves it alone. The portal runs it after every recorded certification payment, right after
--      SP_V4_CERTIFICATION_PAID (gateway, CCAvenue reconciliation, MSME app, zero amount, staff "mark successful"):
--      SP_V4_CERTIFICATION_PAID takes "no row yet" as the first payment, when it leaves the parameters the Admin disabled out of
--      the questionnaire, so the row is made after it. SP_APP_MSME_INSERT_BASIC_INFO then finds the row and updates it.
--   2. Backfill: every unit that paid a level after its last case of that level (or has none) and has no row for it gets one.
--
-- (Certification fees have no NEFT path: SP_NEFT_UPDATE_TRANSACTION_STATUS is the financial assistance reimbursement.)
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50204, '0204 runs on ZEDCS_V2_LIVE.', 1;
GO

CREATE OR ALTER PROCEDURE dbo.SP_V4_PAID_APPLICATION
    @ZedId varchar(50),
    @Certification varchar(50)
AS
BEGIN
    -- V4 0204: a paid level's application, made at the payment (see the migration's header).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @ZedId = LTRIM(RTRIM(@ZedId));
    SET @Certification = LTRIM(RTRIM(@Certification));
    -- A unit's own ZED ID (a rejected copy has '_') and a certification level of the Admin's list.
    IF ISNULL(@ZedId, '') = '' OR CHARINDEX('_', @ZedId) > 0 OR @Certification LIKE '%[^A-Za-z0-9]%' RETURN;
    IF NOT EXISTS (SELECT 1 FROM dbo.SectionTypes WHERE SectionType = @Certification AND IsCertificationLevel = 1) RETURN;
    IF NOT EXISTS (SELECT 1 FROM dbo.Msme WHERE ZedId = @ZedId) RETURN;

    -- Paid: the payment flag of the level (Is{Level}PaymentDone) ...
    DECLARE @Flag sysname = 'Is' + @Certification + 'PaymentDone', @Paid bit = 0;
    IF COL_LENGTH('dbo.Msme', @Flag) IS NOT NULL
    BEGIN
        DECLARE @Read nvarchar(400) = N'SELECT @p = CASE WHEN EXISTS (SELECT 1 FROM dbo.Msme WHERE ZedId = @z AND ISNULL('
            + QUOTENAME(@Flag) + N', 0) = 1) THEN 1 ELSE 0 END;';
        EXEC sys.sp_executesql @Read, N'@z varchar(50), @p bit OUTPUT', @z = @ZedId, @p = @Paid OUTPUT;
    END
    IF @Paid = 0 RETURN;
    -- ... and a payment of it after the unit's last case of the level (a rejected case's rows, payment ones too, are ZedId_D_n; re-certification's ZedId_R_n).
    DECLARE @PaidOn datetime = (SELECT MAX(CreatedDate) FROM dbo.MsmePaymentInfo WHERE ZedId = @ZedId AND Certification = @Certification);
    IF @PaidOn IS NULL RETURN;
    DECLARE @LastCase datetime = (SELECT MAX(CreatedDate) FROM dbo.MsmeCertifications
                                  WHERE ZedId LIKE @ZedId + '[_][DR][_]%' AND Certification = @Certification);
    IF @LastCase IS NOT NULL AND @LastCase >= @PaidOn RETURN;
    -- Never below a certificate the unit holds (the user, 2026-12-17: no lower level after a higher certificate; the portal
    -- refuses the payment, this keeps an old app or a late gateway answer from opening the case): a certified row of a
    -- higher level, the unit's own or the copy kept while it is renewed (ZedId_R_n), not expired or withdrawn.
    DECLARE @Rank int = (SELECT ISNULL(OrderNo, 0) FROM dbo.SectionTypes WHERE SectionType = @Certification);
    IF EXISTS (SELECT 1 FROM dbo.MsmeCertifications H
               JOIN dbo.SectionTypes T ON T.SectionType = LTRIM(RTRIM(H.Certification)) AND T.IsCertificationLevel = 1
               WHERE (H.ZedId = @ZedId OR H.ZedId LIKE @ZedId + '[_]R[_]%') AND ISNULL(T.OrderNo, 0) > @Rank
                 AND (H.CertificationStatus = 16 OR (H.CertificationStatus = 6 AND (H.DaCertificateNo IS NOT NULL OR ISNULL(H.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
                 AND ISNULL(LTRIM(RTRIM(H.CertificationPhase)), '') NOT IN ('EXPIRED', 'WITHDRAWN'))
        RETURN;

    BEGIN TRANSACTION;
    IF NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications WITH (UPDLOCK, HOLDLOCK) WHERE ZedId = @ZedId AND Certification = @Certification)
    BEGIN
        INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus) VALUES (@ZedId, @Certification, 1);
        INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
        VALUES (@ZedId, CONCAT('Application created on payment for ', @Certification, '; basic information pending'), GETDATE(), @Certification, 'V4PaidApplication');
    END
    COMMIT;
END
GO

-- 2. Backfill: the units that paid a level and have no row of it (the procedure decides each, as at a payment).
DECLARE @Created int = (SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE CertificationStatus = 1);
DECLARE @z varchar(50), @c varchar(50);
DECLARE paid CURSOR LOCAL FAST_FORWARD FOR
    SELECT DISTINCT LTRIM(RTRIM(P.ZedId)), LTRIM(RTRIM(P.Certification))
    FROM dbo.MsmePaymentInfo P
    JOIN dbo.SectionTypes T ON T.SectionType = LTRIM(RTRIM(P.Certification)) AND T.IsCertificationLevel = 1
    WHERE CHARINDEX('_', P.ZedId) = 0
      AND NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId = LTRIM(RTRIM(P.ZedId)) AND C.Certification = LTRIM(RTRIM(P.Certification)));
OPEN paid;
FETCH NEXT FROM paid INTO @z, @c;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC dbo.SP_V4_PAID_APPLICATION @ZedId = @z, @Certification = @c;
    FETCH NEXT FROM paid INTO @z, @c;
END
CLOSE paid;
DEALLOCATE paid;
SET @Created = (SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE CertificationStatus = 1) - @Created;
PRINT CONCAT(DB_NAME(), N': 0204 made ', @Created, N' paid application(s).');
GO
