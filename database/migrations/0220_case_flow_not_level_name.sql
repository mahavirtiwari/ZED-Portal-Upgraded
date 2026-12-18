-- Run on ZEDCS_V2_LIVE, after 0084, 0116 and 0117. Safe to re-run: an object already edited (marker "V4 0220") is skipped.
--
-- 2026-12-18 (the user: "Whatever admin login said, you have to follow that. If it said desktop plus on-site, you desktop plus
-- on-site ... If desktop only, it will be desktop only."): every level, Bronze included, follows its case's own flow
-- (MsmeCertifications.AssessmentFlow, taken from Admin when the case was submitted; 0117). These procedures still chose the
-- steps by the level's name or by the level's current mode:
--   SP_REPORT_GET_DETAILS          the report read the desktop answers, MsmeProducts and the MSME's photos for "Bronze" and the
--                                  visit's answers (SaConformance, SaProducts, SaPhotos) for every other level: a Bronze case with
--                                  a visit showed its desktop answers, a Silver / Gold case on Desktop only an empty report.
--                                  Now by FN_V4_CASE_DESKTOP; the first result set also returns V4DesktopOnly (used by the PDF).
--   SP_MOVING_ONE_STEP_BACK_OF_NC  Master Admin's NC step back sent a Bronze NC 1 back to 3 (desktop) and any other level to 13
--                                  (visit). Now by the NC's own status: a desktop NC (4) goes back to 3, a site NC (14) to 13.
--   SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD  asked for desktop permission (DesktopVerification = 1) whatever the
--                                  flow: a Remote / Onsite only case never reached a site-only agency. FN_V4_AGENCY_ELIGIBLE
--                                  already checks the permission the case's flow needs.
--   SP_MONITORING_DA_FINAL_SUBMIT  Bronze was certified at the desktop by name and a level whose current mode is Desktop by that
--                                  mode: now only when the case is Desktop only (a case with a visit goes on to it, status 6).
-- One transaction: an error changes nothing. A live definition that differs from the reviewed one is not changed (error).
GO
IF OBJECT_ID('tempdb..#V4_ALTER_MODULE') IS NOT NULL DROP PROCEDURE #V4_ALTER_MODULE;
GO
-- Runs @Def, an edited definition of the module @Id, as ALTER: the first word outside comments CREATE -> ALTER (CREATE OR
-- ALTER -> ALTER; permissions are kept), with the module's own ANSI_NULLS / QUOTED_IDENTIFIER (as 0079's helper).
CREATE PROCEDURE #V4_ALTER_MODULE @Id int, @Def nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @name nvarchar(300) = QUOTENAME(OBJECT_SCHEMA_NAME(@Id)) + N'.' + QUOTENAME(OBJECT_NAME(@Id)), @msg nvarchar(2048),
            @i int = 1, @j int, @k int, @len int = LEN(@Def + N'x') - 1;
    WHILE @i <= @len
    BEGIN
        IF SUBSTRING(@Def, @i, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @i += 1;
        ELSE IF SUBSTRING(@Def, @i, 2) = N'--'
        BEGIN
            SET @j = CHARINDEX(NCHAR(10), @Def, @i);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 1 END;
        END
        ELSE IF SUBSTRING(@Def, @i, 2) = N'/*'
        BEGIN
            SET @j = CHARINDEX(N'*/', @Def, @i + 2);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 2 END;
        END
        ELSE BREAK;
    END
    IF UPPER(SUBSTRING(@Def, @i, 6)) <> N'CREATE'
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @name, N': the definition does not start with CREATE.');
        THROW 50084, @msg, 1;
    END
    SET @Def = STUFF(@Def, @i, 6, N'ALTER');
    SET @j = @i + 5;
    WHILE SUBSTRING(@Def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
    IF UPPER(SUBSTRING(@Def, @j, 3)) IN (N'OR ', N'OR' + NCHAR(9), N'OR' + NCHAR(10), N'OR' + NCHAR(13))
    BEGIN
        SET @k = CHARINDEX(N'ALTER', @Def, @j);
        SET @Def = STUFF(@Def, @j, @k + 5 - @j, N'');
    END
    DECLARE @sql nvarchar(400) = (SELECT CONCAT(N'SET ANSI_NULLS ', CASE WHEN uses_ansi_nulls = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN uses_quoted_identifier = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;')
        FROM sys.sql_modules WHERE object_id = @Id);
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @Def;
    PRINT CONCAT(DB_NAME(), N'.', @name, N': edited.');
END
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @e TABLE (Obj nvarchar(200) NOT NULL, Seq int NOT NULL, Find nvarchar(400) NOT NULL, Expected int NOT NULL, Replacement nvarchar(800) NOT NULL);
INSERT @e VALUES
(N'dbo.SP_REPORT_GET_DETAILS', 1, N'SELECT @CurrentUrl=UrlName from UrlsMasterData', 1,
 N'SELECT @CurrentUrl=UrlName from UrlsMasterData
	/* V4 0220: the case''s own flow (0117) chooses the desktop or the visit answers, not the level''s name */
	DECLARE @V4Desk bit = dbo.FN_V4_CASE_DESKTOP(@ZedId, @Certification)'),
(N'dbo.SP_REPORT_GET_DETAILS', 2, N'IF @Certification=''Bronze''', 5, N'IF @V4Desk = 1 /* V4 0220 */'),
(N'dbo.SP_REPORT_GET_DETAILS', 3, N'Certification,CertificationStatus,PhotosPath', 2, N'Certification,CertificationStatus,PhotosPath, @V4Desk V4DesktopOnly'),
(N'dbo.SP_MOVING_ONE_STEP_BACK_OF_NC', 1, N'IF @CertificationType=''Bronze''', 1,
 N'IF EXISTS (SELECT 1 FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@CertificationType AND CertificationStatus=4) /* V4 0220: a desktop NC (4) goes back to 3, a site NC (14) to 13 */'),
(N'dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD', 1, N'RoleId = 2 AND DesktopVerification = 1 AND IsActive = 1', 4,
 N'RoleId = 2 /* V4 0220: the flow''s permission is FN_V4_AGENCY_ELIGIBLE''s */ AND IsActive = 1'),
(N'dbo.SP_MONITORING_DA_FINAL_SUBMIT', 1, N'IF @CertificationType=''Bronze''', 1,
 N'IF @CertificationType=''Bronze'' AND dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 /* V4 0220: Desktop only Bronze case */'),
(N'dbo.SP_MONITORING_DA_FINAL_SUBMIT', 2, N'ELSE IF dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Desktop''', 1,
 N'ELSE IF dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 /* V4 0220: the case''s flow, not the level''s mode */');

DECLARE @obj nvarchar(200), @id int, @def nvarchar(max), @find nvarchar(400), @rep nvarchar(800), @exp int, @n int, @msg nvarchar(2048);
DECLARE o CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT Obj FROM @e ORDER BY Obj;
OPEN o;
FETCH NEXT FROM o INTO @obj;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @id = OBJECT_ID(@obj, N'P');
    IF @id IS NULL PRINT CONCAT(DB_NAME(), N'.', @obj, N': not in this database, skipped.');
    ELSE IF CHARINDEX(N'V4 0220', OBJECT_DEFINITION(@id)) > 0 PRINT CONCAT(DB_NAME(), N'.', @obj, N': already edited.');
    ELSE
    BEGIN
        SET @def = OBJECT_DEFINITION(@id);
        DECLARE r CURSOR LOCAL FAST_FORWARD FOR SELECT Find, Expected, Replacement FROM @e WHERE Obj = @obj ORDER BY Seq;
        OPEN r;
        FETCH NEXT FROM r INTO @find, @exp, @rep;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @n = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
            IF @n <> @exp
            BEGIN
                SET @msg = CONCAT(DB_NAME(), N'.', @obj, N': "', @find, N'" found ', @n, N' time(s), expected ', @exp,
                    N'. The live definition differs from the reviewed one: nothing was changed.');
                THROW 50220, @msg, 1;
            END
            SET @def = REPLACE(@def, @find, @rep);
            FETCH NEXT FROM r INTO @find, @exp, @rep;
        END
        CLOSE r;
        DEALLOCATE r;
        EXEC #V4_ALTER_MODULE @Id = @id, @Def = @def;
    END
    FETCH NEXT FROM o INTO @obj;
END
CLOSE o;
DEALLOCATE o;
COMMIT TRANSACTION;
GO
IF OBJECT_ID('tempdb..#V4_ALTER_MODULE') IS NOT NULL DROP PROCEDURE #V4_ALTER_MODULE;
GO
