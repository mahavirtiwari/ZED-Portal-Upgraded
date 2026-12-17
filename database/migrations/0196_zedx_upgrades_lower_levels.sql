-- database\migrations\0196_zedx_upgrades_lower_levels.sql  (ZEDCS_V2_LIVE only; after 0078). Safe to re-run.
--
-- 2026-12-17 (the user approved treating ZED-X as Silver / Gold): a unit certified at a higher level ends its lower levels'
-- certificates, whatever the levels: Silver ends Bronze, Gold ends Bronze and Silver, ZED-X ends Bronze, Silver and Gold, and
-- a level added later ends every level before it (Administration -> Certification Levels order, SectionTypes.OrderNo). Before,
-- only Silver and Gold did (SP_MONITORING_RA_FINAL_SUBMIT treats ZED-X as a separate track; SP_V4_DA/RA_FINAL_SUBMIT, 0078,
-- end the lower levels for Silver / Gold only), so a ZED-X unit kept getting its Bronze / Silver / Gold surveillance.
--   dbo.SP_V4_UPGRADE_LOWER_LEVELS @ZedId, @CertificationType: when that level's record is certified (16 with its site number,
--       6 with its desktop number), each lower level's certified record is ended as the legacy upgrade does it:
--       CertificationPhase 'UPGRADED', RestrictMail '<level> Certified' (the surveillance jobs take only RestrictMail IS NULL),
--       no surveillance due dates. A certificate already UPGRADED, WITHDRAWN, EXPIRED or REJECTED is left as it is.
--   SP_V4_DA_FINAL_SUBMIT and SP_V4_RA_FINAL_SUBMIT (main's only certifying procedures; MonitoringReviewController) call it
--       after certifying, on every path (Silver / Gold too: it adds nothing to what they already end).
-- Existing records are not changed (the user decides any backfill). The surveillance side: migration 0206.
-- Pattern edits of the live definitions (each text must be found as reviewed, else nothing is changed); the marker "V4 0196".
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50196, '0196 runs on ZEDCS_V2_LIVE.', 1;
IF OBJECT_ID(N'dbo.SP_V4_DA_FINAL_SUBMIT', N'P') IS NULL OR OBJECT_ID(N'dbo.SP_V4_RA_FINAL_SUBMIT', N'P') IS NULL
    THROW 50196, 'Run 0078 first (SP_V4_DA_FINAL_SUBMIT, SP_V4_RA_FINAL_SUBMIT).', 1;
GO

CREATE OR ALTER PROCEDURE dbo.SP_V4_UPGRADE_LOWER_LEVELS
    @ZedId varchar(50),
    @CertificationType varchar(50)
AS
BEGIN
    -- V4 0196: a certified level ends the lower levels' certificates (header of migration 0196).
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications
                   WHERE ZedId = @ZedId AND Certification = @CertificationType
                     AND ((CertificationStatus = 16 AND SaCertificateNo IS NOT NULL) OR (CertificationStatus = 6 AND DaCertificateNo IS NOT NULL)))
        RETURN;
    DECLARE @order int = (SELECT TOP (1) ISNULL(OrderNo, 0) FROM dbo.SectionTypes WHERE SectionType = @CertificationType AND IsCertificationLevel = 1);
    IF @order IS NULL RETURN;

    UPDATE C
    SET CertificationPhase = 'UPGRADED', RestrictMail = CONCAT(@CertificationType, ' Certified'), FirstSurveDueDate = NULL, SecondSurveDueDate = NULL
    FROM dbo.MsmeCertifications C
    JOIN dbo.SectionTypes T ON T.SectionType = C.Certification AND T.IsCertificationLevel = 1
    WHERE C.ZedId = @ZedId AND C.Certification <> @CertificationType AND ISNULL(T.OrderNo, 0) < @order
      AND ((C.CertificationStatus = 16 AND C.SaCertificateNo IS NOT NULL) OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL))
      AND ISNULL(C.CertificationPhase, '') NOT IN ('UPGRADED', 'WITHDRAWN', 'EXPIRED', 'REJECTED');
END;
GO

IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400),
    @Optional bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        IF @Optional = 1 BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': not in this database, skipped.'); RETURN; END;
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50040, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id), @before nvarchar(max);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    SET @before = @def;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        IF ISNULL(@expect, 0) <> -1 AND ((@expect IS NULL AND @count = 0) OR (@expect IS NOT NULL AND @count <> @expect))
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ',
                ISNULL(CAST(@expect AS nvarchar(10)), N'at least 1'), N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50041, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = @before
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': nothing to edit here, left as it is.');
        RETURN;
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
        THROW 50042, @msg, 1;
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
        THROW 50043, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

-- One line each (the definitions' line breaks are not part of any text found).
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
-- A desktop-certified level (Silver / Gold / ZED-X and later levels) ends the lower ones before the Silver / Gold-only steps.
(N'dbo.SP_V4_DA_FINAL_SUBMIT', 1,
 N'        IF @CertificationType NOT IN (''Silver'', ''Gold'') RETURN;',
 N'        EXEC dbo.SP_V4_UPGRADE_LOWER_LEVELS @ZedId, @CertificationType; /* V4 0196: every higher level */ IF @CertificationType NOT IN (''Silver'', ''Gold'') RETURN;', 1),
-- A level the legacy desktop procedure certifies (a desktop-mode V4 level).
(N'dbo.SP_V4_DA_FINAL_SUBMIT', 2,
 N'    EXEC dbo.SP_MONITORING_DA_FINAL_SUBMIT @UserId = @UserId, @ZedId = @ZedId, @CertificationType = @CertificationType, @QrCodeSeqNo = @QrCodeSeqNo;',
 N'    EXEC dbo.SP_MONITORING_DA_FINAL_SUBMIT @UserId = @UserId, @ZedId = @ZedId, @CertificationType = @CertificationType, @QrCodeSeqNo = @QrCodeSeqNo; EXEC dbo.SP_V4_UPGRADE_LOWER_LEVELS @ZedId, @CertificationType; /* V4 0196 */', 1),
-- After the visit: the legacy procedure certifies Silver / Gold / ZED-X; every level then ends the lower ones.
(N'dbo.SP_V4_RA_FINAL_SUBMIT', 1,
 N'    EXEC dbo.SP_MONITORING_RA_FINAL_SUBMIT @UserId = @UserId, @ZedId = @ZedId, @CertificationType = @CertificationType, @QrCodeSeqNo = @QrCodeSeqNo;',
 N'    EXEC dbo.SP_MONITORING_RA_FINAL_SUBMIT @UserId = @UserId, @ZedId = @ZedId, @CertificationType = @CertificationType, @QrCodeSeqNo = @QrCodeSeqNo; EXEC dbo.SP_V4_UPGRADE_LOWER_LEVELS @ZedId, @CertificationType; /* V4 0196 */', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_DA_FINAL_SUBMIT', @Marker = N'V4 0196';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_RA_FINAL_SUBMIT', @Marker = N'V4 0196';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
