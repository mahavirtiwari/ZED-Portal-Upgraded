-- V4 0182 (2026-12-15, the user on ZEDM000041, Bronze Desktop + Onsite: "Applicant is still not able to close the NC", the ZED
-- MSME app answering "This requirement has no open non-conformance."; then: "Both are different assessment, do not link ... We treat
-- site assessment as a own entity"). Runs on ZEDCS_V2_LIVE. Edits three procedures; safe to re-run (an edited procedure is left as
-- it is). It also corrects its own first version (commit cc0a194d, which took the desktop's OR the visit's answer).
--
-- Bronze's NC procedures were written when Bronze was assessed at the desktop only, so they read the desktop assessor's verdicts.
-- Since 2026-11-15 a Bronze case can have a site or remote visit, and in such a case the NC comes from the visit alone (0117: desktop
-- NCs only for a Desktop only case; SP_ASSESSMENT_RA_FINAL_SUBMIT raises it from SaConformance / IsSaVerified). Each stage is now
-- read on its own, by the case's flow (dbo.FN_V4_CASE_DESKTOP, 0117): Desktop only -> the desktop's verdict, any visit -> the visit's.
--   SP_APP_MSME_INSERT_REQUIREMENT      the unit's reply is accepted for a requirement the raising stage found 'No'
--                                       (before: the desktop's Conformance only, so a visit's NC could never be answered)
--   SP_APP_MSME_INSERT_PRODUCT_INFO     the same for a product (IsVerified / IsSaVerified)
--   SP_APP_MSME_GET_NC_DETAILS_BY_TYPE  the site exterior photos the desktop rejected are listed in a Desktop only case's NC only
--                                       (the visit raises no site exterior NC; before, the desktop's rejection showed in the visit's NC)
-- Nothing else changes: the reply is saved where Bronze's was (MsmePhotos / MsmeProducts), which the lead's NC review reads
-- (SP_ASSESSMENT_DA_DETAILS_NC, Bronze). The exemptions of the desktop still reach the visit through the parameter allocation only.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50182, '0182 runs on ZEDCS_V2_LIVE.', 1;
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
-- The first version of 0182 (either answer), where it ran:
(N'dbo.SP_APP_MSME_INSERT_REQUIREMENT', 1,
 N'NcCount=@NcCount-1 AND (Conformance=''No'' OR SaConformance=''No'') AND RequirementId=@Id)   -- V4 0182: the desktop''s or the visit''s NC',
 N'NcCount=@NcCount-1 AND CASE WHEN dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 THEN Conformance ELSE SaConformance END = ''No'' AND RequirementId=@Id)   -- V4 0182 own stage: the NC of the stage that raised it', -1),
-- The original:
(N'dbo.SP_APP_MSME_INSERT_REQUIREMENT', 2,
 N'NcCount=@NcCount-1 AND Conformance=''No'' AND RequirementId=@Id)',
 N'NcCount=@NcCount-1 AND CASE WHEN dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 THEN Conformance ELSE SaConformance END = ''No'' AND RequirementId=@Id)   -- V4 0182 own stage: the NC of the stage that raised it', -1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', 1,
 N'NcCount=@NcCount-1 AND (IsVerified=''No'' OR IsSaVerified=''No''))   -- V4 0182: the desktop''s or the visit''s NC',
 N'NcCount=@NcCount-1 AND CASE WHEN dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 THEN IsVerified ELSE IsSaVerified END = ''No'')   -- V4 0182 own stage: the NC of the stage that raised it', -1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', 2,
 N'NcCount=@NcCount-1 AND IsVerified=''No'')',
 N'NcCount=@NcCount-1 AND CASE WHEN dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1 THEN IsVerified ELSE IsSaVerified END = ''No'')   -- V4 0182 own stage: the NC of the stage that raised it', -1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', 1,
 N'and ZedId=@ZedId and IsVerified =''No'' and NcCount=@NcCount-1',
 N'and ZedId=@ZedId and IsVerified =''No'' and NcCount=@NcCount-1 and dbo.FN_V4_CASE_DESKTOP(@ZedId, @CertificationType) = 1   -- V4 0182 own stage: the desktop''s rejection in a Desktop only case only', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_INSERT_REQUIREMENT', @Marker = N'V4 0182 own stage';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', @Marker = N'V4 0182 own stage';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', @Marker = N'V4 0182 own stage';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
