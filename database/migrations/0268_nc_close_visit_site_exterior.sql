-- V4 0268 (2026-12-23, the user on a Bronze case closing NC 1 in the ZED MSME app: "I have uploaded all the pictures ... still it is
-- showing error message ... I am not able to see any site exterior picture"). Runs on ZEDCS_V2_LIVE. Edits one procedure; safe to
-- re-run (an edited procedure is left as it is).
--
-- SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT refused with "Site Exterior for NC 1 is not synced" when the DESKTOP assessor had found the
-- site exterior photos 'No', also in a case with a visit, where NC 1 is the visit's own (0182, 0183: the stages are not linked). The
-- app lists the site exterior there only when the visit found it 'No' (SP_APP_MSME_GET_NC_DETAILS_BY_TYPE) and the server takes no
-- reply otherwise (SP_APP_MSME_INSERT_SITE_EXTERIOR), so the unit could never close the round. The check now asks exactly for what
-- those two do:
--   NC 1 of a Desktop only case    the desktop's 'No' (as before)
--   NC 1 of a case with a visit    the visit's 'No' (MsmeCertifications.IsSaVerified) on its site exterior photos
--   from NC 2                      the unit's last reply the lead found 'No' (as before)
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50268, '0268 runs on ZEDCS_V2_LIVE.', 1;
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
        THROW 50268, @msg, 1;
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
            THROW 50269, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50272, @msg, 1;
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
        THROW 50270, @msg, 1;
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
        THROW 50271, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT', 1,
 N'PC.PhotoType=''SiteExteriorPhotos'' AND PC.IsVerified=''No''',
 N'PC.PhotoType=''SiteExteriorPhotos'' AND PC.IsVerified=''No'' AND (dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 OR @NcCount > 1) /* V4 0268 site exterior: NC 1 of a Desktop only case: the desktop''s ''No''; from NC 2: the reply the lead found ''No'' */', 1),
(N'dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT', 2,
 N'ELSE IF @CertificationType=''Bronze'' AND EXISTS (',
 N'ELSE IF @CertificationType=''Bronze'' AND @NcCount=1 AND ISNULL(dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType), 0) = 0   /* V4 0268 site exterior: NC 1 of a case with a visit: the visit''s ''No'' */
			AND EXISTS (SELECT 1 FROM SaPhotos S INNER JOIN MsmeCertifications C ON (S.ZedId=C.ZedId AND S.Certification=C.Certification)
				WHERE S.PhotoType=''SiteExteriorPhotos'' AND S.Certification=@CertificationType AND S.ZedId=@ZedId AND S.NcCount=0 AND C.IsSaVerified=''No'')
			AND NOT EXISTS (SELECT 1 FROM MsmePhotos CC WHERE CC.ZedId=@ZedId AND CC.NcCount=@NcCount AND CC.Certification=@CertificationType AND CC.PhotoType=''SiteExteriorPhotos'')
		BEGIN
			select 0 AllowFinalSubmit, CONCAT(''Site Exterior for NC '',@NcCount,'' is not synced. Please review.'') ErrorMessage
		END

		ELSE IF @CertificationType=''Bronze'' AND EXISTS (', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT', @Marker = N'V4 0268 site exterior';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
