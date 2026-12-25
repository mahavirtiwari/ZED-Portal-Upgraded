-- database\migrations\0287_assessor_audit.sql  (ZEDCS_V2_LIVE and ZED_SURVEILLANCE; after 0285). Safe to re-run.
--
-- 2026-12-25 (assessor audit):
--   1. SP_ASSESSMENT_DA_FINAL_SUBMIT copied a product found not valid into the next NC round for every level of the unit: a Bronze
--      submit also wrote an NC product into the unit's Silver record. Only the submitted level's products now (as the RA procedure).
--   2. SP_V4_DASHBOARD_ANALYTICS counted a case the desktop assessor declined as still theirs until the agency allotted it again
--      (their work list, the user management counts and the linkage already leave it out).
--   3. SP_APP_SA_SAVE_PHOTOS (main): a photo sent again after a failed sync was stored twice; the same photo of the same part is
--      replaced, as on Surveillance.
-- Pattern edit as 0285: the text must be found as reviewed, else nothing is changed; the marker is the comment "V4 0287".
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_SURVEILLANCE')
    THROW 50287, '0287 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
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
        -- Expect -1 (2026-11-28): optional, for text an optional fix script adds (database\fixes, not run by the deploy).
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
        -- Only optional replacements, none found: the procedure has nothing this migration changes.
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': nothing to edit here (its optional text is not in this database), left as it is.');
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

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', 1,
 N'FROM MsmeProducts WHERE zedid=@ZedId and IsVerified=''No'' and NcCount=@NcCount',
 N'FROM MsmeProducts WHERE zedid=@ZedId and Certification=@CertificationType /* V4 0287 */ and IsVerified=''No'' and NcCount=@NcCount', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 1,
 N'(@RoleId = ''3'' AND (C.DesktopAssessorId = @UserId OR C.SiteAssessorId = @UserId))',
 N'(@RoleId = ''3'' AND ((C.DesktopAssessorId = @UserId AND (ISNULL(C.DesktopReasonForRejection, '''') = '''' OR C.DesktopAccepted = 1) /* V4 0287 */) OR C.SiteAssessorId = @UserId))', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 2,
 N'C.CertificationBodyUserId, C.DesktopAssessorId, C.SiteAssessorId',
 N'C.CertificationBodyUserId, CASE WHEN ISNULL(C.DesktopReasonForRejection, '''') = '''' OR C.DesktopAccepted = 1 THEN C.DesktopAssessorId END /* V4 0287 */ AS DesktopAssessorId, C.SiteAssessorId', 1);
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_APP_SA_SAVE_PHOTOS', 1,
     N'INSERT INTO SaPhotos (',
     N'DELETE FROM SaPhotos WHERE ZedId = @ZedId AND Certification = @CertificationType AND PhotoType = @PhotoType AND ISNULL(EvidenceId, 0) = ISNULL(TRY_CAST(@EvidenceId AS bigint), 0) AND PhotoId IN (SELECT PhotoId FROM @PhotoList); /* V4 0287 */

	INSERT INTO SaPhotos (', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT', @Marker = N'V4 0287';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_DASHBOARD_ANALYTICS', @Marker = N'V4 0287';
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_SA_SAVE_PHOTOS', @Marker = N'V4 0287';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
