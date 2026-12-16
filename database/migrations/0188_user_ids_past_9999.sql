-- V4 0188 (2026-12-16, the user: "fix this", of: "the same ID problem exists on the certification and surveillance portals,
-- which still cut IDs to four digits"). Runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE. SP_INSERT_USER (a new agency or assessor)
-- made the ID number with RIGHT(CONCAT('00', n), 4): from 10000 on it keeps only the last four digits (ZEDAS0000, ZEDAA0001...),
-- repeating the IDs of the first users (Users.UserId has no unique index). As the handholding database (0187) and the old
-- portal's consultancy copy: FORMAT(n, '0000'), the same IDs up to 9999 and every digit after. Counters on 2026-12-16 (local copy):
-- main assessors 3653, agencies 81; surveillance assessors 10671 (past 9999: the old surveillance portal's ZEDBSA IDs), agencies 466.
-- Safe to re-run: an edited procedure is left as it is (marker "V4 0188 IDs").
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50188, '0188 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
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

IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_INSERT_USER', 1,
     N'SET @BodiesUserId =concat (''ZEDAA'',RIGHT(concat(''00'',convert(varchar(200),Next Value For BodiesSequence)),4))',
     N'SET @BodiesUserId = CONCAT(''ZEDAA'', FORMAT(NEXT VALUE FOR BodiesSequence, ''0000''))   -- V4 0188 IDs: every digit past 9999',
     1),
    (N'dbo.SP_INSERT_USER', 2,
     N'SET @AssessorsUserId =concat (@IdPrefix,RIGHT(concat(''00'',convert(varchar(200),Next Value For AssessorsSequence)),4))',
     N'SET @AssessorsUserId = CONCAT(@IdPrefix, FORMAT(NEXT VALUE FOR AssessorsSequence, ''0000''))   -- V4 0188 IDs',
     1);
ELSE
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_INSERT_USER', 1,
     N'SET @BodiesUserId =concat (''ZEDBSAA'',RIGHT(concat(''0000'',convert(varchar(200),Next Value For BodiesSequence)),4))',
     N'SET @BodiesUserId = CONCAT(''ZEDBSAA'', FORMAT(NEXT VALUE FOR BodiesSequence, ''0000''))   -- V4 0188 IDs: every digit past 9999',
     1),
    (N'dbo.SP_INSERT_USER', 2,
     N'SET @AssessorsUserId =concat (''ZEDBSA'',RIGHT(concat(''0000'',convert(varchar(200),Next Value For AssessorsSequence)),4))',
     N'SET @AssessorsUserId = CONCAT(''ZEDBSA'', FORMAT(NEXT VALUE FOR AssessorsSequence, ''0000''))   -- V4 0188 IDs',
     1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_INSERT_USER', @Marker = N'V4 0188 IDs';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
