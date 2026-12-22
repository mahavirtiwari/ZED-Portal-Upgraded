-- V4 0265 (2026-12-22, the user, on ZEDM000042_D_27, rejected while the Master Admin's observation was on it: "If any observation
-- raised, the case could not be certified. Similarly, the same rule will be applicable for the rejection also. Till the clearance of
-- the case, it could not be rejected"). Runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.
--   dbo.FN_V4_QO_HOLDS(ZedId, level)   1 while the case has a ZED quality observation that holds it: major / critical and not
--                                       closed by the ZED team (open or replied; 2026-12-22, the user: "This rule will apply only for
--                                       major and critical cases, means observations. For minor, do not hold"), the observations that
--                                       hold the agency's final submit (QualityObservations.BlockingSql in the portal; keep the two the same).
--   SP_ASSESSMENT_DA_AUTO_REJECT        the NC closure job (the portal's hourly sweep) leaves such a case at its NC round (4 / 14)
--                                       instead of moving it to partial rejection (7 / 17); the next run after the ZED team closes the
--                                       observation moves it (its NC date has passed).
-- The portal holds the other rejections itself (the agency's Reject, the sweep's final rejection, the assessor's final submit that
-- would partially reject). Edited by pattern on the live definition (#V4_EDIT_PROCEDURE, as 0262): main's procedure (0116 / 0198)
-- has "NcFinalClosureDt < GETDATE()" once, the surveillance one (0210) "NcFinalClosureDt<GETDATE()" in each of its six statements.
-- Safe to re-run (marker "V4 0265").
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE' OR DB_NAME() LIKE N'%ZED_SURVEILLANCE')
    THROW 50265, '0265 runs on ZEDCS_V2_LIVE and ZED_SURVEILLANCE.', 1;
IF COL_LENGTH(N'dbo.AssessorComments', N'QoSeverity') IS NULL
    THROW 50265, 'Run 0088 first.', 1;
GO
CREATE OR ALTER FUNCTION dbo.FN_V4_QO_HOLDS (@ZedId varchar(100), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0265: a major / critical ZED quality observation not yet closed holds the case's rejection (see the header of 0265).
    RETURN CASE WHEN EXISTS (SELECT 1 FROM dbo.AssessorComments WHERE ZedId = @ZedId AND Certification = @Level
        AND AssessmentType = 'QualityObs' AND ISNULL(QoStatus, 'Open') <> 'Closed' AND QoSeverity IN ('Major', 'Critical')) THEN 1 ELSE 0 END;
END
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
        THROW 52650, @msg, 1;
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
            THROW 52651, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 52654, @msg, 1;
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
        THROW 52652, @msg, 1;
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
        THROW 52653, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 1,
 N'NcFinalClosureDt < GETDATE()',
 N'NcFinalClosureDt < GETDATE() AND dbo.FN_V4_QO_HOLDS(ZedId, Certification) = 0 /* V4 0265 observation holds */',
 -1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', 2,
 N'NcFinalClosureDt<GETDATE()',
 N'NcFinalClosureDt<GETDATE() AND dbo.FN_V4_QO_HOLDS(ZedId, Certification) = 0 /* V4 0265 observation holds */',
 -1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', @Marker = N'V4 0265';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
