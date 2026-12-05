-- database\migrations\0143_dashboard_scope_agencies.sql  (ZEDCS_V2_LIVE only; after 0019, 0057, 0081, 0117). Safe to re-run.
--
-- 2026-12-05 (Operation Admin audit): the staff dashboard (SP_V4_DASHBOARD_ANALYTICS) of a login with a scope disagreed with
-- the lists of the same login:
--   1. States: the procedure matched the scope's states by the unit's plant state code (Msme.PStateId) only, while the lists
--      (ScopedUnits) match the code or the plant state name (PStateName); a unit whose stored code differs from its name's was
--      listed but not counted. @ScopeStateNames (the scope's state names, comma-separated) is matched as well.
--   2. Agencies: an operation admin limited to some assessment agencies (V4SubUsers.ScopeAgencies, migration 0087) counted the
--      whole portal. @ScopeAgencies (agency user ids, comma-separated) keeps only those agencies' applications
--      (MsmeCertifications.CertificationBodyUserId) and the units that have one, as the lists show them.
-- Both parameters default to NULL: other callers are unchanged. A pattern edit of the live definition (each text must be found
-- as reviewed, else nothing is changed); the marker is the new parameter's name in the definition.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50143, '0143 runs on ZEDCS_V2_LIVE.', 1;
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
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 1,
 N'@ScopeStates    varchar(1000) = NULL',
 N'@ScopeStates    varchar(1000) = NULL,
    -- V4 0143: the scope''s state names (matched with the codes) and its assessment agencies, comma-separated; NULL = no limit.
    @ScopeStateNames varchar(4000) = NULL,
    @ScopeAgencies  varchar(4000) = NULL', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 2,
 N'CHARINDEX('','' + CAST(M.PStateId AS varchar(12)) + '','', '','' + @ScopeStates + '','') > 0)',
 N'CHARINDEX('','' + CAST(M.PStateId AS varchar(12)) + '','', '','' + @ScopeStates + '','') > 0
           OR CHARINDEX('','' + UPPER(LTRIM(RTRIM(ISNULL(M.PStateName, '''')))) + '','', '','' + UPPER(ISNULL(@ScopeStateNames, '''')) + '','') > 0)', 1),
(N'dbo.SP_V4_DASHBOARD_ANALYTICS', 3,
 N'CREATE CLUSTERED INDEX IX_A ON #A (ZedId);',
 N'-- V4 0143: a login limited to some assessment agencies: their applications, and the units that have one.
    IF NULLIF(LTRIM(RTRIM(@ScopeAgencies)), '''') IS NOT NULL
    BEGIN
        DELETE A FROM #A A WHERE CHARINDEX('','' + LTRIM(RTRIM(ISNULL(A.CertificationBodyUserId, ''''))) + '','', '','' + REPLACE(@ScopeAgencies, '' '', '''') + '','') = 0;
        DELETE U FROM #U U WHERE NOT EXISTS (SELECT 1 FROM #A A WHERE A.ZedId = U.ZedId);
    END
    CREATE CLUSTERED INDEX IX_A ON #A (ZedId);', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_DASHBOARD_ANALYTICS', @Marker = N'@ScopeAgencies';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
