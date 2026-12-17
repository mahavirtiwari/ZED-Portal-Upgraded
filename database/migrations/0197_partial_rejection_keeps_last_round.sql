-- V4 0197 (2026-12-17, certification test, Bronze ZEDMSME998371 Desktop + Onsite through NC 5 to partial rejection). Runs on
-- ZEDCS_V2_LIVE. Edits one procedure; safe to re-run (an edited procedure is left as it is).
--
-- SP_MONITORING_SEND_BACK_TO_ASSESSOR: a partial rejection is sent back from NC 1 on too (a level with one NC round); the round sent
-- back to is read from the Nc{n}Status flags, as before.
--
-- Corrected the same day (ZEDCS review: "don't change NcCount=6, it is the legacy marker for past the NC rounds"): this migration
-- first also kept NcCount at the last round in SP_ASSESSMENT_RA_FINAL_SUBMIT, SP_ASSESSMENT_DA_FINAL_SUBMIT and
-- SP_ASSESSMENT_DA_AUTO_REJECT and moved the partial rejections' NcCount back. Those parts are gone from here; 0198 undoes them on a
-- database where they were applied. Readers treat NcCount 6 at 7 / 17 as "partial rejection", the round from the Nc{n}Status flags.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50190, '0197 runs on ZEDCS_V2_LIVE.', 1;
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

-- The send back from a partial rejection, from NC 1 on.
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', 1,
 N'WHEN @NcNumber BETWEEN 2 AND 6 AND @CertiStatus IN (7, 17) THEN 1',
 N'WHEN @NcNumber BETWEEN 1 AND 6 AND @CertiStatus IN (7, 17) THEN 1   -- V4 0197 last round: a partial rejection is sent back from NC 1 on', -1),
-- 2026-12-17 (fresh-database check): without fix main/07 (deploys run -SkipFixes) the procedure has no state check, and its ELSE
-- already sends a partial rejection back from any round. Edit 1 is then absent; this comment only carries the marker.
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', 2,
 N'---THIS BLOCK IS TO CHECK AND UPDATE FROM QC TO ASSESSOR-------',
 N'---THIS BLOCK IS TO CHECK AND UPDATE FROM QC TO ASSESSOR-------   -- V4 0197 last round: a partial rejection is sent back from NC 1 on', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', @Marker = N'V4 0197 last round';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
