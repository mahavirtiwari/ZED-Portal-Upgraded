-- V4 0269 (2026-12-23, the user: "you have to follow the process as set in admin login. If it is desktop only, NC can be raised at
-- desktop only. If it is desktop plus onsite, NC will be raised at onsite only ... You have to just follow the admin rules. Why you
-- are not implementing this everywhere?"). Runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. Edits procedures; safe to re-run.
--
-- An NC belongs to the stage of the case's own flow (main: FN_V4_CASE_DESKTOP; a surveillance round: its AssessmentFlow), whatever
-- the level. The unit's list, the replies, the close and the review now all go by it. What still went by the level's name:
--   main, Silver / Gold / ZED-X Desktop only: the app looked for the visit's site exterior and products; the desktop's NC was not
--     listed, the reply went where the desktop does not look, and the round could not be reviewed.
--   Gold / ZED-X with a visit: a product NC (MsmeProducts) was looked for in SaProducts: never listed.
--   Silver / Gold / ZED-X from NC 2: site exterior photos accepted in NC 1 were asked again (the first visit's verdict was read).
--   surveillance, Bronze by visit (Remote / Onsite): the desktop's site exterior was read; the reply was not reviewed.
--   the close of these levels asked for no site exterior or product reply at all.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50273, '0269 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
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
-- Each edit's text must be found the expected number of times; at least one change is required.
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50273, @msg, 1;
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
            THROW 50274, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50277, @msg, 1;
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
        THROW 50275, @msg, 1;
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
        THROW 50276, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
BEGIN
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 1,
 N'IF @CertificationType = ''Bronze''',
 N'IF @CertificationType = ''Bronze'' OR dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1   -- V4 0269 own flow: a Desktop only case of any level: the desktop''s NC', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 2,
 N'(S.ZedId=C.ZedId and S.Certification=C.Certification) where PhotoType=''SiteExteriorPhotos'' and S.Certification=@CertificationType and S.ZedId=@ZedId and IsSaVerified =''No'' and S.NcCount=@NcCount-1',
 N'(S.ZedId=C.ZedId and S.Certification=C.Certification) where PhotoType=''SiteExteriorPhotos'' and S.Certification=@CertificationType and S.ZedId=@ZedId and CASE WHEN @NcCount > 1 THEN S.IsVerified ELSE C.IsSaVerified END =''No'' and S.NcCount=@NcCount-1   -- V4 0269 own flow: NC 1: the visit''s verdict; from NC 2: the reply the lead found ''No''', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 3,
 N'S.ZedId,S.Certification,PhotoId,Name,TimeStamp,Latitude,Longitude,PhotoType,EvidenceId,IsVerified,S.AssessorRemarks,',
 N'S.ZedId,S.Certification,PhotoId,Name,TimeStamp,Latitude,Longitude,PhotoType,EvidenceId,IsVerified,CASE WHEN @NcCount > 1 THEN S.AssessorRemarks ELSE ISNULL(NULLIF(S.AssessorRemarks, ''''), C.SaAssessorRemarks) END AssessorRemarks,', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 4,
 N'IF @CertificationType=''Silver''',
 N'IF 1 = 1   -- V4 0269 own flow: every level with a visit: the round''s products are in MsmeProducts (SP_ASSESSMENT_RA_FINAL_SUBMIT)', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 5,
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')',
 N'IF 1 = 0 /* V4 0269: done above for every level; the text below stays for 0172 / 0174, which look for it */ IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')', 1),
(N'dbo.SP_ASSESSMENT_DA_DETAILS_NC', 1,
 N'ELSE IF @Certification=''Bronze''',
 N'ELSE IF @Certification=''Bronze'' OR dbo.FN_V4_CASE_DESKTOP(@ZedId, @Certification) = 1   -- V4 0269 own flow: a Desktop only case of any level: the desktop''s round', 1),
(N'dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR', 1,
 N'IF @CertificationType = ''Bronze''',
 N'IF @CertificationType = ''Bronze'' OR dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1   -- V4 0269 own flow: a Desktop only case of any level: the desktop reviews the reply', 1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', 1,
 N'IF @CertificationType=''Bronze''',
 N'IF @CertificationType=''Bronze'' OR dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1   -- V4 0269 own flow: a Desktop only case of any level: the desktop reviews the reply', 1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', 2,
 N'IF @CertificationType=''Silver''',
 N'IF 1 = 1   -- V4 0269 own flow: every level with a visit, as Silver', 1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', 3,
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')',
 N'IF 1 = 0 /* V4 0269: done above for every level; the text below stays for 0172 / 0174, which look for it */ IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')', 1),
(N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', 1,
 N'IF(select count(*) from SaPhotos where PhotoType=''SiteExteriorPhotos'' and Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0',
 N'IF(select count(*) from SaPhotos where PhotoType=''SiteExteriorPhotos'' and Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0
		OR (@NcCount=0 AND EXISTS (SELECT 1 FROM MsmeCertifications where Certification=@CertificationType and ZedId=@ZedId and IsSaVerified=''No''))   -- V4 0269 own flow: as SP_ASSESSMENT_RA_FINAL_SUBMIT raises it
		OR (@CertificationType=''Bronze'' AND @NcCount>0 AND EXISTS (SELECT 1 FROM MsmePhotos where Certification=@CertificationType and ZedId=@ZedId and PhotoType=''SiteExteriorPhotos'' and IsVerified=''No'' and NcCount=@NcCount))', 1),
(N'dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT', 1,
 N'ELSE IF EXISTS(SELECT 1 FROM MsmeEvidences WHERE ZedId=@ZedId AND SectionType=@CertificationType AND NcCount=@NcCount and SyncedDate is null)',
 N'ELSE IF @CertificationType<>''Bronze'' AND ((@NcCount=1 AND dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 AND EXISTS (SELECT 1 FROM MsmePhotos P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=0 AND P.PhotoType=''SiteExteriorPhotos'' AND P.IsVerified=''No''))
				OR (@NcCount=1 AND NOT (dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1) AND EXISTS (SELECT 1 FROM SaPhotos S INNER JOIN MsmeCertifications C ON (S.ZedId=C.ZedId AND S.Certification=C.Certification)
					WHERE S.ZedId=@ZedId AND S.Certification=@CertificationType AND S.NcCount=0 AND S.PhotoType=''SiteExteriorPhotos'' AND C.IsSaVerified=''No''))
				OR (@NcCount>1 AND (EXISTS (SELECT 1 FROM MsmePhotos P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=@NcCount-1 AND P.PhotoType=''SiteExteriorPhotos'' AND P.IsVerified=''No'')
					OR EXISTS (SELECT 1 FROM SaPhotos S WHERE S.ZedId=@ZedId AND S.Certification=@CertificationType AND S.NcCount=@NcCount-1 AND S.PhotoType=''SiteExteriorPhotos'' AND S.IsVerified=''No''))))
			AND NOT EXISTS (SELECT 1 FROM MsmePhotos P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=@NcCount AND P.PhotoType=''SiteExteriorPhotos'')
			AND NOT EXISTS (SELECT 1 FROM SaPhotos S WHERE S.ZedId=@ZedId AND S.Certification=@CertificationType AND S.NcCount=@NcCount AND S.PhotoType=''SiteExteriorPhotos'')   /* V4 0269 own flow: every level: what the app lists is what the close asks for */
		BEGIN
			select 0 AllowFinalSubmit, CONCAT(''Site Exterior for NC '',@NcCount,'' is not synced. Please review.'') ErrorMessage
		END

		ELSE IF @CertificationType<>''Bronze'' AND EXISTS (SELECT 1 FROM MsmeProducts P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=@NcCount
				AND (CASE WHEN dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 THEN P.ProductPhoto ELSE P.SaProductPhoto END IS NULL OR CASE WHEN dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 THEN P.ProductDescriptionPhoto ELSE P.SaProductDescriptionPhoto END IS NULL))
		BEGIN
			select 0 AllowFinalSubmit, CONCAT(''Products for NC '',@NcCount,'' are not synced. Please review.'') ErrorMessage
		END

		ELSE IF EXISTS(SELECT 1 FROM MsmeEvidences WHERE ZedId=@ZedId AND SectionType=@CertificationType AND NcCount=@NcCount and SyncedDate is null)', 1);
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_DETAILS_NC', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT', @Marker = N'V4 0269 own flow';
END
GO
IF DB_NAME() LIKE N'%ZED_SURVEILLANCE'
BEGIN
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 1,
 N'(S.ZedId=C.ZedId and S.Certification=C.Certification) where PhotoType=''SiteExteriorPhotos'' and S.Certification=@CertificationType and S.ZedId=@ZedId and IsSaVerified =''No'' and S.NcCount=@NcCount-1',
 N'(S.ZedId=C.ZedId and S.Certification=C.Certification) where PhotoType=''SiteExteriorPhotos'' and S.Certification=@CertificationType and S.ZedId=@ZedId and CASE WHEN @NcCount > 1 THEN S.IsVerified ELSE C.IsSaVerified END =''No'' and S.NcCount=@NcCount-1   -- V4 0269 own flow: NC 1: the visit''s verdict; from NC 2: the reply the lead found ''No''', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 2,
 N'S.ZedId,S.Certification,PhotoId,Name,TimeStamp,Latitude,Longitude,PhotoType,EvidenceId,IsVerified,S.AssessorRemarks,',
 N'S.ZedId,S.Certification,PhotoId,Name,TimeStamp,Latitude,Longitude,PhotoType,EvidenceId,IsVerified,CASE WHEN @NcCount > 1 THEN S.AssessorRemarks ELSE ISNULL(NULLIF(S.AssessorRemarks, ''''), C.SaAssessorRemarks) END AssessorRemarks,', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 3,
 N'IF @CertificationType=''Silver''',
 N'IF 1 = 1   -- V4 0269 own flow: every level with a visit: the round''s products are in MsmeProducts (SP_ASSESSMENT_RA_FINAL_SUBMIT)', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 4,
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')',
 N'IF 1 = 0 /* V4 0269: done above for every level; the text below stays for 0172 / 0174, which look for it */ IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 5,
 N'from MsmePhotos where PhotoType=''SiteExteriorPhotos'' and Certification=@CertificationType and ZedId=@ZedId and IsVerified =''No'' and NcCount=@NcCount-1',
 N'from MsmePhotos where PhotoType=''SiteExteriorPhotos'' and Certification=@CertificationType and ZedId=@ZedId and IsVerified =''No'' and NcCount=@NcCount-1 and (ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@CertificationType ORDER BY Id DESC), '''') = ''Desktop'' OR @NcCount > 1)   -- V4 0269 own flow: a round on the desktop steps: the desktop''s; from NC 2: the reply the lead found ''No''
		UNION ALL
		select S.Id,S.ZedId,S.Certification,S.PhotoId,S.Name,S.TimeStamp,S.Latitude,S.Longitude,S.PhotoType,S.EvidenceId,C.IsSaVerified IsVerified,C.SaAssessorRemarks AssessorRemarks,S.UpdatedDate,S.NcCount,S.Photo PhotoPath
		from SaPhotos S inner join MsmeCertifications C on (S.ZedId=C.ZedId and S.Certification=C.Certification)
		where S.PhotoType=''SiteExteriorPhotos'' and S.Certification=@CertificationType and S.ZedId=@ZedId and S.NcCount=0 and C.IsSaVerified=''No'' and @NcCount=1
			and NOT (ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@CertificationType ORDER BY Id DESC), '''') = ''Desktop'')   -- NC 1 of a round by visit (Remote / Onsite): the visit''s', 1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', 1,
 N'IF @CertificationType=''Silver''',
 N'IF 1 = 1   -- V4 0269 own flow: every level with a visit, as Silver', 1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', 2,
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')',
 N'IF 1 = 0 /* V4 0269: done above for every level; the text below stays for 0172 / 0174, which look for it */ IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')', 1),
(N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', 1,
 N'IF(select count(*) from SaPhotos where PhotoType=''SiteExteriorPhotos'' and Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0',
 N'IF(select count(*) from SaPhotos where PhotoType=''SiteExteriorPhotos'' and Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0
		OR (@NcCount=0 AND EXISTS (SELECT 1 FROM MsmeCertifications where Certification=@CertificationType and ZedId=@ZedId and IsSaVerified=''No''))   -- V4 0269 own flow: as SP_ASSESSMENT_RA_FINAL_SUBMIT raises it
		OR (@CertificationType=''Bronze'' AND @NcCount>0 AND EXISTS (SELECT 1 FROM MsmePhotos where Certification=@CertificationType and ZedId=@ZedId and PhotoType=''SiteExteriorPhotos'' and IsVerified=''No'' and NcCount=@NcCount))', 1),
(N'dbo.SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR', 1,
 N'UPDATE SaPhotos SET IsVerified=@IsSaVerified, AssessorRemarks=@SaAssessorRemarks, UpdatedDate=getdate()  where PhotoType in (''SiteExteriorPhotos'') and ZedId=@ZedId AND Certification=@CertificationType and NcCount=@NcCount',
 N'BEGIN
		UPDATE SaPhotos SET IsVerified=@IsSaVerified, AssessorRemarks=@SaAssessorRemarks, UpdatedDate=getdate()  where PhotoType in (''SiteExteriorPhotos'') and ZedId=@ZedId AND Certification=@CertificationType and NcCount=@NcCount
		-- V4 0269 own flow: a Bronze unit''s NC reply is in MsmePhotos (SP_APP_MSME_INSERT_SITE_EXTERIOR), as on main (0183)
		IF @CertificationType=''Bronze''
			UPDATE MsmePhotos SET IsVerified=@IsSaVerified, AssessorRemarks=@SaAssessorRemarks, UpdatedDate=getdate() where PhotoType in (''SiteExteriorPhotos'') and ZedId=@ZedId AND Certification=@CertificationType and NcCount=@NcCount
		END', 1),
(N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1,
 N'IF(select count(*) from SaPhotos where Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0',
 N'IF(select count(*) from SaPhotos where Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0
				OR (@CertificationType=''Bronze'' AND EXISTS (SELECT 1 FROM MsmePhotos where Certification=@CertificationType and ZedId=@ZedId and PhotoType=''SiteExteriorPhotos'' and IsVerified=''No'' and NcCount=@NcCount))   -- V4 0269 own flow: a Bronze reply is in MsmePhotos, as on main (0183)', 1),
(N'dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT', 1,
 N'IF @NcCount>0',
 N'IF @NcCount>0 AND ((@NcCount=1 AND ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@CertificationType ORDER BY Id DESC), '''') = ''Desktop'' AND EXISTS (SELECT 1 FROM MsmePhotos P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=0 AND P.PhotoType=''SiteExteriorPhotos'' AND P.IsVerified=''No''))
				OR (@NcCount=1 AND NOT (ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@CertificationType ORDER BY Id DESC), '''') = ''Desktop'') AND EXISTS (SELECT 1 FROM SaPhotos S INNER JOIN MsmeCertifications C ON (S.ZedId=C.ZedId AND S.Certification=C.Certification)
					WHERE S.ZedId=@ZedId AND S.Certification=@CertificationType AND S.NcCount=0 AND S.PhotoType=''SiteExteriorPhotos'' AND C.IsSaVerified=''No''))
				OR (@NcCount>1 AND (EXISTS (SELECT 1 FROM MsmePhotos P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=@NcCount-1 AND P.PhotoType=''SiteExteriorPhotos'' AND P.IsVerified=''No'')
					OR EXISTS (SELECT 1 FROM SaPhotos S WHERE S.ZedId=@ZedId AND S.Certification=@CertificationType AND S.NcCount=@NcCount-1 AND S.PhotoType=''SiteExteriorPhotos'' AND S.IsVerified=''No''))))
			AND NOT EXISTS (SELECT 1 FROM MsmePhotos P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=@NcCount AND P.PhotoType=''SiteExteriorPhotos'')
			AND NOT EXISTS (SELECT 1 FROM SaPhotos S WHERE S.ZedId=@ZedId AND S.Certification=@CertificationType AND S.NcCount=@NcCount AND S.PhotoType=''SiteExteriorPhotos'')   /* V4 0269 own flow: what the app lists is what the close asks for (1 = refused here) */
	BEGIN
		select convert(bit,1) AllowFinalSubmit, CONCAT(''Site Exterior for NC '',@NcCount,'' is not synced. Please review.'') ErrorMessage
	END

	ELSE IF @NcCount>0 AND EXISTS (SELECT 1 FROM MsmeProducts P WHERE P.ZedId=@ZedId AND P.Certification=@CertificationType AND P.NcCount=@NcCount
				AND (CASE WHEN @CertificationType=''Bronze'' THEN P.ProductPhoto ELSE P.SaProductPhoto END IS NULL OR CASE WHEN @CertificationType=''Bronze'' THEN P.ProductDescriptionPhoto ELSE P.SaProductDescriptionPhoto END IS NULL))
	BEGIN
		select convert(bit,1) AllowFinalSubmit, CONCAT(''Products for NC '',@NcCount,'' are not synced. Please review.'') ErrorMessage
	END

	ELSE IF @NcCount>0 AND EXISTS(SELECT 1 FROM MsmeEvidences WHERE ZedId=@ZedId AND SectionType=@CertificationType AND NcCount=@NcCount and SyncedDate is null)
	BEGIN
		select convert(bit,1) AllowFinalSubmit, CONCAT(''One of the evidences in NC '',@NcCount,'' are not synced. Please review.'') ErrorMessage
	END

	ELSE IF @NcCount>0', 1);
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', @Marker = N'V4 0269 own flow';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT', @Marker = N'V4 0269 own flow';
END
GO

-- Replies already sent in an open round of a Desktop only Silver / Gold / ZED-X case are where the desktop reads them now (copied
-- once; nothing is removed), so the unit is not asked again.
IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
BEGIN
    UPDATE P SET ProductPhoto = RIGHT(P.SaProductPhoto, CHARINDEX('/', REVERSE('/' + P.SaProductPhoto)) - 1),
                 ProductDescriptionPhoto = RIGHT(P.SaProductDescriptionPhoto, CHARINDEX('/', REVERSE('/' + P.SaProductDescriptionPhoto)) - 1)
    FROM dbo.MsmeProducts P JOIN dbo.MsmeCertifications C ON C.ZedId = P.ZedId AND C.Certification = P.Certification AND C.NcCount = P.NcCount
    WHERE C.CertificationStatus = 4 AND P.NcCount > 0 AND P.Certification <> 'Bronze' AND P.ProductPhoto IS NULL AND P.SaProductPhoto IS NOT NULL
      AND P.SaProductDescriptionPhoto IS NOT NULL AND dbo.FN_V4_CASE_DESKTOP(P.ZedId, P.Certification) = 1;

    INSERT dbo.MsmePhotos (ZedId, Certification, PhotoType, PhotoId, Name, TimeStamp, Latitude, Longitude, PhotoExtension, NcCount, MsmeRemarks)
    SELECT S.ZedId, S.Certification, S.PhotoType, S.PhotoId, S.Name, S.TimeStamp, S.Latitude, S.Longitude, S.PhotoExtension, S.NcCount, S.MsmeRemarks
    FROM dbo.SaPhotos S JOIN dbo.MsmeCertifications C ON C.ZedId = S.ZedId AND C.Certification = S.Certification AND C.NcCount = S.NcCount
    WHERE C.CertificationStatus = 4 AND S.NcCount > 0 AND S.Certification <> 'Bronze' AND S.PhotoType = 'SiteExteriorPhotos'
      AND dbo.FN_V4_CASE_DESKTOP(S.ZedId, S.Certification) = 1
      AND NOT EXISTS (SELECT 1 FROM dbo.MsmePhotos P WHERE P.ZedId = S.ZedId AND P.Certification = S.Certification AND P.NcCount = S.NcCount AND P.PhotoType = 'SiteExteriorPhotos');
END
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
