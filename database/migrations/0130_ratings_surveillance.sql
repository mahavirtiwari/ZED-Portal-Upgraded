-- V4 0130, surveillance part (2026-12-03, the product owner approved the Ratings module). Runs on ZED_SURVEILLANCE, after 0102 and
-- after 0130_ratings.sql on ZEDCS_V2_LIVE (whose FN_V4_RATING_MODE / _SKIP / _NOTE and dbo.RatingScores it reads). Safe to re-run.
--
-- The surveillance round robin with the ratings (Admin -> Ratings -> Allotment use, surveillance; off = exactly as before):
--   SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED   0102's choice (same rules and order), then the rated pass on its candidates: an agency
--                                          whose turn the rating skips is passed over unless every candidate is; the note of a skip
--                                          is an OUTPUT and is also kept in SESSION_CONTEXT('V4RatingNote')
--   SP_V4_SURVEILLANCE_NEXT_AGENCY         now calls it (same parameters; 0102's marker V4_0102 kept)
--   SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN  0102's, with the note on its AgencyAllotmentHistory row (Descrip)
--   the three payment procedures           0102's history INSERT gains the note (Descrip); 0102's own marker, the EXEC line, stays
-- If 0102 runs again (a deploy re-runs the migrations in order), it puts back its own SP_V4_SURVEILLANCE_NEXT_AGENCY until this file
-- runs after it: the round robin works throughout, only without the ratings in between.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZED_SURVEILLANCE'
    THROW 50130, '0130_ratings_surveillance runs on ZED_SURVEILLANCE.', 1;
IF OBJECT_ID(N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY', N'P') IS NULL
    THROW 50130, 'Run 0102 first.', 1;
IF OBJECT_ID(N'ZEDCS_V2_LIVE.dbo.FN_V4_RATING_SKIP') IS NULL
    THROW 50130, 'Run 0130_ratings.sql on ZEDCS_V2_LIVE first.', 1;
GO

-- ---------------------------------------------------------------------------------------------------------
-- The pattern-edit helper of 0086 / 0116 (temporary, dropped at the end): each text must be found as reviewed, else nothing changes.
-- ---------------------------------------------------------------------------------------------------------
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


GO
-- 0102's choice (SP_V4_SURVEILLANCE_NEXT_AGENCY, same rules and order), then the rated pass on its candidates: those whose turn the
-- rating skips (main's FN_V4_RATING_SKIP, Admin -> Ratings -> Allotment use, surveillance) are passed over unless every candidate is.
CREATE OR ALTER PROCEDURE dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED
(
    @ZedId varchar(50),
    @Certification varchar(50),
    @Agency varchar(100) = NULL OUTPUT,
    @Note varchar(400) = NULL OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    -- V4_0130 (2026-12-03): the next agency for a surveillance round (V4_0102's rules: never the agency that certified the unit),
    -- with the ratings' skip. The note is also kept in SESSION_CONTEXT('V4RatingNote') for the payment procedures' history row.
    SET @Agency = NULL;
    SET @Note = NULL;
    EXEC sys.sp_set_session_context @key = N'V4RatingNote', @value = NULL;

    DECLARE @StateId varchar(50), @StateName varchar(200), @Nic varchar(10), @Activity varchar(200), @District varchar(100),
            @Category varchar(20), @Desktop bit = 0, @LastId bigint;

    SELECT TOP 1 @StateId = LTRIM(RTRIM(CAST(StateId AS varchar(50)))), @StateName = LTRIM(RTRIM(PStateName)),
           @Nic = LEFT(LTRIM(ISNULL(TwoDigitActivity, '')), 2), @Activity = LTRIM(RTRIM(ISNULL(Activity, '')))
    FROM dbo.Msme WHERE ZedId = @ZedId;
    IF @@ROWCOUNT = 0 RETURN;
    SELECT TOP 1 @District = LTRIM(RTRIM(LgDistrictCode)) FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId;

    SELECT TOP 1 @Category = SectorType FROM ZEDCS_V2_LIVE.dbo.Sectors
    WHERE LTRIM(RTRIM(SectorCode)) = @Nic AND SectorType IN ('Manufacturing', 'Services');
    IF @Category IS NULL AND @Activity <> ''
        SET @Category = CASE WHEN @Activity LIKE 'Manuf%' THEN 'Manufacturing' ELSE 'Services' END;

    IF @Certification <> 'Bronze'
        SELECT @Desktop = CASE WHEN AssessmentMode = 'Desktop' THEN 1 ELSE 0 END
        FROM ZEDCS_V2_LIVE.dbo.SectionTypes WHERE SectionType = @Certification;

    DECLARE @Excluded TABLE (UserId varchar(100) NOT NULL PRIMARY KEY);
    INSERT @Excluded (UserId)
    SELECT DISTINCT LTRIM(RTRIM(CertificationBodyUserId)) FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications
    WHERE ZedId = @ZedId AND Certification = @Certification AND LTRIM(RTRIM(ISNULL(CertificationBodyUserId, ''))) <> '';

    DECLARE @C TABLE (UserId varchar(100) NOT NULL PRIMARY KEY, Id bigint NOT NULL, InDistrict bit NOT NULL, Skip bit NOT NULL DEFAULT (0));
    INSERT @C (UserId, Id, InDistrict)
    SELECT x.UserId, x.Id, x.InDistrict FROM (
    SELECT LTRIM(RTRIM(U.UserId)) AS UserId, U.Id,
           CASE WHEN EXISTS (SELECT 1 FROM dbo.AgencyUserDistricts D WHERE D.UserId = U.UserId AND LTRIM(RTRIM(D.Districts)) = @District) THEN 1 ELSE 0 END AS InDistrict,
           ROW_NUMBER() OVER (PARTITION BY LTRIM(RTRIM(U.UserId)) ORDER BY U.Id) AS Rn
    FROM dbo.Users U
    WHERE U.RoleId = 2 AND U.IsActive = 1 AND LTRIM(RTRIM(ISNULL(U.UserId, ''))) <> ''
      AND EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.Users M WHERE M.UserId = U.UserId AND M.RoleId = 2 AND M.IsActive = 1)
      AND LTRIM(RTRIM(U.UserId)) NOT IN (SELECT UserId FROM @Excluded)
      AND (
            (@Certification = 'Bronze' AND U.AllowBronzeSurveillance = 1 AND LTRIM(RTRIM(U.TuPreferredState)) = @StateId)
         OR (@Certification <> 'Bronze'
             AND (CASE WHEN @Desktop = 1 THEN U.DesktopVerification ELSE U.SiteVerification END) = 1
             AND (NOT EXISTS (SELECT 1 FROM dbo.AgencyUserStates S WHERE S.UserId = U.UserId AND S.RoleId = 2)
                  OR EXISTS (SELECT 1 FROM dbo.AgencyUserStates S WHERE S.UserId = U.UserId AND S.RoleId = 2 AND LTRIM(RTRIM(S.States)) = @StateName)))
          )
      AND (NOT EXISTS (SELECT 1 FROM dbo.UserNicSectors N WHERE N.UserId = U.UserId AND N.RoleId = 2)
           OR EXISTS (SELECT 1 FROM dbo.UserNicSectors N WHERE N.UserId = U.UserId AND N.RoleId = 2 AND LTRIM(RTRIM(N.NicSectorCode)) = @Nic))
      AND (@Category IS NULL OR U.SectorActivity IS NULL OR U.SectorActivity NOT IN ('Manufacturing', 'Services') OR U.SectorActivity = @Category)
    ) AS x WHERE x.Rn = 1;

    -- Bronze: the agencies of the unit's district first (the legacy round robin's rule).
    IF @Certification = 'Bronze' AND EXISTS (SELECT 1 FROM @C WHERE InDistrict = 1)
        DELETE @C WHERE InDistrict = 0;

    SELECT @LastId = U.Id FROM dbo.Users U
    WHERE U.UserId = (SELECT TOP 1 AgencyId FROM dbo.AgencyAllotmentHistory WHERE AllotType = 'Auto' AND CertificationType = @Certification ORDER BY Id DESC);

    SELECT TOP 1 @Agency = UserId FROM @C WHERE Id > ISNULL(@LastId, -1) ORDER BY Id;
    IF @Agency IS NULL
        SELECT TOP 1 @Agency = UserId FROM @C ORDER BY Id;

    IF @Agency IS NOT NULL AND ZEDCS_V2_LIVE.dbo.FN_V4_RATING_MODE('surveillance') <> 'off'
    BEGIN
        UPDATE @C SET Skip = ZEDCS_V2_LIVE.dbo.FN_V4_RATING_SKIP('surveillance', 'AssessmentAgency', 'Surveillance', UserId, @ZedId + '|' + @Certification);
        IF EXISTS (SELECT 1 FROM @C WHERE Skip = 0) AND EXISTS (SELECT 1 FROM @C WHERE Skip = 1 AND UserId = @Agency)
        BEGIN
            DECLARE @Rated varchar(100) = NULL;
            SELECT TOP 1 @Rated = UserId FROM @C WHERE Skip = 0 AND Id > ISNULL(@LastId, -1) ORDER BY Id;
            IF @Rated IS NULL
                SELECT TOP 1 @Rated = UserId FROM @C WHERE Skip = 0 ORDER BY Id;
            SET @Note = ZEDCS_V2_LIVE.dbo.FN_V4_RATING_NOTE('surveillance', 'AssessmentAgency', 'Surveillance', @Agency, @Rated);
            SET @Agency = @Rated;
            EXEC sys.sp_set_session_context @key = N'V4RatingNote', @value = @Note;
        END
    END
END
GO
CREATE OR ALTER PROCEDURE dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY
(
    @ZedId varchar(50),
    @Certification varchar(50),
    @Agency varchar(100) = NULL OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    -- V4_0102 (2026-11-19): the next agency for a surveillance round; never the agency that certified the unit.
    -- V4_0130: the choice (with the ratings' skip) is SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED's.
    EXEC dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED @ZedId, @Certification, @Agency OUTPUT;
END
GO
CREATE OR ALTER PROCEDURE [dbo].[SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN]
(
    @ZedId varchar(50) = NULL,
    @CertificationType varchar(50) = NULL
)
AS
BEGIN
    SET NOCOUNT ON;
    -- V4_0102 (2026-11-19): the agency comes from SP_V4_SURVEILLANCE_NEXT_AGENCY (never the certifying agency).
    -- V4_0130: through SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED, with its ratings' note on the history row.
    DECLARE @NextUserId varchar(100) = NULL, @Note varchar(400) = NULL;
    EXEC dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED @ZedId, @CertificationType, @NextUserId OUTPUT, @Note OUTPUT;
    IF @NextUserId IS NULL RETURN;

    UPDATE MsmeCertifications SET CertificationBodyUserId = @NextUserId, AutoAllocationDate = GETDATE()
    WHERE ZedId = @ZedId AND Certification = @CertificationType AND CertificationBodyUserId IS NULL AND NcCount = 0;
    IF @@ROWCOUNT > 0
        INSERT INTO AgencyAllotmentHistory (AgencyId, ZedId, CertificationType, AllotType, Descrip, CreatedDate)
        VALUES (@NextUserId, @ZedId, @CertificationType, 'Auto', @Note, GETDATE());
END
GO
-- The payment procedures (0102's edit): their history row gains the note SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED left in the session.
DECLARE @find nvarchar(400) = N'INSERT INTO AgencyAllotmentHistory (AgencyId, ZedId, CertificationType, AllotType, CreatedDate) VALUES (@Agency, @ZedId, @Certification, ''Auto'', GETDATE());';
DECLARE @with nvarchar(600) = N'INSERT INTO AgencyAllotmentHistory (AgencyId, ZedId, CertificationType, AllotType, Descrip, CreatedDate) VALUES (@Agency, @ZedId, @Certification, ''Auto'', CAST(SESSION_CONTEXT(N''V4RatingNote'') AS varchar(400)), GETDATE()); -- V4_0130';
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect)
SELECT p.Obj, 1, @find, @with, 1
FROM (VALUES (N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS'), (N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS'),
             (N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO')) AS p (Obj);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4_0130';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS', @Marker = N'V4_0130';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO', @Marker = N'V4_0130';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0130 surveillance ratings are in place.');
GO
