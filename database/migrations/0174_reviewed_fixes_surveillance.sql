-- 0174_reviewed_fixes_surveillance.sql  (ZED_SURVEILLANCE only)
-- 2026-12-15 (procedure review, approved by the user): the reviewed fix scripts below were never part of a deploy
-- (the deploy runs with -SkipFixes). This migration runs them in APPLY so every deploy carries them:
--   database/fixes/surveillance/01_login_master_passwords.sql: master passwords in the Surveillance login procedures (#27)
--   database/fixes/surveillance/06_mail_details_no_passwords.sql: no portal password in SP_EMAIL_GET_DETAILS(_FA) (#35)
--   database/fixes/surveillance/08_zedx_levels.sql: ZED-X and the other V4 site levels in the surveillance procedures
-- Each part is the fix script as reviewed, without its USE line and with @Mode = 'APPLY'. The edits are made by pattern
-- on the definitions read at run time; a second run finds every edit in place and changes nothing. If a live
-- definition differs from the reviewed text, the part raises an error, changes nothing, and the deploy stops here.
-- A later migration that rewrites one of these procedures must keep these edits. The undo of each procedure is its
-- definition in database/schema (or the cut-over log of the deploy that ran this).
IF DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE' THROW 50174, N'0174_reviewed_fixes_surveillance.sql runs on ZED_SURVEILLANCE only.', 1;
GO

-- =====================================================================================================================
-- database/fixes/surveillance/01_login_master_passwords.sql (reviewed fix; its header there says what it changes and what it breaks)
-- =====================================================================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
-- ---------------------------------------------------------------------------------------------------------
-- Helper (temporary procedure, dropped at the end of this script). Identical in every script of database\fixes.
--
-- #V4_FIX_PROCEDURE reads the CURRENT definition of one procedure from this database, edits it by pattern
-- (it never needs to know a password, key or ZED ID), and then either prints the edited definition (PREVIEW)
-- or runs it as CREATE OR ALTER PROCEDURE (APPLY; permissions are kept, ANSI_NULLS / QUOTED_IDENTIFIER as the
-- procedure had them). Rules, each switched on per call:
--   @NeutralisePasswordLiterals  "@Password = '<literal>'" becomes "1=0" and "@Password != / <> '<literal>'"
--                                becomes "1=1", so a typed master password is treated like any wrong password.
--   @StripSensitiveComments      removes -- and /* */ comments that contain a quote, a ZED-style id
--                                (ZED<letters>...<digit>) or the words pass / pwd / secret / token / key
--                                (example calls with real ids and passwords).
--   @RemoveTestAmountLists       removes "IF @ZedId IN ('...', ...) BEGIN SET @AmountToBePaid = 1.00 END".
--   @NullLiteralsAliasedAs       comma list of column aliases: "'<literal>' Alias" becomes
--                                "CAST(NULL AS varchar(100)) Alias" (same result-set shape, no value).
--   @Find / @Replace             one plain-text replacement (case-insensitive) applied after the rules.
-- @Expect... : how many matches the reviewed local definition had. A different non-zero count means the live
-- definition differs: nothing is changed and an error is raised (diff it and adapt the call). Zero matches on
-- every rule means the fix is already in place: nothing is changed.
-- After the edit, every removed literal value is searched for in the new text; if it still occurs anywhere
-- the script stops (nothing is changed).
-- ---------------------------------------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#V4_FIX_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_FIX_PROCEDURE;
GO
CREATE PROCEDURE #V4_FIX_PROCEDURE
    @Procedure                  nvarchar(300),
    @Mode                       varchar(10),
    @NeutralisePasswordLiterals bit = 0,
    @ExpectPasswordLiterals     int = NULL,
    @StripSensitiveComments     bit = 1,
    @RemoveTestAmountLists      bit = 0,
    @ExpectTestAmountLists      int = NULL,
    @NullLiteralsAliasedAs      nvarchar(1000) = NULL,
    @ExpectNulledLiterals       int = NULL,
    @Find                       nvarchar(4000) = NULL,
    @Replace                    nvarchar(4000) = NULL,
    @ExpectFind                 int = NULL
AS
BEGIN
    SET NOCOUNT ON;
    IF @Mode NOT IN ('PREVIEW', 'APPLY') BEGIN RAISERROR('@Mode must be PREVIEW or APPLY.', 16, 1); RETURN; END

    DECLARE @objId int = OBJECT_ID(@Procedure, 'P');
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@objId);
    IF @def IS NULL
    BEGIN
        RAISERROR('%s: not found (or encrypted) in this database; skipped.', 10, 1, @Procedure) WITH NOWAIT;
        RETURN;
    END
    DECLARE @ansiNulls bit, @quotedId bit;
    SELECT @ansiNulls = uses_ansi_nulls, @quotedId = uses_quoted_identifier FROM sys.sql_modules WHERE object_id = @objId;

    ------------------------------------------------------------------ tokenise
    -- kinds: S whitespace, C comment, L string literal, W word / identifier / number, P any other character
    DECLARE @t TABLE (pos int NOT NULL PRIMARY KEY, kind char(1) NOT NULL, txt nvarchar(max) NOT NULL);
    DECLARE @len int = LEN(@def + N'x') - 1, @i int = 1, @n int = 0, @j int, @a int, @b int, @depth int,
            @c nchar(1), @c2 nchar(1), @k char(1);
    WHILE @i <= @len
    BEGIN
        SET @c = SUBSTRING(@def, @i, 1); SET @c2 = SUBSTRING(@def, @i + 1, 1);
        IF @c IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13))
        BEGIN
            SET @j = @i + 1;
            WHILE @j <= @len AND SUBSTRING(@def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
            SET @k = 'S';
        END
        ELSE IF @c = N'-' AND @c2 = N'-'
        BEGIN
            SET @a = CHARINDEX(NCHAR(10), @def, @i); SET @b = CHARINDEX(NCHAR(13), @def, @i);
            SET @j = CASE WHEN @a = 0 AND @b = 0 THEN @len + 1 WHEN @a = 0 THEN @b WHEN @b = 0 THEN @a
                          WHEN @a < @b THEN @a ELSE @b END;
            SET @k = 'C';
        END
        ELSE IF @c = N'/' AND @c2 = N'*'
        BEGIN
            SET @j = @i + 2; SET @depth = 1;
            WHILE @depth > 0
            BEGIN
                SET @a = CHARINDEX(N'/*', @def, @j); SET @b = CHARINDEX(N'*/', @def, @j);
                IF @b = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF @a > 0 AND @a < @b BEGIN SET @depth += 1; SET @j = @a + 2; END
                ELSE BEGIN SET @depth -= 1; SET @j = @b + 2; END
            END
            SET @k = 'C';
        END
        ELSE IF @c = N'''' OR (@c IN (N'N', N'n') AND @c2 = N'''')
        BEGIN
            SET @j = @i + CASE WHEN @c = N'''' THEN 1 ELSE 2 END;
            WHILE 1 = 1
            BEGIN
                SET @j = CHARINDEX(N'''', @def, @j);
                IF @j = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF SUBSTRING(@def, @j + 1, 1) = N'''' SET @j += 2;
                ELSE BEGIN SET @j += 1; BREAK; END
            END
            SET @k = 'L';
        END
        ELSE IF @c IN (N'[', N'"')
        BEGIN
            SET @c2 = CASE WHEN @c = N'[' THEN N']' ELSE N'"' END;
            SET @j = @i + 1;
            WHILE 1 = 1
            BEGIN
                SET @j = CHARINDEX(@c2, @def, @j);
                IF @j = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF SUBSTRING(@def, @j + 1, 1) = @c2 SET @j += 2;
                ELSE BEGIN SET @j += 1; BREAK; END
            END
            SET @k = 'W';
        END
        ELSE IF @c LIKE N'[A-Za-z0-9_@#$.]'
        BEGIN
            SET @j = @i + 1;
            WHILE @j <= @len AND SUBSTRING(@def, @j, 1) LIKE N'[A-Za-z0-9_@#$.]' SET @j += 1;
            SET @k = 'W';
        END
        ELSE BEGIN SET @j = @i + 1; SET @k = 'P'; END
        SET @n += 1;
        INSERT @t (pos, kind, txt) VALUES (@n, @k, SUBSTRING(@def, @i, @j - @i));
        SET @i = @j;
    END

    DECLARE @removed TABLE (val nvarchar(max) NOT NULL);
    DECLARE @pw int = 0, @cm int = 0, @tl int = 0, @nl int = 0, @fc int = 0,
            @p int, @q int, @r int, @s int, @op nvarchar(4), @prev nvarchar(max), @ok bit, @w int, @wt nvarchar(40);
    DECLARE @want TABLE (n int PRIMARY KEY, w nvarchar(40));
    INSERT @want VALUES (1, N'BEGIN'), (2, N'SET'), (3, N'@AMOUNTTOBEPAID'), (4, N'='), (5, N'#AMOUNT'), (6, N'END');

    ------------------------------------------------------------------ rule: master-password comparisons
    IF @NeutralisePasswordLiterals = 1
    BEGIN
        SET @p = 0;
        WHILE 1 = 1
        BEGIN
            SELECT @p = MIN(pos) FROM @t WHERE pos > @p AND kind = 'W' AND UPPER(txt) = N'@PASSWORD';
            IF @p IS NULL BREAK;
            -- an assignment (SET / SELECT @Password = ...) is not a comparison: leave it
            SET @prev = (SELECT UPPER(txt) FROM @t WHERE pos = (SELECT MAX(pos) FROM @t WHERE pos < @p AND kind NOT IN ('S', 'C')));
            IF @prev IN (N'SET', N'SELECT', N'DECLARE', N',') CONTINUE;
            SELECT @q = MIN(pos) FROM @t WHERE pos > @p AND kind <> 'S';
            SET @op = (SELECT txt FROM @t WHERE pos = @q AND kind = 'P');
            IF @op IN (N'!', N'<')
            BEGIN
                SET @op = @op + ISNULL((SELECT txt FROM @t WHERE pos = @q + 1 AND kind = 'P'), N'');
                IF @op NOT IN (N'!=', N'<>') CONTINUE;
                SET @q += 1;
            END
            ELSE IF ISNULL(@op, N'') <> N'=' CONTINUE;
            SELECT @r = MIN(pos) FROM @t WHERE pos > @q AND kind <> 'S';
            IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @r AND kind = 'L') CONTINUE;
            INSERT @removed (val) SELECT txt FROM @t WHERE pos = @r;
            UPDATE @t SET txt = N'' WHERE pos > @p AND pos <= @r;
            UPDATE @t SET txt = CASE WHEN @op = N'=' THEN N'1=0' ELSE N'1=1' END WHERE pos = @p;
            SET @pw += 1;
            SET @p = @r;
        END
    END

    ------------------------------------------------------------------ rule: ₹1 test ZED-ID lists
    IF @RemoveTestAmountLists = 1
    BEGIN
        SET @p = 0;
        WHILE 1 = 1
        BEGIN
            SELECT @p = MIN(pos) FROM @t WHERE pos > @p AND kind = 'W' AND UPPER(txt) = N'IF';
            IF @p IS NULL BREAK;
            -- IF @ZedId IN (
            SELECT @q = MIN(pos) FROM @t WHERE pos > @p AND kind NOT IN ('S', 'C');
            IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @q AND UPPER(txt) = N'@ZEDID') CONTINUE;
            SELECT @q = MIN(pos) FROM @t WHERE pos > @q AND kind NOT IN ('S', 'C');
            IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @q AND UPPER(txt) = N'IN') CONTINUE;
            SELECT @q = MIN(pos) FROM @t WHERE pos > @q AND kind NOT IN ('S', 'C');
            IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @q AND txt = N'(') CONTINUE;
            -- only literals and commas up to the closing parenthesis
            SELECT @r = MIN(pos) FROM @t WHERE pos > @q AND kind = 'P' AND txt = N')';
            IF @r IS NULL OR EXISTS (SELECT 1 FROM @t WHERE pos > @q AND pos < @r AND NOT (kind IN ('S', 'C', 'L') OR txt = N',')) CONTINUE;
            -- BEGIN SET @AmountToBePaid = 1.00 END
            SET @ok = 1; SET @s = @r;
            SET @w = 1;
            WHILE @w <= 6
            BEGIN
                SET @wt = (SELECT w FROM @want WHERE n = @w);
                SELECT @s = MIN(pos) FROM @t WHERE pos > @s AND kind NOT IN ('S', 'C');
                IF @s IS NULL OR NOT EXISTS (SELECT 1 FROM @t WHERE pos = @s AND
                       (UPPER(txt) = @wt OR (@wt = N'#AMOUNT' AND txt IN (N'1', N'1.0', N'1.00'))))
                BEGIN SET @ok = 0; BREAK; END
                SET @w += 1;
            END
            IF @ok = 0 CONTINUE;
            INSERT @removed (val) SELECT txt FROM @t WHERE pos > @q AND pos < @r AND kind = 'L';
            UPDATE @t SET txt = N'' WHERE pos >= @p AND pos <= @s;
            SET @tl += 1;
            SET @p = @s;
        END
    END

    ------------------------------------------------------------------ rule: literals with given aliases -> NULL
    IF @NullLiteralsAliasedAs IS NOT NULL
    BEGIN
        DECLARE @aliases TABLE (a nvarchar(128) PRIMARY KEY);
        INSERT @aliases SELECT DISTINCT UPPER(LTRIM(RTRIM(value))) FROM STRING_SPLIT(@NullLiteralsAliasedAs, N',') WHERE LTRIM(RTRIM(value)) <> N'';
        SET @p = 0;
        WHILE 1 = 1
        BEGIN
            SELECT @p = MIN(pos) FROM @t WHERE pos > @p AND kind = 'L';
            IF @p IS NULL BREAK;
            SELECT @q = MIN(pos) FROM @t WHERE pos > @p AND kind <> 'S';
            IF EXISTS (SELECT 1 FROM @t WHERE pos = @q AND UPPER(txt) = N'AS')
                SELECT @q = MIN(pos) FROM @t WHERE pos > @q AND kind <> 'S';
            IF NOT EXISTS (SELECT 1 FROM @t t JOIN @aliases x ON x.a = UPPER(REPLACE(REPLACE(t.txt, N'[', N''), N']', N'')) WHERE t.pos = @q AND t.kind = 'W') CONTINUE;
            INSERT @removed (val) SELECT txt FROM @t WHERE pos = @p;
            UPDATE @t SET txt = N'CAST(NULL AS varchar(100))' WHERE pos = @p;
            SET @nl += 1;
        END
    END

    ------------------------------------------------------------------ rule: sensitive comments
    IF @StripSensitiveComments = 1
    BEGIN
        UPDATE @t SET txt = N''
        WHERE kind = 'C' AND txt <> N''
          AND (txt LIKE N'%''%' OR txt LIKE N'%ZED[A-Za-z]%[0-9]%' OR txt LIKE N'%pass%' OR txt LIKE N'%pwd%'
               OR txt LIKE N'%secret%' OR txt LIKE N'%token%' OR txt LIKE N'%key%');
        SET @cm = @@ROWCOUNT;
    END

    ------------------------------------------------------------------ CREATE -> CREATE OR ALTER
    SELECT @p = MIN(pos) FROM @t WHERE kind NOT IN ('S', 'C');
    IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @p AND UPPER(txt) = N'CREATE')
    BEGIN
        RAISERROR('%s: the definition does not start with CREATE; fix it by hand.', 16, 1, @Procedure);
        RETURN;
    END
    SELECT @q = MIN(pos) FROM @t WHERE pos > @p AND kind NOT IN ('S', 'C');
    IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @q AND UPPER(txt) = N'OR')
        UPDATE @t SET txt = N'CREATE OR ALTER' WHERE pos = @p;

    DECLARE @new nvarchar(max) = (SELECT STRING_AGG(CAST(txt AS nvarchar(max)), N'') WITHIN GROUP (ORDER BY pos) FROM @t);

    ------------------------------------------------------------------ plain replacement
    IF @Find IS NOT NULL AND @Find <> N''
    BEGIN
        SET @fc = (DATALENGTH(@new) - DATALENGTH(REPLACE(@new, @Find, N''))) / DATALENGTH(@Find);
        SET @new = REPLACE(@new, @Find, ISNULL(@Replace, N''));
    END

    DECLARE @summary nvarchar(2000) = CONCAT(DB_NAME(), N'.', @Procedure, N': ',
        @pw, N' master-password comparison(s) neutralised, ', @tl, N' test amount list(s) removed, ',
        @nl, N' literal(s) replaced by NULL, ', @fc, N' text replacement(s), ', @cm, N' sensitive comment(s) removed.');
    PRINT @summary;

    IF @pw + @tl + @nl + @fc + @cm = 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Procedure, N': nothing to change (already fixed).');
        RETURN;
    END

    ------------------------------------------------------------------ expectations
    IF (@ExpectPasswordLiterals IS NOT NULL AND @pw NOT IN (0, @ExpectPasswordLiterals))
       OR (@ExpectTestAmountLists IS NOT NULL AND @tl NOT IN (0, @ExpectTestAmountLists))
       OR (@ExpectNulledLiterals IS NOT NULL AND @nl NOT IN (0, @ExpectNulledLiterals))
       OR (@ExpectFind IS NOT NULL AND @fc NOT IN (0, @ExpectFind))
    BEGIN
        RAISERROR('%s: the live definition differs from the reviewed one (match counts above). Nothing changed: diff it and adapt the call.', 16, 1, @Procedure);
        RETURN;
    END

    ------------------------------------------------------------------ no removed value may remain
    IF EXISTS (SELECT 1 FROM @removed x
               CROSS APPLY (SELECT REPLACE(SUBSTRING(x.val, CHARINDEX(N'''', x.val) + 1, LEN(x.val + N'x') - 1 - CHARINDEX(N'''', x.val) - 1), N'''''', N'''') AS v) y
               WHERE LEN(y.v) >= 4 AND CHARINDEX(y.v, @new) > 0)
    BEGIN
        RAISERROR('%s: a removed value still occurs elsewhere in the definition. Nothing changed: fix it by hand.', 16, 1, @Procedure);
        RETURN;
    END

    IF @Mode = 'PREVIEW'
    BEGIN
        PRINT N'---------- new definition (PREVIEW; nothing changed) ----------';
        DECLARE @rest nvarchar(max) = REPLACE(@new, NCHAR(13), N''), @line nvarchar(max), @nlPos int;
        WHILE LEN(@rest + N'x') > 1
        BEGIN
            SET @nlPos = CHARINDEX(NCHAR(10), @rest);
            IF @nlPos = 0 SET @nlPos = LEN(@rest + N'x');
            SET @line = LEFT(@rest, @nlPos - 1);
            SET @rest = SUBSTRING(@rest, @nlPos + 1, LEN(@rest + N'x'));
            WHILE LEN(@line + N'x') - 1 > 4000 BEGIN PRINT LEFT(@line, 4000); SET @line = SUBSTRING(@line, 4001, LEN(@line + N'x')); END
            PRINT @line;
        END
        PRINT N'---------- end ----------';
        RETURN;
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN @ansiNulls = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN @quotedId = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @new;
    -- SQL Server stores CREATE OR ALTER as CREATE plus spaces: compare without whitespace.
    DECLARE @cur nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(@Procedure, 'P'));
    SET @cur = REPLACE(REPLACE(REPLACE(REPLACE(@cur, N' ', N''), NCHAR(9), N''), NCHAR(10), N''), NCHAR(13), N'');
    SET @new = REPLACE(REPLACE(REPLACE(REPLACE(@new, N' ', N''), NCHAR(9), N''), NCHAR(10), N''), NCHAR(13), N'');
    IF @cur IS NULL OR REPLACE(@cur, N'CREATEORALTER', N'CREATE') <> REPLACE(@new, N'CREATEORALTER', N'CREATE')
    BEGIN
        RAISERROR('%s: the procedure was not altered as expected.', 16, 1, @Procedure);
        RETURN;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Procedure, N': altered.');
END
GO

DECLARE @Mode varchar(10) = 'APPLY';     -- PREVIEW: print only. APPLY: alter the procedures (all or none).
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    EXEC #V4_FIX_PROCEDURE @Procedure = N'dbo.SP_GET_USER_DETAILS',
        @Mode = @Mode,
        @NeutralisePasswordLiterals = 1,
        @ExpectPasswordLiterals = 3;
    EXEC #V4_FIX_PROCEDURE @Procedure = N'dbo.SP_GET_LOGIN_DETAILS',
        @Mode = @Mode,
        @NeutralisePasswordLiterals = 1,
        @ExpectPasswordLiterals = 1;
    EXEC #V4_FIX_PROCEDURE @Procedure = N'dbo.SP_APP_MSME_CHECK_LOGIN',
        @Mode = @Mode,
        @NeutralisePasswordLiterals = 1,
        @ExpectPasswordLiterals = 1;
    EXEC #V4_FIX_PROCEDURE @Procedure = N'dbo.SP_APP_SURVEILLANCE_CHECK_LOGIN',
        @Mode = @Mode,
        @NeutralisePasswordLiterals = 1,
        @ExpectPasswordLiterals = 1;
    EXEC #V4_FIX_PROCEDURE @Procedure = N'dbo.SP_APP_SA_CHECK_LOGIN',
        @Mode = @Mode;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
IF OBJECT_ID('tempdb..#V4_FIX_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_FIX_PROCEDURE;
GO

-- =====================================================================================================================
-- database/fixes/surveillance/06_mail_details_no_passwords.sql (reviewed fix; its header there says what it changes and what it breaks)
-- =====================================================================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
-- ---------------------------------------------------------------------------------------------------------
-- Helpers (temporary procedures, dropped at the end of this script). Identical in every script of database\fixes
-- that changes procedure logic (04 onwards); 01-03 use #V4_FIX_PROCEDURE for their literal clean-ups.
--
-- #V4_EDIT_PROCEDURE reads the CURRENT definition of one procedure from this database and applies the edits listed
-- for it in #V4_EDITS, in Seq order. Each edit is a token pattern (Find) and its replacement text:
--   - Find is compared token by token, ignoring whitespace, comments and letter case, so a different indentation or
--     line ending in the live definition does not matter; #LIT# in Find stands for any one string literal (so no
--     ZED ID, password or other value has to be written in a script).
--   - Find must match exactly Expect times (non-overlapping). Any other count means the live definition differs from
--     the reviewed local copy: an error is raised and NOTHING is changed (all procedures of a script change, or none).
--   - Every replacement contains the marker comment of this fix (@Marker). A definition that already contains the
--     marker is left alone ("nothing to change"), so a second run is harmless.
-- PREVIEW prints the edited definition and changes nothing; APPLY runs it as CREATE OR ALTER PROCEDURE (permissions
-- are kept, ANSI_NULLS / QUOTED_IDENTIFIER as the procedure had them) and checks the stored text afterwards.
-- ---------------------------------------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
IF OBJECT_ID('tempdb..#V4_TOKENIZE') IS NOT NULL DROP PROCEDURE #V4_TOKENIZE;
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
GO
CREATE TABLE #V4_EDITS (Proc_ nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL,
                        Replacement nvarchar(max) NOT NULL, Expect int NOT NULL DEFAULT 1, PRIMARY KEY (Proc_, Seq));
GO
-- Splits @Text into tokens in #V4_TOK (created by the caller), set @Set.
-- kinds: S whitespace, C comment, L string literal, W word / identifier / number, P any other character
CREATE PROCEDURE #V4_TOKENIZE @Text nvarchar(max), @Set int
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @len int = LEN(@Text + N'x') - 1, @i int = 1, @n int = 0, @j int, @a int, @b int, @depth int,
            @c nchar(1), @c2 nchar(1), @k char(1);
    DELETE FROM #V4_TOK WHERE SetId = @Set;
    WHILE @i <= @len
    BEGIN
        SET @c = SUBSTRING(@Text, @i, 1); SET @c2 = SUBSTRING(@Text, @i + 1, 1);
        IF @c IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13))
        BEGIN
            SET @j = @i + 1;
            WHILE @j <= @len AND SUBSTRING(@Text, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
            SET @k = 'S';
        END
        ELSE IF @c = N'-' AND @c2 = N'-'
        BEGIN
            SET @a = CHARINDEX(NCHAR(10), @Text, @i); SET @b = CHARINDEX(NCHAR(13), @Text, @i);
            SET @j = CASE WHEN @a = 0 AND @b = 0 THEN @len + 1 WHEN @a = 0 THEN @b WHEN @b = 0 THEN @a
                          WHEN @a < @b THEN @a ELSE @b END;
            SET @k = 'C';
        END
        ELSE IF @c = N'/' AND @c2 = N'*'
        BEGIN
            SET @j = @i + 2; SET @depth = 1;
            WHILE @depth > 0
            BEGIN
                SET @a = CHARINDEX(N'/*', @Text, @j); SET @b = CHARINDEX(N'*/', @Text, @j);
                IF @b = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF @a > 0 AND @a < @b BEGIN SET @depth += 1; SET @j = @a + 2; END
                ELSE BEGIN SET @depth -= 1; SET @j = @b + 2; END
            END
            SET @k = 'C';
        END
        ELSE IF @c = N'''' OR (@c IN (N'N', N'n') AND @c2 = N'''')
        BEGIN
            SET @j = @i + CASE WHEN @c = N'''' THEN 1 ELSE 2 END;
            WHILE 1 = 1
            BEGIN
                SET @j = CHARINDEX(N'''', @Text, @j);
                IF @j = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF SUBSTRING(@Text, @j + 1, 1) = N'''' SET @j += 2;
                ELSE BEGIN SET @j += 1; BREAK; END
            END
            SET @k = 'L';
        END
        ELSE IF @c IN (N'[', N'"')
        BEGIN
            SET @c2 = CASE WHEN @c = N'[' THEN N']' ELSE N'"' END;
            SET @j = @i + 1;
            WHILE 1 = 1
            BEGIN
                SET @j = CHARINDEX(@c2, @Text, @j);
                IF @j = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF SUBSTRING(@Text, @j + 1, 1) = @c2 SET @j += 2;
                ELSE BEGIN SET @j += 1; BREAK; END
            END
            SET @k = 'W';
        END
        ELSE IF @c LIKE N'[A-Za-z0-9_@#$.]'
        BEGIN
            SET @j = @i + 1;
            WHILE @j <= @len AND SUBSTRING(@Text, @j, 1) LIKE N'[A-Za-z0-9_@#$.]' SET @j += 1;
            SET @k = 'W';
        END
        ELSE BEGIN SET @j = @i + 1; SET @k = 'P'; END
        SET @n += 1;
        INSERT #V4_TOK (SetId, pos, kind, txt) VALUES (@Set, @n, @k, SUBSTRING(@Text, @i, @j - @i));
        SET @i = @j;
    END
END
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE @Procedure nvarchar(300), @Mode varchar(10), @Marker nvarchar(200)
AS
BEGIN
    SET NOCOUNT ON;
    IF @Mode NOT IN ('PREVIEW', 'APPLY') BEGIN RAISERROR('@Mode must be PREVIEW or APPLY.', 16, 1); RETURN; END

    DECLARE @objId int = OBJECT_ID(@Procedure, 'P');
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@objId);
    IF @def IS NULL
    BEGIN
        RAISERROR('%s: not found (or encrypted) in this database; skipped.', 10, 1, @Procedure) WITH NOWAIT;
        RETURN;
    END
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Procedure, N': nothing to change (already fixed: "', @Marker, N'" found).');
        RETURN;
    END
    DECLARE @ansiNulls bit, @quotedId bit;
    SELECT @ansiNulls = uses_ansi_nulls, @quotedId = uses_quoted_identifier FROM sys.sql_modules WHERE object_id = @objId;

    IF OBJECT_ID('tempdb..#V4_TOK') IS NOT NULL DROP TABLE #V4_TOK;
    CREATE TABLE #V4_TOK (SetId int NOT NULL, pos int NOT NULL, kind char(1) NOT NULL, txt nvarchar(max) NOT NULL, PRIMARY KEY (SetId, pos));

    DECLARE @new nvarchar(max) = @def, @seq int = 0, @find nvarchar(max), @repl nvarchar(max), @expect int,
            @k int, @count int, @summary nvarchar(max) = N'', @n int, @lastEnd int, @s int;
    DECLARE @sig TABLE (si int PRIMARY KEY, pos int NOT NULL, kind char(1) NOT NULL, u nvarchar(max) NOT NULL);
    DECLARE @pat TABLE (k int PRIMARY KEY, wild bit NOT NULL, u nvarchar(max) NOT NULL);
    DECLARE @hit TABLE (n int PRIMARY KEY, si int NOT NULL);
    DECLARE @use TABLE (si int PRIMARY KEY, firstPos int NOT NULL, lastPos int NOT NULL);

    WHILE 1 = 1
    BEGIN
        SELECT TOP 1 @seq = Seq, @find = Find, @repl = Replacement, @expect = Expect
        FROM #V4_EDITS WHERE Proc_ = @Procedure AND Seq > @seq ORDER BY Seq;
        IF @@ROWCOUNT = 0 BREAK;
        IF CHARINDEX(@Marker, @repl) = 0
        BEGIN RAISERROR('%s: edit %d does not contain the marker; fix the script.', 16, 1, @Procedure, @seq); RETURN; END

        EXEC #V4_TOKENIZE @new, 1;
        EXEC #V4_TOKENIZE @find, 2;
        DELETE @sig; DELETE @pat; DELETE @hit; DELETE @use;
        INSERT @sig (si, pos, kind, u)
            SELECT ROW_NUMBER() OVER (ORDER BY pos), pos, kind, UPPER(txt) FROM #V4_TOK WHERE SetId = 1 AND kind NOT IN ('S', 'C');
        INSERT @pat (k, wild, u)
            SELECT ROW_NUMBER() OVER (ORDER BY pos), CASE WHEN UPPER(txt) = N'#LIT#' THEN 1 ELSE 0 END, UPPER(txt)
            FROM #V4_TOK WHERE SetId = 2 AND kind NOT IN ('S', 'C');
        SET @k = (SELECT COUNT(*) FROM @pat);

        INSERT @hit (n, si)
            SELECT ROW_NUMBER() OVER (ORDER BY s.si), s.si FROM @sig s
            WHERE NOT EXISTS (SELECT 1 FROM @pat p LEFT JOIN @sig d ON d.si = s.si + p.k - 1
                              WHERE d.si IS NULL OR NOT ((p.wild = 1 AND d.kind = 'L') OR (p.wild = 0 AND d.u = p.u)));
        -- non-overlapping, first to last
        SET @n = 1; SET @lastEnd = 0;
        WHILE 1 = 1
        BEGIN
            SELECT @s = si FROM @hit WHERE n = @n;
            IF @@ROWCOUNT = 0 BREAK;
            IF @s > @lastEnd
            BEGIN
                INSERT @use (si, firstPos, lastPos)
                    SELECT @s, (SELECT pos FROM @sig WHERE si = @s), (SELECT pos FROM @sig WHERE si = @s + @k - 1);
                SET @lastEnd = @s + @k - 1;
            END
            SET @n += 1;
        END
        SET @count = (SELECT COUNT(*) FROM @use);
        SET @summary = CONCAT(@summary, N' edit ', @seq, N': ', @count, N' of ', @expect, N';');
        IF @count <> @expect
        BEGIN
            PRINT CONCAT(DB_NAME(), N'.', @Procedure, N':', @summary);
            RAISERROR('%s: edit %d matched %d time(s), expected %d. The live definition differs from the reviewed one. Nothing changed: diff it and adapt the script.', 16, 1, @Procedure, @seq, @count, @expect);
            RETURN;
        END
        -- replace each matched span (from its first to its last significant token) by the replacement text
        UPDATE t SET txt = CASE WHEN t.pos = u.firstPos THEN @repl ELSE N'' END
        FROM #V4_TOK t JOIN @use u ON t.SetId = 1 AND t.pos BETWEEN u.firstPos AND u.lastPos;
        SET @new = (SELECT STRING_AGG(CAST(txt AS nvarchar(max)), N'') WITHIN GROUP (ORDER BY pos) FROM #V4_TOK WHERE SetId = 1);
    END

    IF @seq = 0 BEGIN RAISERROR('%s: no edits listed in #V4_EDITS.', 16, 1, @Procedure); RETURN; END

    ------------------------------------------------------------------ CREATE -> CREATE OR ALTER
    EXEC #V4_TOKENIZE @new, 1;
    DECLARE @p int, @q int;
    SELECT @p = MIN(pos) FROM #V4_TOK WHERE SetId = 1 AND kind NOT IN ('S', 'C');
    IF NOT EXISTS (SELECT 1 FROM #V4_TOK WHERE SetId = 1 AND pos = @p AND UPPER(txt) = N'CREATE')
    BEGIN
        RAISERROR('%s: the definition does not start with CREATE; fix it by hand.', 16, 1, @Procedure);
        RETURN;
    END
    SELECT @q = MIN(pos) FROM #V4_TOK WHERE SetId = 1 AND pos > @p AND kind NOT IN ('S', 'C');
    IF NOT EXISTS (SELECT 1 FROM #V4_TOK WHERE SetId = 1 AND pos = @q AND UPPER(txt) = N'OR')
        UPDATE #V4_TOK SET txt = N'CREATE OR ALTER' WHERE SetId = 1 AND pos = @p;
    SET @new = (SELECT STRING_AGG(CAST(txt AS nvarchar(max)), N'') WITHIN GROUP (ORDER BY pos) FROM #V4_TOK WHERE SetId = 1);

    PRINT CONCAT(DB_NAME(), N'.', @Procedure, N':', @summary, N' ready (', @Marker, N').');

    IF @Mode = 'PREVIEW'
    BEGIN
        PRINT N'---------- new definition (PREVIEW; nothing changed) ----------';
        DECLARE @rest nvarchar(max) = REPLACE(@new, NCHAR(13), N''), @line nvarchar(max), @nlPos int;
        WHILE LEN(@rest + N'x') > 1
        BEGIN
            SET @nlPos = CHARINDEX(NCHAR(10), @rest);
            IF @nlPos = 0 SET @nlPos = LEN(@rest + N'x');
            SET @line = LEFT(@rest, @nlPos - 1);
            SET @rest = SUBSTRING(@rest, @nlPos + 1, LEN(@rest + N'x'));
            WHILE LEN(@line + N'x') - 1 > 4000 BEGIN PRINT LEFT(@line, 4000); SET @line = SUBSTRING(@line, 4001, LEN(@line + N'x')); END
            PRINT @line;
        END
        PRINT N'---------- end ----------';
        RETURN;
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN @ansiNulls = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN @quotedId = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @new;
    -- SQL Server stores CREATE OR ALTER as CREATE plus spaces: compare without whitespace.
    DECLARE @cur nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(@Procedure, 'P'));
    SET @cur = REPLACE(REPLACE(REPLACE(REPLACE(@cur, N' ', N''), NCHAR(9), N''), NCHAR(10), N''), NCHAR(13), N'');
    SET @new = REPLACE(REPLACE(REPLACE(REPLACE(@new, N' ', N''), NCHAR(9), N''), NCHAR(10), N''), NCHAR(13), N'');
    IF @cur IS NULL OR REPLACE(@cur, N'CREATEORALTER', N'CREATE') <> REPLACE(@new, N'CREATEORALTER', N'CREATE')
    BEGIN
        RAISERROR('%s: the procedure was not altered as expected.', 16, 1, @Procedure);
        RETURN;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Procedure, N': altered.');
END
GO
INSERT #V4_EDITS (Proc_, Seq, Find, Replacement, Expect) VALUES
(N'dbo.SP_EMAIL_GET_DETAILS', 1,
 N'case when CertificationStatus<=6 then U2.Password else U5.Password end as Password',
 N'CAST(NULL AS varchar(50)) as Password /* V4 fix surveillance/06a (#35): no credentials in mails */', 1),
(N'dbo.SP_EMAIL_GET_DETAILS', 2,
 N'U3.Password MsmePassword',
 N'CAST(NULL AS varchar(50)) MsmePassword /* V4 fix surveillance/06a (#35) */', 1),
(N'dbo.SP_EMAIL_GET_DETAILS', 3,
 N'U4.Password CoAssessorPassword',
 N'CAST(NULL AS varchar(50)) CoAssessorPassword /* V4 fix surveillance/06a (#35) */', 1),
(N'dbo.SP_EMAIL_GET_DETAILS_FA', 1,
 N'U2.Password, null ModeOfAssessment',
 N'CAST(NULL AS varchar(50)) Password /* V4 fix surveillance/06b (#35): no credentials in mails */, null ModeOfAssessment', 1);
GO

DECLARE @Mode varchar(10) = 'APPLY';     -- PREVIEW: print only. APPLY: alter the procedures (all or none).
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    EXEC #V4_EDIT_PROCEDURE @Procedure = N'dbo.SP_EMAIL_GET_DETAILS',    @Mode = @Mode, @Marker = N'V4 fix surveillance/06a';
    EXEC #V4_EDIT_PROCEDURE @Procedure = N'dbo.SP_EMAIL_GET_DETAILS_FA', @Mode = @Mode, @Marker = N'V4 fix surveillance/06b';
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
IF OBJECT_ID('tempdb..#V4_TOKENIZE') IS NOT NULL DROP PROCEDURE #V4_TOKENIZE;
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
GO

-- =====================================================================================================================
-- database/fixes/surveillance/08_zedx_levels.sql (reviewed fix; its header there says what it changes and what it breaks)
-- =====================================================================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
-- ---------------------------------------------------------------------------------------------------------
-- Helper (temporary procedures, dropped at the end of this script). Identical in scripts 05 and later; 01-04
-- use the older #V4_FIX_PROCEDURE, which has fixed rules only.
--
-- #V4_REWRITE_PROCEDURE reads the CURRENT definition of one procedure from this database and applies the edits
-- listed for it in #V4_EDITS (in Seq order). An edit is "replace the code Find by the code Repl". Find is
-- matched as a sequence of T-SQL tokens: whitespace, line breaks, comments and upper/lower case do not matter,
-- and code inside comments is never matched. The token #ANY# in Find matches any one token (used where the
-- reviewed code contains a value that must not be written in this script). Then the procedure either prints
-- what changes (PREVIEW) or runs the new definition as CREATE OR ALTER PROCEDURE (APPLY; permissions are kept,
-- ANSI_NULLS / QUOTED_IDENTIFIER as the procedure had them).
-- For every edit:
--   - Find occurs Expect times (outside places that already hold Repl): the edit is made.
--   - Find does not occur and Repl does: the edit is already in place (a second run changes nothing).
--   - Expect -1 (2026-11-08): an optional edit; Find not there (and Repl not there) is skipped, else every place changes.
--   - anything else: the live definition differs from the reviewed one. An error is raised and, because the
--     calls run in one transaction, nothing at all is changed. Diff the live definition and adapt the edit.
-- ---------------------------------------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (
    Seq      int IDENTITY(1, 1) PRIMARY KEY,
    ProcName nvarchar(300) NOT NULL,
    Note     nvarchar(400) NOT NULL,
    Find     nvarchar(max) NOT NULL,
    Repl     nvarchar(max) NOT NULL,
    Expect   int NOT NULL);
GO
IF OBJECT_ID('tempdb..#V4_TOKENISE') IS NOT NULL DROP PROCEDURE #V4_TOKENISE;
GO
-- Splits T-SQL text into tokens (kinds: S whitespace, C comment, L string literal, W word / identifier / number,
-- P any other character). Concatenating the tokens in pos order gives the text back unchanged.
CREATE PROCEDURE #V4_TOKENISE @text nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @t TABLE (pos int NOT NULL PRIMARY KEY, kind char(1) NOT NULL, txt nvarchar(max) NOT NULL);
    DECLARE @len int = LEN(ISNULL(@text, N'') + N'x') - 1, @i int = 1, @n int = 0, @j int, @a int, @b int, @depth int,
            @c nchar(1), @c2 nchar(1), @k char(1);
    WHILE @i <= @len
    BEGIN
        SET @c = SUBSTRING(@text, @i, 1); SET @c2 = SUBSTRING(@text, @i + 1, 1);
        IF @c IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13))
        BEGIN
            SET @j = @i + 1;
            WHILE @j <= @len AND SUBSTRING(@text, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
            SET @k = 'S';
        END
        ELSE IF @c = N'-' AND @c2 = N'-'
        BEGIN
            SET @a = CHARINDEX(NCHAR(10), @text, @i); SET @b = CHARINDEX(NCHAR(13), @text, @i);
            SET @j = CASE WHEN @a = 0 AND @b = 0 THEN @len + 1 WHEN @a = 0 THEN @b WHEN @b = 0 THEN @a
                          WHEN @a < @b THEN @a ELSE @b END;
            SET @k = 'C';
        END
        ELSE IF @c = N'/' AND @c2 = N'*'
        BEGIN
            SET @j = @i + 2; SET @depth = 1;
            WHILE @depth > 0
            BEGIN
                SET @a = CHARINDEX(N'/*', @text, @j); SET @b = CHARINDEX(N'*/', @text, @j);
                IF @b = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF @a > 0 AND @a < @b BEGIN SET @depth += 1; SET @j = @a + 2; END
                ELSE BEGIN SET @depth -= 1; SET @j = @b + 2; END
            END
            SET @k = 'C';
        END
        ELSE IF @c = N'''' OR (@c IN (N'N', N'n') AND @c2 = N'''')
        BEGIN
            SET @j = @i + CASE WHEN @c = N'''' THEN 1 ELSE 2 END;
            WHILE 1 = 1
            BEGIN
                SET @j = CHARINDEX(N'''', @text, @j);
                IF @j = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF SUBSTRING(@text, @j + 1, 1) = N'''' SET @j += 2;
                ELSE BEGIN SET @j += 1; BREAK; END
            END
            SET @k = 'L';
        END
        ELSE IF @c IN (N'[', N'"')
        BEGIN
            SET @c2 = CASE WHEN @c = N'[' THEN N']' ELSE N'"' END;
            SET @j = @i + 1;
            WHILE 1 = 1
            BEGIN
                SET @j = CHARINDEX(@c2, @text, @j);
                IF @j = 0 BEGIN SET @j = @len + 1; BREAK; END
                IF SUBSTRING(@text, @j + 1, 1) = @c2 SET @j += 2;
                ELSE BEGIN SET @j += 1; BREAK; END
            END
            SET @k = 'W';
        END
        ELSE IF @c LIKE N'[A-Za-z0-9_@#$.]'
        BEGIN
            SET @j = @i + 1;
            WHILE @j <= @len AND SUBSTRING(@text, @j, 1) LIKE N'[A-Za-z0-9_@#$.]' SET @j += 1;
            SET @k = 'W';
        END
        ELSE BEGIN SET @j = @i + 1; SET @k = 'P'; END
        SET @n += 1;
        INSERT @t (pos, kind, txt) VALUES (@n, @k, SUBSTRING(@text, @i, @j - @i));
        SET @i = @j;
    END
    SELECT pos, kind, txt FROM @t ORDER BY pos;
END
GO
IF OBJECT_ID('tempdb..#V4_REWRITE_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_REWRITE_PROCEDURE;
GO
CREATE PROCEDURE #V4_REWRITE_PROCEDURE
    @Procedure        nvarchar(300),
    @Mode             varchar(10),
    @PrintDefinition  bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    IF @Mode NOT IN ('PREVIEW', 'APPLY') BEGIN RAISERROR('@Mode must be PREVIEW or APPLY.', 16, 1); RETURN; END

    DECLARE @objId int = OBJECT_ID(@Procedure, 'P');
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@objId);
    IF @def IS NULL
    BEGIN
        RAISERROR('%s: not found (or encrypted) in this database; skipped.', 10, 1, @Procedure) WITH NOWAIT;
        RETURN;
    END
    DECLARE @ansiNulls bit, @quotedId bit;
    SELECT @ansiNulls = uses_ansi_nulls, @quotedId = uses_quoted_identifier FROM sys.sql_modules WHERE object_id = @objId;

    DECLARE @t    TABLE (pos int NOT NULL PRIMARY KEY, kind char(1) NOT NULL, txt nvarchar(max) NOT NULL);
    DECLARE @tok  TABLE (pos int NOT NULL PRIMARY KEY, kind char(1) NOT NULL, txt nvarchar(max) NOT NULL);
    DECLARE @sig  TABLE (rn int NOT NULL PRIMARY KEY, pos int NOT NULL, u nvarchar(max) NOT NULL);
    DECLARE @f    TABLE (k int NOT NULL PRIMARY KEY, u nvarchar(max) NOT NULL);
    DECLARE @r    TABLE (k int NOT NULL PRIMARY KEY, u nvarchar(max) NOT NULL);
    DECLARE @rs   TABLE (s int NOT NULL PRIMARY KEY, e int NOT NULL);
    DECLARE @cand TABLE (s int NOT NULL PRIMARY KEY);
    DECLARE @hit  TABLE (s int NOT NULL PRIMARY KEY, e int NOT NULL, p1 int NULL, p2 int NULL);
    DECLARE @seq int = 0, @note nvarchar(400), @find nvarchar(max), @repl nvarchar(max), @expect int,
            @nf int, @nr int, @fm int, @rm int, @s int, @last int, @changed int = 0, @was nvarchar(max),
            @prefix nvarchar(400) = CONCAT(DB_NAME(), N'.', @Procedure);

    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @seq = Seq, @note = Note, @find = Find, @repl = Repl, @expect = Expect
        FROM #V4_EDITS WHERE ProcName = @Procedure AND Seq > @seq ORDER BY Seq;
        IF @@ROWCOUNT = 0 BREAK;

        DELETE @t;   INSERT @t EXEC #V4_TOKENISE @def;
        DELETE @sig; INSERT @sig (rn, pos, u) SELECT ROW_NUMBER() OVER (ORDER BY pos), pos, UPPER(txt) FROM @t WHERE kind NOT IN ('S', 'C');
        DELETE @tok; INSERT @tok EXEC #V4_TOKENISE @find;
        DELETE @f;   INSERT @f (k, u) SELECT ROW_NUMBER() OVER (ORDER BY pos), UPPER(txt) FROM @tok WHERE kind NOT IN ('S', 'C');
        DELETE @tok; INSERT @tok EXEC #V4_TOKENISE @repl;
        DELETE @r;   INSERT @r (k, u) SELECT ROW_NUMBER() OVER (ORDER BY pos), UPPER(txt) FROM @tok WHERE kind NOT IN ('S', 'C');
        SELECT @nf = COUNT(*) FROM @f;
        SELECT @nr = COUNT(*) FROM @r;
        IF @nf = 0 OR @nr = 0 BEGIN RAISERROR('%s edit %d: Find and Repl must both contain code.', 16, 1, @Procedure, @seq); RETURN; END

        -- places that already hold the fixed code
        DELETE @rs;
        INSERT @rs (s, e)
        SELECT s.rn, s.rn + @nr - 1 FROM @sig s
        WHERE s.u = (SELECT u FROM @r WHERE k = 1)
          AND NOT EXISTS (SELECT 1 FROM @r r LEFT JOIN @sig x ON x.rn = s.rn + r.k - 1 AND x.u = r.u WHERE x.rn IS NULL);

        -- places that hold the reviewed (old) code, outside the fixed places, left to right without overlap
        DELETE @cand;
        INSERT @cand (s)
        SELECT s.rn FROM @sig s
        WHERE (s.u = (SELECT u FROM @f WHERE k = 1) OR (SELECT u FROM @f WHERE k = 1) = N'#ANY#')
          AND NOT EXISTS (SELECT 1 FROM @f f LEFT JOIN @sig x ON x.rn = s.rn + f.k - 1 AND (x.u = f.u OR f.u = N'#ANY#') WHERE x.rn IS NULL)
          AND NOT EXISTS (SELECT 1 FROM @rs r WHERE s.rn BETWEEN r.s AND r.e);
        DELETE @hit; SET @last = 0;
        WHILE 1 = 1
        BEGIN
            SET @s = NULL;
            SELECT @s = MIN(s) FROM @cand WHERE s > @last;
            IF @s IS NULL BREAK;
            INSERT @hit (s, e) VALUES (@s, @s + @nf - 1);
            SET @last = @s + @nf - 1;
        END
        SELECT @fm = COUNT(*) FROM @hit;
        SELECT @rm = COUNT(*) FROM @rs;

        IF @fm = 0 AND @rm > 0
        BEGIN
            PRINT CONCAT(@prefix, N' edit ', @seq, N' (', @note, N'): already in place.');
            CONTINUE;
        END
        IF @fm = 0 AND @expect = -1
        BEGIN
            PRINT CONCAT(@prefix, N' edit ', @seq, N' (', @note, N'): not present (optional edit); skipped.');
            CONTINUE;
        END
        IF @fm <> @expect AND @expect <> -1
        BEGIN
            RAISERROR('%s edit %d: the reviewed code occurs %d time(s), %d expected (fixed code: %d). The live definition differs from the reviewed one. Nothing changed: diff it and adapt the edit.',
                16, 1, @Procedure, @seq, @fm, @expect, @rm);
            RETURN;
        END

        UPDATE h SET p1 = a.pos, p2 = b.pos FROM @hit h JOIN @sig a ON a.rn = h.s JOIN @sig b ON b.rn = h.e;
        PRINT CONCAT(@prefix, N' edit ', @seq, N' (', @note, N'): ', @fm, N' place(s) changed.');
        SET @s = 0;
        WHILE 1 = 1
        BEGIN
            SELECT TOP (1) @s = s FROM @hit WHERE s > @s ORDER BY s;
            IF @@ROWCOUNT = 0 BREAK;
            -- values matched by #ANY# are not printed
            SELECT @was = STRING_AGG(CAST(CASE WHEN a.pos IS NOT NULL AND t.kind = 'L' THEN N'''<value>''' ELSE t.txt END AS nvarchar(max)), N'')
                          WITHIN GROUP (ORDER BY t.pos)
            FROM @t t JOIN @hit h ON h.s = @s AND t.pos BETWEEN h.p1 AND h.p2
            LEFT JOIN (SELECT x.pos FROM @f f JOIN @sig x ON x.rn = @s + f.k - 1 WHERE f.u = N'#ANY#') a ON a.pos = t.pos;
            PRINT CONCAT(N'    was: ', LEFT(REPLACE(REPLACE(@was, NCHAR(13), N''), NCHAR(10), N' '), 3900));
            PRINT CONCAT(N'    now: ', LEFT(REPLACE(REPLACE(@repl, NCHAR(13), N''), NCHAR(10), N' '), 3900));
        END
        UPDATE t SET txt = CASE WHEN t.pos = h.p1 THEN @repl ELSE N'' END
        FROM @t t JOIN @hit h ON t.pos BETWEEN h.p1 AND h.p2;
        SELECT @def = STRING_AGG(CAST(txt AS nvarchar(max)), N'') WITHIN GROUP (ORDER BY pos) FROM @t;
        SET @changed += 1;
    END

    IF @changed = 0
    BEGIN
        PRINT CONCAT(@prefix, N': nothing to change (already fixed).');
        RETURN;
    END

    ------------------------------------------------------------------ CREATE -> CREATE OR ALTER
    DELETE @t; INSERT @t EXEC #V4_TOKENISE @def;
    DECLARE @p int, @q int;
    SELECT @p = MIN(pos) FROM @t WHERE kind NOT IN ('S', 'C');
    IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @p AND UPPER(txt) = N'CREATE')
    BEGIN
        RAISERROR('%s: the definition does not start with CREATE; fix it by hand.', 16, 1, @Procedure);
        RETURN;
    END
    SELECT @q = MIN(pos) FROM @t WHERE pos > @p AND kind NOT IN ('S', 'C');
    IF NOT EXISTS (SELECT 1 FROM @t WHERE pos = @q AND UPPER(txt) = N'OR')
        UPDATE @t SET txt = N'CREATE OR ALTER' WHERE pos = @p;
    DECLARE @new nvarchar(max) = (SELECT STRING_AGG(CAST(txt AS nvarchar(max)), N'') WITHIN GROUP (ORDER BY pos) FROM @t);

    IF @Mode = 'PREVIEW'
    BEGIN
        IF @PrintDefinition = 1
        BEGIN
            PRINT N'---------- new definition (PREVIEW; nothing changed) ----------';
            DECLARE @rest nvarchar(max) = REPLACE(@new, NCHAR(13), N''), @line nvarchar(max), @nlPos int;
            WHILE LEN(@rest + N'x') > 1
            BEGIN
                SET @nlPos = CHARINDEX(NCHAR(10), @rest);
                IF @nlPos = 0 SET @nlPos = LEN(@rest + N'x');
                SET @line = LEFT(@rest, @nlPos - 1);
                SET @rest = SUBSTRING(@rest, @nlPos + 1, LEN(@rest + N'x'));
                WHILE LEN(@line + N'x') - 1 > 4000 BEGIN PRINT LEFT(@line, 4000); SET @line = SUBSTRING(@line, 4001, LEN(@line + N'x')); END
                PRINT @line;
            END
            PRINT N'---------- end ----------';
        END
        PRINT CONCAT(@prefix, N': would be altered (PREVIEW; nothing changed).');
        RETURN;
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN @ansiNulls = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN @quotedId = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @new;
    -- SQL Server stores CREATE OR ALTER as CREATE plus spaces: compare without whitespace.
    DECLARE @cur nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(@Procedure, 'P'));
    SET @cur = REPLACE(REPLACE(REPLACE(REPLACE(@cur, N' ', N''), NCHAR(9), N''), NCHAR(10), N''), NCHAR(13), N'');
    SET @new = REPLACE(REPLACE(REPLACE(REPLACE(@new, N' ', N''), NCHAR(9), N''), NCHAR(10), N''), NCHAR(13), N'');
    IF @cur IS NULL OR REPLACE(@cur, N'CREATEORALTER', N'CREATE') <> REPLACE(@new, N'CREATEORALTER', N'CREATE')
    BEGIN
        RAISERROR('%s: the procedure was not altered as expected.', 16, 1, @Procedure);
        RETURN;
    END
    PRINT CONCAT(@prefix, N': altered.');
END
GO
-- ---------------------------------------------------------------------------------------------------------
-- The edits (reviewed against the local copy of the definitions).
-- ---------------------------------------------------------------------------------------------------------
-- Each change comes in two edits (2026-11-08, generic levels): first the optional one (Expect -1) that turns the ZED-X-only
-- code of this script's first version (where it was applied) into the generic code, then the one that turns the reviewed
-- legacy code into the same generic code. Whichever state a procedure is in, the second run finds everything in place.
INSERT #V4_EDITS (ProcName, Note, Find, Repl, Expect) VALUES
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', N'V4 site levels: products of a surveillance NC as Gold (from the ZED-X-only version)',
 N'IF @CertificationType IN (''Gold'', ''ZEDX'')',
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', -1),
(N'dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE', N'V4 site levels: products of a surveillance NC as Gold',
 N'IF @CertificationType=''Gold''',
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', 1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', N'V4 site levels: product NC answers as Gold (from the ZED-X-only version)',
 N'IF @CertificationType IN (''Gold'', ''ZEDX'')',
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', -1),
(N'dbo.SP_APP_MSME_INSERT_PRODUCT_INFO', N'V4 site levels: product NC answers as Gold',
 N'IF @CertificationType=''Gold''',
 N'IF (@CertificationType = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', 1),
(N'dbo.SP_ASSESSMENT_DA_DETAILS', N'V4 site levels: surveillance products as Gold (from the ZED-X-only version)',
 N'IF @Certification IN (''Gold'', ''ZEDX'')',
 N'IF (@Certification = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@Certification) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', -1),
(N'dbo.SP_ASSESSMENT_DA_DETAILS', N'V4 site levels: surveillance products as Gold',
 N'IF @Certification=''Gold''',
 N'IF (@Certification = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@Certification) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', 1),
(N'dbo.SP_REPORT_GET_DETAILS', N'V4 site levels: report photos as Gold (from the ZED-X-only version)',
 N'ELSE IF @Certification IN (''Gold'', ''ZEDX'')',
 N'ELSE IF (@Certification = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@Certification) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', -1),
(N'dbo.SP_REPORT_GET_DETAILS', N'V4 site levels: report photos as Gold',
 N'ELSE IF @Certification=''Gold''',
 N'ELSE IF (@Certification = ''Gold'' OR dbo.FN_V4_LEVEL_MODE(@Certification) = ''Site'')   -- V4: ZED-X and every V4 site level as Gold', 1),
(N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', N'V4 levels keep their own latest certification (from the ZED-X-only version)',
 N'ELSE IF @CertificationType=''ZEDX'' BEGIN Update MsmeCertifications set QrCodeSeqNo=@QrCodeSeqNo where ZedId=@ZedId and Certification=@CertificationType END',
 N'ELSE IF dbo.FN_V4_LEVEL_MODE(@CertificationType) IS NOT NULL   -- V4: ZED-X and every V4 level, a separate track
		BEGIN
			Update MsmeCertifications set QrCodeSeqNo=@QrCodeSeqNo where ZedId=@ZedId and Certification=@CertificationType
		END', -1),
(N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', N'V4 levels keep their own latest certification',
 N'END ELSE BEGIN Update MsmeCertifications set QrCodeSeqNo=@QrCodeSeqNo where ZedId=@ZedId and Certification=@CertificationType UPDATE MsmeBasicInformation SET LastestCertification=''Gold'' WHERE ZedId=@ZedId END',
 N'END
		ELSE IF dbo.FN_V4_LEVEL_MODE(@CertificationType) IS NOT NULL   -- V4: ZED-X and every V4 level, a separate track
		BEGIN
			Update MsmeCertifications set QrCodeSeqNo=@QrCodeSeqNo where ZedId=@ZedId and Certification=@CertificationType
		END
		ELSE
		BEGIN
		Update MsmeCertifications set QrCodeSeqNo=@QrCodeSeqNo where ZedId=@ZedId and Certification=@CertificationType
		UPDATE MsmeBasicInformation SET LastestCertification=''Gold'' WHERE ZedId=@ZedId
		END', 1),
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', N'V4 site levels: send back as a site level (from the ZED-X-only version)',
 N'Certification in (''Silver'',''Gold'',''ZEDX'')',
 N'(Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site'')', -1),
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', N'V4 site levels: send back as a site level',
 N'Certification in (''Silver'',''Gold'')',
 N'(Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site'')', 2),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', N'V4 site levels: re-certification after an NC5 rejection, as Silver / Gold (from the ZED-X-only version)',
 N'IF @CertificationType IN (''Silver'', ''Gold'', ''ZEDX'')',
 N'IF (@CertificationType IN (''Silver'', ''Gold'') OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')   -- V4: ZED-X and every V4 site level', -1),
(N'dbo.SP_MONITORING_REJECT_FINAL_SUBMIT', N'V4 site levels: re-certification after an NC5 rejection, as Silver / Gold',
 N'IF @CertificationType IN (''Silver'', ''Gold'')',
 N'IF (@CertificationType IN (''Silver'', ''Gold'') OR dbo.FN_V4_LEVEL_MODE(@CertificationType) = ''Site'')   -- V4: ZED-X and every V4 site level', 1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', N'V4 site levels: surveillance past its NC closure date rejected as Silver / Gold (from the ZED-X-only version)',
 N'Certification in (''Silver'',''Gold'',''ZEDX'')',
 N'(Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site'')', -1),
(N'dbo.SP_ASSESSMENT_DA_AUTO_REJECT', N'V4 site levels: surveillance past its NC closure date rejected as Silver / Gold',
 N'Certification in (''Silver'',''Gold'')',
 N'(Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site'')', 2);
GO

DECLARE @Mode varchar(10) = 'APPLY';     -- PREVIEW: print only. APPLY: alter the procedures (all or none).
DECLARE @PrintDefinitions bit = 0;       -- 1: PREVIEW also prints each new definition in full.
SET XACT_ABORT ON;
BEGIN TRY
    IF OBJECT_ID(N'dbo.FN_V4_LEVEL_MODE', N'FN') IS NULL
        THROW 50014, 'dbo.FN_V4_LEVEL_MODE is missing: run migration 0066 on this database first.', 1;
    BEGIN TRANSACTION;
    DECLARE @procs TABLE (n int IDENTITY(1, 1) PRIMARY KEY, ProcName nvarchar(300) NOT NULL);
    INSERT @procs (ProcName) SELECT ProcName FROM #V4_EDITS GROUP BY ProcName ORDER BY MIN(Seq);
    DECLARE @n int = 0, @proc nvarchar(300);
    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @n = n, @proc = ProcName FROM @procs WHERE n > @n ORDER BY n;
        IF @@ROWCOUNT = 0 BREAK;
        EXEC #V4_REWRITE_PROCEDURE @Procedure = @proc, @Mode = @Mode, @PrintDefinition = @PrintDefinitions;
    END
    COMMIT TRANSACTION;
    IF @Mode = 'PREVIEW' PRINT N'PREVIEW: nothing was changed. Set @Mode = ''APPLY'' to make the changes.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
IF OBJECT_ID('tempdb..#V4_REWRITE_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_REWRITE_PROCEDURE;
IF OBJECT_ID('tempdb..#V4_TOKENISE') IS NOT NULL DROP PROCEDURE #V4_TOKENISE;
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
GO

-- Marker: written only when every part above succeeded (the runner stops at the first error).
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'dbo.Users') AND name = N'V4_0174_ReviewedFixes')
    EXEC sys.sp_addextendedproperty @name = N'V4_0174_ReviewedFixes', @value = N'database/fixes applied by migration 0174', @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'Users';
GO
