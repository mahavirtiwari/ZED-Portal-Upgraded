-- V4 0183 (2026-12-16, the user on ZEDM000041, Bronze Desktop + Onsite, at the lead's NC review on the site assessment page: "The
-- MSME sent no site exterior photos in this NC round."). Runs on ZEDCS_V2_LIVE. Edits four procedures; safe to re-run (an edited
-- procedure is left as it is).
--
-- A Bronze unit's NC reply of site exterior photos is saved in MsmePhotos (SP_APP_MSME_INSERT_SITE_EXTERIOR, Bronze), which the
-- lead's NC review lists (SP_ASSESSMENT_DA_DETAILS_NC, Bronze); a site level's goes to SaPhotos. The visit's review (Validate and
-- Final Submit) looked in SaPhotos only, so a Bronze case with a visit could not close its site exterior NC. Each stage stays its own
-- (0182, the user: "Both are different assessment, do not link"):
--   SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR  in an NC round, a Bronze reply (MsmePhotos) gets the visit's Yes / No and remarks too
--   SP_ASSESSMENT_RA_FINAL_SUBMIT          a Bronze reply the visit's lead found 'No' keeps the NC open (raised again)
--   SP_APP_MSME_GET_NC_DETAILS_BY_TYPE     NC 1 of a Bronze case with a visit lists the visit's site exterior photos when the visit
--                                          found them 'No' (MsmeCertifications.IsSaVerified); from NC 2 the reply the lead found 'No'
--   SP_APP_MSME_INSERT_SITE_EXTERIOR       the unit's reply is accepted for that NC (before: only when the desktop rejected the photos)
-- The desktop's verdict on the photos is read in a Desktop only case only, as before.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50190, '0183 runs on ZEDCS_V2_LIVE.', 1;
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
        THROW 50190, @msg, 1;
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
            THROW 50191, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50194, @msg, 1;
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
        THROW 50192, @msg, 1;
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
        THROW 50193, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR', 1,
 N'UPDATE SaPhotos SET IsVerified=@IsSaVerified, AssessorRemarks=@SaAssessorRemarks, UpdatedDate=getdate()  where PhotoType in (''SiteExteriorPhotos'') and ZedId=@ZedId AND Certification=@CertificationType and NcCount=@NcCount',
 N'BEGIN
		UPDATE SaPhotos SET IsVerified=@IsSaVerified, AssessorRemarks=@SaAssessorRemarks, UpdatedDate=getdate()  where PhotoType in (''SiteExteriorPhotos'') and ZedId=@ZedId AND Certification=@CertificationType and NcCount=@NcCount
		-- V4 0183 site exterior: a Bronze unit''s NC reply is in MsmePhotos (SP_APP_MSME_INSERT_SITE_EXTERIOR)
		IF @CertificationType=''Bronze''
			UPDATE MsmePhotos SET IsVerified=@IsSaVerified, AssessorRemarks=@SaAssessorRemarks, UpdatedDate=getdate() where PhotoType in (''SiteExteriorPhotos'') and ZedId=@ZedId AND Certification=@CertificationType and NcCount=@NcCount
	END', 1),
(N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', 1,
 N'IF(select count(*) from SaPhotos where Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0',
 N'IF(select count(*) from SaPhotos where Certification=@CertificationType and ZedId=@ZedId and IsVerified=''No'' and NcCount=@NcCount)>0
				OR (@CertificationType=''Bronze'' AND EXISTS (SELECT 1 FROM MsmePhotos where Certification=@CertificationType and ZedId=@ZedId and PhotoType=''SiteExteriorPhotos'' and IsVerified=''No'' and NcCount=@NcCount))   -- V4 0183 site exterior: a Bronze reply is in MsmePhotos', 1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 1,
 N'and ZedId=@ZedId and IsVerified =''No'' and NcCount=@NcCount-1 and dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1   -- V4 0182 own stage: the desktop''s rejection in a Desktop only case only',
 N'and ZedId=@ZedId and IsVerified =''No'' and NcCount=@NcCount-1 and (dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 OR @NcCount > 1)   -- V4 0182 own stage, V4 0183 site exterior: NC 1 of a Desktop only case: the desktop''s rejection; from NC 2: the reply the lead found ''No''
		UNION ALL
		select S.Id,S.ZedId,S.Certification,S.PhotoId,S.Name,S.TimeStamp,S.Latitude,S.Longitude,S.PhotoType,S.EvidenceId,C.IsSaVerified IsVerified,C.SaAssessorRemarks AssessorRemarks,S.UpdatedDate,S.NcCount,S.Photo PhotoPath
		from SaPhotos S inner join MsmeCertifications C on (S.ZedId=C.ZedId and S.Certification=C.Certification)
		where S.PhotoType=''SiteExteriorPhotos'' and S.Certification=@CertificationType and S.ZedId=@ZedId and S.NcCount=0 and C.IsSaVerified=''No'' and @NcCount=1
			and ISNULL(dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType), 0) = 0   -- V4 0183 site exterior: NC 1 of a case with a visit: the visit''s photos it found ''No''', 1),
(N'dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR', 1,
 N'IF @NcCount>0 AND NOT EXISTS (SELECT * FROM MsmePhotos where ZedId=@ZedId and Certification=@CertificationType and NcCount=@NcCount-1 and PhotoType in (''SiteExteriorPhotos'') AND IsVerified=''No'')',
 N'IF @NcCount>0 AND NOT EXISTS (SELECT * FROM MsmePhotos where ZedId=@ZedId and Certification=@CertificationType and NcCount=@NcCount-1 and PhotoType in (''SiteExteriorPhotos'') AND IsVerified=''No''
				AND (dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 OR @NcCount > 1))   -- V4 0183 site exterior: NC 1 of a Desktop only case: the desktop''s rejection; from NC 2: the reply the lead found ''No''
			AND NOT (@NcCount = 1 AND ISNULL(dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType), 0) = 0
				AND EXISTS (SELECT * FROM MsmeCertifications where ZedId=@ZedId and Certification=@CertificationType and IsSaVerified=''No''))   -- NC 1 of a case with a visit: the visit''s', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR', @Marker = N'V4 0183 site exterior';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT', @Marker = N'V4 0183 site exterior';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', @Marker = N'V4 0183 site exterior';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR', @Marker = N'V4 0183 site exterior';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
