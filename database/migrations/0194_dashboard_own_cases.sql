-- database\migrations\0194_dashboard_own_cases.sql  (ZEDCS_V2_LIVE only; after 0019, 0117, 0143). Safe to re-run.
--
-- 2026-12-17 (end-to-end test of Certification, Desktop + Onsite; the user: "fix all the issues"): the staff dashboard of an
-- assessment agency and of an assessor (SP_V4_DASHBOARD_ANALYTICS, @RoleId 2 / 3) did not count their own cases only.
--   1. The top tiles (Certified units, Bronze / Silver / Gold / ZED-X certified) counted every certification row of the units
--      the login has a case on, also the rows of other agencies and the earlier levels without an agency: "keep only my rows"
--      was DELETE ... WHERE NOT (CertificationBodyUserId = @UserId ...), and NOT (NULL) is not true, so a row whose agency or
--      assessors are NULL was kept. AGENCYX (Bronze 2, Silver 2, Gold 2, ZED-X 1) saw Certified 10-11, Bronze 5 and Silver 3
--      against 7 registered units. The columns are now compared through ISNULL.
--   2. The status cards of an agency / assessor counted a case by its certificate numbers only (Certified: SaCertificateNo or
--      DaCertificateNo; Assessment pending: neither, at any status, an NC raised or a rejection too), while the Master Admin's
--      cards (and the tiles) count the case's status (V4Cert: certified at 16, or at 6 when certified at the desktop). The
--      cards now count as the Master Admin's: Total without the cases still at payment (status 1), Assessment pending the same
--      statuses, Certified when the status says so (or a certificate number is there).
-- A pattern edit of the live definition (each text must be found as reviewed, else nothing is changed); the marker "V4 0194".
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50194, '0194 runs on ZEDCS_V2_LIVE.', 1;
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

-- One line each (the definition's line breaks are not part of any text found).
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
-- 1. Only the login's own certification rows (NULL-safe).
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 1,
 N'WHERE NOT ((@RoleId = ''2'' AND CertificationBodyUserId = @UserId)',
 N'WHERE NOT ((@RoleId = ''2'' AND ISNULL(CertificationBodyUserId, '''') = @UserId) /* V4 0194: NULL-safe, a row without an agency is not the login''s */', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 2,
 N'OR (@RoleId = ''3'' AND (DesktopAssessorId = @UserId OR SiteAssessorId = @UserId)));',
 N'OR (@RoleId = ''3'' AND (ISNULL(DesktopAssessorId, '''') = @UserId OR ISNULL(SiteAssessorId, '''') = @UserId)));', 1),
-- 2. The agency / assessor cards as the Master Admin's: Total without status 1.
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 3,
 N'ISNULL(SUM(CASE WHEN Certification = ''Bronze'' THEN 1 ELSE 0 END), 0) AS BronzeTotal,',
 N'ISNULL(SUM(CASE WHEN Certification = ''Bronze'' AND CertificationStatus <> 1 THEN 1 ELSE 0 END), 0) AS BronzeTotal,', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 4,
 N'ISNULL(SUM(CASE WHEN Certification = ''Silver'' THEN 1 ELSE 0 END), 0) AS SilverTotal,',
 N'ISNULL(SUM(CASE WHEN Certification = ''Silver'' AND CertificationStatus <> 1 THEN 1 ELSE 0 END), 0) AS SilverTotal,', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 5,
 N'ISNULL(SUM(CASE WHEN Certification = ''Gold'' THEN 1 ELSE 0 END), 0) AS GoldTotal,',
 N'ISNULL(SUM(CASE WHEN Certification = ''Gold'' AND CertificationStatus <> 1 THEN 1 ELSE 0 END), 0) AS GoldTotal,', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 6,
 N'ISNULL(SUM(CASE WHEN Certification = ''ZEDX'' THEN 1 ELSE 0 END), 0) AS ZedxTotal,',
 N'ISNULL(SUM(CASE WHEN Certification = ''ZEDX'' AND CertificationStatus <> 1 THEN 1 ELSE 0 END), 0) AS ZedxTotal,', 1),
-- Assessment pending: the Master Admin's statuses, and no certificate number.
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 7,
 N'AND HasDaCert = 0 AND HasSaCert = 0 AND (V4Desk = 0 OR (CertificationStatus < 6 AND CertificationStatus > 1)) THEN',
 N'AND HasDaCert = 0 AND HasSaCert = 0 AND ((V4Desk = 0 AND V4Cert = 0 AND CertificationStatus IN (2, 3, 5, 6, 8, 9, 13)) OR (V4Desk = 1 AND CertificationStatus IN (2, 3))) THEN', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 8,
 N'AND HasSaCert = 0 AND HasDaCert = 0 AND (V4Desk = 0 OR (CertificationStatus < 6 AND CertificationStatus > 1)) THEN',
 N'AND HasSaCert = 0 AND HasDaCert = 0 AND ((V4Desk = 0 AND V4Cert = 0 AND CertificationStatus IN (2, 3, 5, 6, 8, 9, 13)) OR (V4Desk = 1 AND CertificationStatus IN (2, 3))) THEN', 3),
-- Certified: the status says so, or a certificate number is there.
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 9,
 N'AND (HasDaCert = 1 OR HasSaCert = 1) THEN',
 N'AND (V4Cert = 1 OR HasDaCert = 1 OR HasSaCert = 1) THEN', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 10,
 N'AND (HasSaCert = 1 OR HasDaCert = 1) THEN',
 N'AND (V4Cert = 1 OR HasSaCert = 1 OR HasDaCert = 1) THEN', 3);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_DASHBOARD_ANALYTICS', @Marker = N'V4 0194';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
