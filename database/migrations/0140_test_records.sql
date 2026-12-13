-- V4 0140 (2026-12-05, after the Master Admin audit: a test agency holding real cases, test POs "fsdvsdg" holding 2787 cases).
-- Run on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE (main first), after 0098, 0116, 0117 and 0130 / 0130_ratings_surveillance.
-- Additive and safe to re-run.
--
-- The "Is test record" tick of Administration -> Data health (main portal, the Admin only), a column on the legacy tables:
--   dbo.Users.IsTestRecord           bit NULL (NULL / 0 = a real login), all three databases. Set on main by the Admin; the portal
--                                    copies it to the surveillance copy of the same login (agencies sign in there too).
--   dbo.PurchaseOrders.IsTestRecord  bit NULL, ZEDCS_V2_LIVE and ZED_CONSULTANT (the portal's PO reads are shared by both).
-- A ticked record is left out of the automatic allotment, the dashboards and the MIS counts; it stays on the lists and screens.
-- Main's automatic allotment (every SQL round robin and facilitator branch goes through these two functions):
--   dbo.FN_V4_AGENCY_ELIGIBLE     0117's function with the test check added (the same one line as 0117, plus the test condition)
--   dbo.FN_V4_AGENCY_PO_STOPPED   0116's function: a test PO is not counted; a test agency has no room
-- Surveillance's round robin (ZED_SURVEILLANCE SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED, 0130_ratings_surveillance) already checks the
-- agency on main's dbo.Users: the test condition is added there (pattern edit, marker V4_0140). When an earlier migration re-creates
-- these objects on a re-run, this file runs after it and puts the check back.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT', N'ZED_SURVEILLANCE')
    THROW 50140, '0140 runs on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE.', 1;
GO
IF COL_LENGTH('dbo.Users', 'IsTestRecord') IS NULL
    ALTER TABLE dbo.Users ADD IsTestRecord bit NULL;
GO
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT') AND OBJECT_ID(N'dbo.PurchaseOrders', N'U') IS NULL
    THROW 50140, '0140 needs dbo.PurchaseOrders (migration 0098).', 1;
IF DB_NAME() IN (N'ZEDCS_V2_LIVE', N'ZED_CONSULTANT') AND COL_LENGTH('dbo.PurchaseOrders', 'IsTestRecord') IS NULL
    ALTER TABLE dbo.PurchaseOrders ADD IsTestRecord bit NULL;
GO

-- ---------------------------------------------------------------------------------------------------------
-- Main: the automatic allotment's two functions (full bodies; 0116 / 0117 re-create them on a re-run, then this file again).
-- ---------------------------------------------------------------------------------------------------------
IF DB_NAME() = N'ZEDCS_V2_LIVE' AND (OBJECT_ID(N'dbo.FN_V4_AGENCY_ELIGIBLE') IS NULL OR OBJECT_ID(N'dbo.FN_V4_CASE_DESKTOP') IS NULL)
    THROW 50140, '0140 on ZEDCS_V2_LIVE needs migrations 0116 and 0117.', 1;
GO
-- 2026-12-13 (code review): not over 0161's version (its "no PO = stopped" rule) on a re-run.
IF DB_NAME() = N'ZEDCS_V2_LIVE'
   AND ISNULL(OBJECT_DEFINITION(OBJECT_ID(N'dbo.FN_V4_AGENCY_PO_STOPPED')), N'') NOT LIKE N'%V4 0161%'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_PO_STOPPED (@AgencyId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0116: the agency''s purchase orders for the level are used up (PoLimits: cases counted since the first PO, surveillance
    -- visits left out, plus the cases allotted and not finished). No PO = no limit.
    -- V4 0140: a PO ticked as a test record counts as if it were not there; a test agency (dbo.Users.IsTestRecord) has no room at
    -- all, so the facilitator ("Direct") branches, which ask only this function, never pick it either.
    DECLARE @Agency varchar(50) = LTRIM(RTRIM(@AgencyId)), @Cases int, @FirstPo datetime;
    IF EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Agency AND IsTestRecord = 1) RETURN 1;
    SELECT @Cases = SUM(Cases), @FirstPo = MIN(PoDate) FROM dbo.PurchaseOrders
    WHERE PartyId = @Agency AND Level = @Level AND ISNULL(IsTestRecord, 0) = 0;
    IF @FirstPo IS NULL RETURN 0;
    DECLARE @Used int = (SELECT COUNT(*) FROM dbo.MsmeCertifications C
                         WHERE LTRIM(RTRIM(C.ExpAgencyId)) = @Agency AND C.Certification = @Level AND C.ExpCountedOn >= @FirstPo
                           AND ISNULL(C.ExpCaseKind, '''') <> ''Surveillance'');
    DECLARE @Open int = (SELECT COUNT(*) FROM dbo.MsmeCertifications C
                         WHERE LTRIM(RTRIM(C.CertificationBodyUserId)) = @Agency AND C.Certification = @Level AND C.ExpCountedOn IS NULL
                           AND C.CertificationStatus BETWEEN 2 AND 98 AND C.CertificationStatus <> 16
                           AND NOT (C.CertificationStatus = 6 AND (NULLIF(LTRIM(RTRIM(C.DaCertificateNo)), '''') IS NOT NULL
                                    OR ISNULL(C.CertificationPhase, ''PENDING'') NOT IN (''PENDING'', ''REJECTED''))));
    RETURN CASE WHEN @Used + @Open >= ISNULL(@Cases, 0) THEN 1 ELSE 0 END;
END';
GO
IF DB_NAME() = N'ZEDCS_V2_LIVE'
    EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FN_V4_AGENCY_ELIGIBLE (@AgencyId varchar(50), @ZedId varchar(50), @Level varchar(50))
RETURNS bit
AS
BEGIN
    -- V4 0116 (the owner, 2026-11-27: automatic allotment by PO, states and sectors): the agency
    --   * has the permission the case''s flow needs (Desktop only: DesktopVerification; with a remote / onsite visit: SiteVerification;
    --     V4 0117: the case''s flow, FN_V4_CASE_DESKTOP),
    --   * covers the unit''s plant state (AgencyUserStates; none listed = every state) and NIC sector (UserNicSectors; none = every one),
    --   * and its purchase order for the level is not used up.
    DECLARE @Agency varchar(50) = LTRIM(RTRIM(@AgencyId));
    --   * V4 0140: and is not ticked as a test record (Administration -> Data health; dbo.Users.IsTestRecord).
    IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @Agency AND RoleId = 2 AND IsActive = 1 AND ISNULL(IsTestRecord, 0) = 0
                   AND CASE WHEN dbo.FN_V4_CASE_DESKTOP(@ZedId, @Level) = 1 THEN ISNULL(DesktopVerification, 0) ELSE ISNULL(SiteVerification, 0) END = 1)
        RETURN 0;
    IF EXISTS (SELECT 1 FROM dbo.AgencyUserStates WHERE UserId = @Agency AND RoleId = 2)
       AND NOT EXISTS (SELECT 1 FROM dbo.AgencyUserStates A JOIN dbo.Msme M ON M.ZedId = @ZedId
                       WHERE A.UserId = @Agency AND A.RoleId = 2 AND LTRIM(RTRIM(A.States)) = LTRIM(RTRIM(M.PStateName)))
        RETURN 0;
    IF EXISTS (SELECT 1 FROM dbo.UserNicSectors WHERE UserId = @Agency AND RoleId = 2)
       AND NOT EXISTS (SELECT 1 FROM dbo.UserNicSectors S JOIN dbo.Msme M ON M.ZedId = @ZedId
                       WHERE S.UserId = @Agency AND S.RoleId = 2 AND LTRIM(RTRIM(S.NicSectorCode)) = SUBSTRING(LTRIM(M.TwoDigitActivity), 1, 2))
        RETURN 0;
    RETURN CASE WHEN dbo.FN_V4_AGENCY_PO_STOPPED(@Agency, @Level) = 1 THEN 0 ELSE 1 END;
END';
GO

-- ---------------------------------------------------------------------------------------------------------
-- Surveillance: the round robin's agency check on main's dbo.Users (pattern edit).
-- ---------------------------------------------------------------------------------------------------------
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
IF DB_NAME() = N'ZED_SURVEILLANCE'
    INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
    (N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 1,
     N'M.RoleId = 2 AND M.IsActive = 1)',
     N'M.RoleId = 2 AND M.IsActive = 1 AND ISNULL(M.IsTestRecord, 0) = 0 /* V4_0140: not a test agency */)', 1);
GO
IF DB_NAME() = N'ZED_SURVEILLANCE'
    EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', @Marker = N'V4_0140';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0140 test records are in place.');
GO
