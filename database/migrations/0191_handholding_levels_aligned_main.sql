-- V4 0191 (2026-12-16, the user: "There is 2 type of flow one is for silver and another for gold ... Both are not aligned",
-- then "please fix all"). Runs on ZEDCS_V2_LIVE. The handholding procedures treated Silver and Gold differently where nothing
-- in the scheme asks for it; this makes them one flow (ZED-X follows the same rules):
-- 1. SP_CONSULTANCY_APP_MSME_STATUS (handholding page and payment check, HandholdingEligibility):
--    a. Silver's milestone stepper moved to "in progress" (2) only at status 6 and showed 5 for every Silver milestone once
--       the unit's last accepted handholding was Gold; Gold's at status 3 with no override. Silver now uses Gold's rule
--       (>16 -> 4, >8 -> 3, >2 -> 2, paid -> 1), as ZED-X already does in HandholdingEligibility.
--    b. GoldStatusOfNc1-3 read NcStatus without TOP 1 (Silver's has it): a second Gold row of one milestone made the
--       whole procedure fail ("Subquery returned more than 1 value") and the handholding page with it.
--    c. GoldRemoteStatus was always 0; it is worked out as SilverRemoteStatus is.
--    d. the level steppers (Bronze, Silver, Gold) read the latest row of a milestone: two rows of one milestone failed the
--       procedure the same way.
-- 2. SP_MONITORING_RA_APPLICANT_ACCEPTANCE ("Accept milestone"):
--    a. it accepted whichever level had a milestone at status 16, not the level the MSME accepted (as fix #72 in
--       database/fixes/main/07, which no deploy runs); with nothing of that level waiting it now does nothing.
--    b. at milestone 3 only Gold marked the unit's open technology upgradation (TuStatus 98: no more recommendations while
--       a TU application runs); every level does now, as TechnologyRecommendationController already refuses for all.
-- 3. SP_MSME_GET_DETAILS: ZEDXMilestone1-3 had no branch and fell to the certification ELSE (main data, not the
--    handholding record); they read ZED_CONSULTANT as Silver and Gold milestones do.
-- Safe to re-run: each procedure carries its marker ("V4 0191 ...") once edited and is then left as it is. The Find texts are
-- live's own (none is added by database/fixes); a definition that differs stops the migration with nothing changed.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50191, '0191 runs on ZEDCS_V2_LIVE.', 1;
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
        THROW 50180, @msg, 1;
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
            THROW 50181, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50184, @msg, 1;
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
        THROW 50182, @msg, 1;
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
        THROW 50183, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_CONSULTANCY_APP_MSME_STATUS', 1,
 N'WHEN CertificationStatus>8 THEN 3 WHEN CertificationStatus>=6 THEN 2 when IsSilverPaymentDone=1',
 N'WHEN CertificationStatus>8 THEN 3 WHEN CertificationStatus>2 THEN 2 when IsSilverPaymentDone=1',
 3),
(N'dbo.SP_CONSULTANCY_APP_MSME_STATUS', 2,
 N'(select CASE WHEN (@CompletedCertification = ''gold'') Then 5 WHEN CertificationStatus>16',
 N'(select CASE WHEN CertificationStatus>16',
 3),
(N'dbo.SP_CONSULTANCY_APP_MSME_STATUS', 3,
 N'isnull((select NcStatus from',
 N'isnull((select TOP 1 NcStatus from',
 3),
(N'dbo.SP_CONSULTANCY_APP_MSME_STATUS', 4,
 N'0 GoldRemoteStatus,',
 N'-- V4 0191 handholding: Gold''s remote status as Silver''s
		isnull((select TOP 1 case when ModeOfAssessment=''Remote Assessment'' and CertificationStatus>9 then 2  when ModeOfAssessment=''Remote Assessment'' and CertificationStatus=9 then 1 else 0 end as RemoteStatus from ZED_CONSULTANT.dbo.MsmeCertifications where zedid=@ZedId and Certification=''Gold'' and NcCount=1),0) GoldRemoteStatus,',
 1),
(N'dbo.SP_CONSULTANCY_APP_MSME_STATUS', 5,
 N'where M.zedid=@ZedId )',
 N'where M.zedid=@ZedId /* V4 0191 handholding: the latest row of a milestone */ AND NOT EXISTS (SELECT 1 FROM ZED_CONSULTANT.dbo.MsmeCertifications C2 WHERE C2.ZedId=C.ZedId AND C2.Certification=C.Certification AND C2.NcCount=C.NcCount AND C2.Id>C.Id) )',
 7),
(N'dbo.SP_MONITORING_RA_APPLICANT_ACCEPTANCE', 1,
 N'where zedid=@UserId and CertificationStatus=16',
 N'where zedid=@UserId and CertificationStatus=16 and Certification=ISNULL(NULLIF(@CertificationType, ''''), Certification)   -- V4 0191 accept: the level the MSME accepted',
 1),
(N'dbo.SP_MONITORING_RA_APPLICANT_ACCEPTANCE', 2,
 N'IF NOT EXISTS (select * from',
 N'IF @NcCount = 0 RETURN;   -- V4 0191 accept: no milestone of that level is waiting for acceptance

		IF NOT EXISTS (select * from',
 1),
(N'dbo.SP_MONITORING_RA_APPLICANT_ACCEPTANCE', 3,
 N'IF @NcCount=3 AND @CertificationType=''Gold''',
 N'IF @NcCount=3   -- V4 0191 accept: every level (was Gold only)',
 1),
(N'dbo.SP_MSME_GET_DETAILS', 1,
 N'ELSE IF @CertificationType=''Techupgrade''',
 N'ELSE IF @CertificationType=''ZEDXMilestone1''   -- V4 0191 ZED-X milestones: the handholding record, as Silver and Gold
	BEGIN
		exec ZED_CONSULTANT.[dbo].[SP_MSME_GET_DETAILS] null, @ZedId, ''ZEDX'', 1
	END

	ELSE IF @CertificationType=''ZEDXMilestone2''   -- V4 0191 ZED-X milestones: the handholding record, as Silver and Gold
	BEGIN
		exec ZED_CONSULTANT.[dbo].[SP_MSME_GET_DETAILS] null, @ZedId, ''ZEDX'', 2
	END

	ELSE IF @CertificationType=''ZEDXMilestone3''   -- V4 0191 ZED-X milestones: the handholding record, as Silver and Gold
	BEGIN
		exec ZED_CONSULTANT.[dbo].[SP_MSME_GET_DETAILS] null, @ZedId, ''ZEDX'', 3
	END

	ELSE IF @CertificationType=''Techupgrade''',
 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_CONSULTANCY_APP_MSME_STATUS', @Marker = N'V4 0191 handholding';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_RA_APPLICANT_ACCEPTANCE', @Marker = N'V4 0191 accept';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_GET_DETAILS', @Marker = N'V4 0191 ZED-X milestones';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
