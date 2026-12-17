-- V4 0205 (2026-12-17, renewal review: "Bronze renews too"; ZED-X never expired). Runs on ZEDCS_V2_LIVE.
-- 1. SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION (renewal opens 6 months before the validity ends): every
--    certification level, Bronze and the desktop-certified ones too (16, or 6 with its desktop certificate or a certification
--    phase), not a withdrawn or upgraded certificate, and no level while a higher one is applied for or certified (was: Silver
--    and Gold at 16, ZED-X with a site certificate; Silver not under Gold). The mail itself is unchanged.
-- 2. SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED: every certification level on its validity, the renewal copy (ZedId_R_n)
--    too, a lower level kept while a higher certificate is valid (see the procedure).
-- Safe to re-run: the renewal job is left as it is once edited (marker "V4 0205 renewal"); the expiry job is CREATE OR ALTER and
-- keeps the markers of 0046 / 0079 / 0186 so a re-run of those finds it done.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50205, '0205 runs on ZEDCS_V2_LIVE.', 1;
GO

IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400)
AS
-- Expect -1: optional (the first version's text or the original's, whichever this database has); at least one change is required.
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50205, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        IF @expect <> -1 AND @count <> @expect
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ', @expect,
                N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50205, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50205, @msg, 1;
    END

    -- CREATE -> ALTER: the first word outside comments.
    DECLARE @i int = 1, @j int, @len int = LEN(@def + N'x') - 1;
    WHILE @i <= @len
    BEGIN
        IF SUBSTRING(@def, @i, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @i += 1;
        ELSE IF SUBSTRING(@def, @i, 2) = N'--'
        BEGIN
            SET @j = CHARINDEX(NCHAR(10), @def, @i);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 1 END;
        END
        ELSE IF SUBSTRING(@def, @i, 2) = N'/*'
        BEGIN
            SET @j = CHARINDEX(N'*/', @def, @i + 2);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 2 END;
        END
        ELSE BREAK;
    END
    IF UPPER(SUBSTRING(@def, @i, 6)) <> N'CREATE'
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the definition does not start with CREATE.');
        THROW 50205, @msg, 1;
    END
    SET @def = STUFF(@def, @i, 6, N'ALTER');
    -- typed as CREATE OR ALTER: ALTER OR ALTER -> ALTER
    SET @j = @i + 5;
    WHILE SUBSTRING(@def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
    IF UPPER(SUBSTRING(@def, @j, 3)) IN (N'OR ', N'OR' + NCHAR(9), N'OR' + NCHAR(10), N'OR' + NCHAR(13))
    BEGIN
        DECLARE @k int = CHARINDEX(N'ALTER', @def, @j);
        SET @def = STUFF(@def, @j, @k + 5 - @j, N'');
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsAnsiNullsOn') = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsQuotedIdentOn') = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @def;
    IF CHARINDEX(@Marker, OBJECT_DEFINITION(@id)) = 0
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the procedure was not altered as expected.');
        THROW 50205, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION', 1,
 N'WHERE C.CertificationStatus = 16 and UdyogAadharNo not in (',
 N'WHERE (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, ''PENDING'') NOT IN (''PENDING'', ''REJECTED'')))) /* V4 0205 renewal: every level, desktop-certified too */ AND ISNULL(LTRIM(RTRIM(C.CertificationPhase)), '''') NOT IN (''WITHDRAWN'', ''UPGRADED'') and UdyogAadharNo not in (',
 1),
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION', 2,
 N'AND (C.Certification IN (''Silver'',''Gold'') OR (T.IsCertificationLevel = 1 AND C.Certification NOT IN (''Bronze'',''Silver'',''Gold'')',
 N'AND (C.Certification IN (''Bronze'',''Silver'',''Gold'') OR (T.IsCertificationLevel = 1 AND C.Certification NOT IN (''Bronze'',''Silver'',''Gold'')',
 1),
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION', 3,
 N'AND ISNULL(T.AssessmentMode, ''Site'') <> ''Desktop'' AND C.SaCertificateNo IS NOT NULL))',
 N'AND (C.SaCertificateNo IS NOT NULL OR C.DaCertificateNo IS NOT NULL)))',
 1),
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION', 4,
 N'AND C2.Certification = ''Gold''',
 N'AND ISNULL((SELECT TOP (1) T2.OrderNo FROM SectionTypes T2 WHERE T2.SectionType = C2.Certification AND T2.IsCertificationLevel = 1), 0) > ISNULL(T.OrderNo, 0)',
 1),
(N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION', 5,
 N'AND C.Certification = ''Silver''',
 N'AND C.Certification IS NOT NULL -- a lower level under any higher level applied for or certified (was Silver under Gold)',
 1);
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION', @Marker = N'V4 0205 renewal';
COMMIT;
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO

CREATE OR ALTER PROCEDURE dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED
(
    @ZedId varchar(50) = NULL,
    @Certification varchar(50) = NULL
)
AS
BEGIN
    -- V4 0205 (2026-12-17, renewal review): every certification level of Administration -> Certification Levels (ZED-X and the
    -- levels the Admin added too, on their own validity T.ValidityMonths), and the copy of a certificate kept while its level is
    -- renewed (ZedId_R_n: it stands until it expires or the renewal certifies). A certified record (16, or 6 with its desktop
    -- certificate or a certification phase) expires once its validity is over, unless the unit holds a valid certificate of a
    -- higher level (the levels' order): the rule the job had for the three, (C.Certification = 'Bronze' AND (C.CertificationStatus = 16 ...
    -- kept Bronze while Silver or Gold was certified and Silver while Gold was, never expired ZED-X.
    -- Unchanged: a record without a phase (NULL) is left as it was (C.CertificationPhase != 'EXPIRED' never matched it).
    SET NOCOUNT ON;

    DECLARE @ExpiredZedIds TABLE (ZedId VARCHAR(50));

    UPDATE C SET C.CertificationPhase = 'EXPIRED'
    OUTPUT X.Unit INTO @ExpiredZedIds(ZedId)
    FROM MsmeCertifications C
    CROSS APPLY (SELECT CASE WHEN CHARINDEX('_', C.ZedId) > 0 THEN LEFT(C.ZedId, CHARINDEX('_', C.ZedId) - 1) ELSE C.ZedId END AS Unit) X
    INNER JOIN SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
    INNER JOIN Msme M ON M.ZedId = X.Unit
    INNER JOIN Users U ON U.UserId = X.Unit
    WHERE (C.ZedId = X.Unit OR C.ZedId LIKE X.Unit + '[_]R[_]%')
      AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
      AND C.CertificationStatusDate <= DATEADD(MONTH, -ISNULL(T.ValidityMonths, 36), GETDATE())
      AND C.CertificationPhase != 'EXPIRED' -- Ensures we don't re-process
      AND NOT EXISTS (
          SELECT 1 FROM MsmeCertifications H
          INNER JOIN SectionTypes TH ON TH.SectionType = H.Certification AND TH.IsCertificationLevel = 1
          WHERE (H.ZedId = X.Unit OR H.ZedId LIKE X.Unit + '[_]R[_]%')
            AND ISNULL(TH.OrderNo, 0) > ISNULL(T.OrderNo, 0)
            AND (H.CertificationStatus = 16 OR (H.CertificationStatus = 6 AND (H.DaCertificateNo IS NOT NULL OR ISNULL(H.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
            AND ISNULL(LTRIM(RTRIM(H.CertificationPhase)), '') NOT IN ('EXPIRED', 'WITHDRAWN')
            AND H.CertificationStatusDate > DATEADD(MONTH, -ISNULL(TH.ValidityMonths, 36), GETDATE()));

    -- Syncing the benefits flag
    UPDATE BI
    SET BI.IsEligibleForFinancial = 0,   -- V4 0186 handholding: benefits stay while the unit's handholding runs (live)
        BI.IsEligibleForBenefits  = CASE WHEN dbo.fn_IsHandholdingInProgress(BI.ZedId) = 1 THEN 1 ELSE 0 END
    FROM MsmeBasicInformation BI
    INNER JOIN (SELECT DISTINCT ZedId FROM @ExpiredZedIds) E ON BI.ZedId = E.ZedId
    WHERE (BI.IsEligibleForBenefits = 1 OR BI.IsEligibleForFinancial = 1);
END
GO
