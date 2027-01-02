-- Run on ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE. Safe to re-run.
--
-- Rule 110 (the user, 2027-01-02): a deactivated unit can be brought back (Registered MSMEs -> Deactivated units).
-- SP_MSME_DISABLE_PLANT moved the unit to the three *DeletedRecords tables with a fixed, old list of columns: whatever was added later
-- (the case's flow, the agency's window, the paid Silver / Gold surveillance, capacity figures ...) was lost, and an error was swallowed
-- while the page said "deactivated". Now:
--   * every row is also kept whole, as JSON, in FullRecord (columns added later are kept without a new migration);
--   * who, when and why are kept on all three databases, and whether the unit's login was active;
--   * an error stops the deactivation and is reported;
--   * SP_MSME_REVERT_DISABLED_PLANT (main only, never called by the portal, TOP 1 level only, old columns only) brings the whole unit
--     back on all three databases. A unit deactivated before this migration has no FullRecord: what was kept then is brought back.
-- New columns of the legacy tables:
--   dbo.MsmeDeletedRecords                      DisabledOn, DisableBatch, FullRecord, LoginWasActive, RevertedOn, RevertedBy, RevertRemarks
--                                               (DisabledBy, DisabledRole, RevertToLive too where they were missing)
--   dbo.MsmeBasicInformationDeletedRecords      DisableBatch, FullRecord
--   dbo.MsmeCertificationsDeletedRecords        DisableBatch, FullRecord
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'DisabledBy') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD DisabledBy varchar(50) NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'DisabledRole') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD DisabledRole varchar(50) NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'RevertToLive') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD RevertToLive varchar(50) NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'DisabledOn') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD DisabledOn datetime NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'DisableBatch') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD DisableBatch uniqueidentifier NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'FullRecord') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD FullRecord nvarchar(max) NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'LoginWasActive') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD LoginWasActive bit NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'RevertedOn') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD RevertedOn datetime NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'RevertedBy') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD RevertedBy varchar(50) NULL;
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'RevertRemarks') IS NULL ALTER TABLE dbo.MsmeDeletedRecords ADD RevertRemarks varchar(2000) NULL;
IF COL_LENGTH('dbo.MsmeBasicInformationDeletedRecords', 'DisableBatch') IS NULL ALTER TABLE dbo.MsmeBasicInformationDeletedRecords ADD DisableBatch uniqueidentifier NULL;
IF COL_LENGTH('dbo.MsmeBasicInformationDeletedRecords', 'FullRecord') IS NULL ALTER TABLE dbo.MsmeBasicInformationDeletedRecords ADD FullRecord nvarchar(max) NULL;
IF COL_LENGTH('dbo.MsmeCertificationsDeletedRecords', 'DisableBatch') IS NULL ALTER TABLE dbo.MsmeCertificationsDeletedRecords ADD DisableBatch uniqueidentifier NULL;
IF COL_LENGTH('dbo.MsmeCertificationsDeletedRecords', 'FullRecord') IS NULL ALTER TABLE dbo.MsmeCertificationsDeletedRecords ADD FullRecord nvarchar(max) NULL;
GO
CREATE OR ALTER PROC dbo.SP_MSME_DISABLE_PLANT
(
    @ZedId varchar(100) = NULL,
    @UserId varchar(50) = NULL,
    @RoleId varchar(50) = NULL,
    @DisableRemarks varchar(2000) = NULL
)
AS
BEGIN
    -- V4 0325: the whole rows are kept (FullRecord), errors are reported.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Main only (as before): a request that is not a Super Admin's is noted, nothing is deactivated.
    IF OBJECT_ID('dbo.DisabledFromIosHistory') IS NOT NULL AND DB_NAME() LIKE '%ZEDCS[_]V2[_]LIVE' AND ISNULL(@RoleId, '') <> '10'
    BEGIN
        INSERT INTO dbo.DisabledFromIosHistory (ZedId) VALUES (@ZedId);
        RETURN;
    END;

    BEGIN TRAN;

    IF NOT EXISTS (SELECT 1 FROM dbo.Msme WITH (UPDLOCK, HOLDLOCK) WHERE ZedId = @ZedId)
        THROW 50325, 'This unit is not active any more: it was deactivated already.', 1;

    DECLARE @Batch uniqueidentifier = NEWID(), @Udyam varchar(50), @PAddress varchar(500), @Sql nvarchar(max), @Live sysname, @Arch sysname,
            @Cols nvarchar(max), @Values nvarchar(max);
    SELECT TOP (1) @Udyam = B.UdyogAadharNo, @PAddress = M.PAddress
    FROM dbo.Msme M LEFT JOIN dbo.MsmeBasicInformation B ON B.ZedId = M.ZedId WHERE M.ZedId = @ZedId;

    DECLARE T CURSOR LOCAL FAST_FORWARD FOR
        SELECT v.Live, v.Arch FROM (VALUES (1, N'Msme', N'MsmeDeletedRecords'), (2, N'MsmeBasicInformation', N'MsmeBasicInformationDeletedRecords'),
            (3, N'MsmeCertifications', N'MsmeCertificationsDeletedRecords')) v(No, Live, Arch) ORDER BY v.No;
    OPEN T;
    FETCH NEXT FROM T INTO @Live, @Arch;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        -- The columns both tables have, as before (a text longer than the archive's column is cut there; FullRecord keeps it whole).
        SELECT @Cols = STRING_AGG(CAST(QUOTENAME(a.name) AS nvarchar(max)), N', ') WITHIN GROUP (ORDER BY a.column_id),
               @Values = STRING_AGG(CAST(CASE WHEN TYPE_NAME(a.system_type_id) IN ('varchar', 'char', 'nvarchar', 'nchar') AND a.max_length > 0
                    THEN N'LEFT(L.' + QUOTENAME(a.name) + N', ' + CAST(a.max_length / CASE WHEN TYPE_NAME(a.system_type_id) IN ('nvarchar', 'nchar') THEN 2 ELSE 1 END AS nvarchar(10)) + N')'
                    ELSE N'L.' + QUOTENAME(a.name) END AS nvarchar(max)), N', ') WITHIN GROUP (ORDER BY a.column_id)
        FROM sys.columns a JOIN sys.columns l ON l.object_id = OBJECT_ID(N'dbo.' + @Live) AND l.name = a.name
        WHERE a.object_id = OBJECT_ID(N'dbo.' + @Arch) AND a.is_identity = 0 AND a.is_computed = 0;

        SET @Sql = N'INSERT INTO dbo.' + QUOTENAME(@Arch) + N' (' + @Cols + N', DisableBatch, FullRecord) SELECT ' + @Values
            + N', @Batch, (SELECT L.* FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER) FROM dbo.' + QUOTENAME(@Live) + N' L WHERE L.ZedId = @ZedId;';
        EXEC sys.sp_executesql @Sql, N'@ZedId varchar(100), @Batch uniqueidentifier', @ZedId, @Batch;
        FETCH NEXT FROM T INTO @Live, @Arch;
    END;
    CLOSE T;
    DEALLOCATE T;

    UPDATE dbo.MsmeDeletedRecords
    SET DisableRemarks = @DisableRemarks, DisabledBy = @UserId, DisabledRole = @RoleId, DisabledOn = GETDATE(),
        LoginWasActive = (SELECT TOP (1) CASE WHEN U.IsActive = 1 THEN 1 ELSE 0 END FROM dbo.Users U WHERE U.UserId = @ZedId ORDER BY CASE WHEN U.IsActive = 1 THEN 0 ELSE 1 END)
    WHERE DisableBatch = @Batch;

    UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @ZedId;
    DELETE FROM dbo.Msme WHERE ZedId = @ZedId;
    DELETE FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId;
    DELETE FROM dbo.MsmeCertifications WHERE ZedId = @ZedId;

    -- Main: the duplicate counts of the other units of the same Udyam registration and plant address (as before).
    DECLARE @Recount sysname = N'dbo.SP_MSME_DUPLICATE_UDYAM_PADDRESS_COUNTS_UPDATE';
    IF OBJECT_ID(@Recount) IS NOT NULL EXEC @Recount @Udyam, @PAddress;

    COMMIT TRAN;
END
GO
CREATE OR ALTER PROC dbo.SP_MSME_REVERT_DISABLED_PLANT
(
    @ZedId varchar(100) = NULL,
    @UserId varchar(50) = NULL,
    @RoleId varchar(50) = NULL,
    @DisableRemarks varchar(2000) = NULL -- the reason for bringing the unit back
)
AS
BEGIN
    -- V4 0325: the unit as it was, every level and every column; what was deactivated before 0325 with the columns kept then.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;

    IF EXISTS (SELECT 1 FROM dbo.Msme WITH (UPDLOCK, HOLDLOCK) WHERE ZedId = @ZedId)
        THROW 50326, 'This unit is active: it was brought back already.', 1;

    DECLARE @Batch uniqueidentifier, @LoginWasActive bit, @Found bit = 0;
    SELECT TOP (1) @Batch = DisableBatch, @LoginWasActive = LoginWasActive, @Found = 1
    FROM dbo.MsmeDeletedRecords WITH (UPDLOCK, HOLDLOCK)
    WHERE ZedId = @ZedId AND ISNULL(RevertToLive, '') <> 'Yes' ORDER BY DisabledOn DESC;
    IF @Found = 0
        THROW 50327, 'This unit is not among the deactivated units.', 1;

    DECLARE @Sql nvarchar(max), @Live sysname, @Arch sysname, @Cols nvarchar(max), @With nvarchar(max), @Record nvarchar(max), @Identity bit, @Key nvarchar(20);

    DECLARE T CURSOR LOCAL FAST_FORWARD FOR
        SELECT v.Live, v.Arch FROM (VALUES (1, N'Msme', N'MsmeDeletedRecords'), (2, N'MsmeBasicInformation', N'MsmeBasicInformationDeletedRecords'),
            (3, N'MsmeCertifications', N'MsmeCertificationsDeletedRecords')) v(No, Live, Arch) ORDER BY v.No;
    OPEN T;
    FETCH NEXT FROM T INTO @Live, @Arch;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @Identity = CASE WHEN EXISTS (SELECT 1 FROM sys.identity_columns WHERE object_id = OBJECT_ID(N'dbo.' + @Live)) THEN 1 ELSE 0 END;
        SELECT @Cols = NULL, @With = NULL, @Record = NULL;
        IF @Batch IS NOT NULL
        BEGIN
            SET @Sql = N'SELECT TOP (1) @Record = FullRecord FROM dbo.' + QUOTENAME(@Arch) + N' WHERE DisableBatch = @Batch;';
            EXEC sys.sp_executesql @Sql, N'@Batch uniqueidentifier, @Record nvarchar(max) OUTPUT', @Batch, @Record OUTPUT;
            -- The columns the record has (a column added since keeps its default).
            SELECT @Cols = STRING_AGG(CAST(QUOTENAME(c.name) AS nvarchar(max)), N', ') WITHIN GROUP (ORDER BY c.column_id),
                   @With = STRING_AGG(CAST(QUOTENAME(c.name) + N' ' + TYPE_NAME(c.system_type_id) + CASE
                        WHEN TYPE_NAME(c.system_type_id) IN ('varchar', 'char', 'varbinary', 'binary') THEN N'(' + CASE WHEN c.max_length = -1 THEN N'max' ELSE CAST(c.max_length AS nvarchar(10)) END + N')'
                        WHEN TYPE_NAME(c.system_type_id) IN ('nvarchar', 'nchar') THEN N'(' + CASE WHEN c.max_length = -1 THEN N'max' ELSE CAST(c.max_length / 2 AS nvarchar(10)) END + N')'
                        WHEN TYPE_NAME(c.system_type_id) IN ('decimal', 'numeric') THEN N'(' + CAST(c.precision AS nvarchar(10)) + N', ' + CAST(c.scale AS nvarchar(10)) + N')'
                        WHEN TYPE_NAME(c.system_type_id) IN ('datetime2', 'datetimeoffset', 'time') THEN N'(' + CAST(c.scale AS nvarchar(10)) + N')'
                        ELSE N'' END + N' ''$."' + c.name + N'"''' AS nvarchar(max)), N', ') WITHIN GROUP (ORDER BY c.column_id)
            FROM sys.columns c
            WHERE c.object_id = OBJECT_ID(N'dbo.' + @Live) AND c.is_computed = 0
              AND EXISTS (SELECT 1 FROM OPENJSON(@Record) J WHERE J.[key] COLLATE DATABASE_DEFAULT = c.name COLLATE DATABASE_DEFAULT);
            SET @Sql = N'INSERT INTO dbo.' + QUOTENAME(@Live) + N' (' + @Cols + N') SELECT ' + @Cols + N' FROM (SELECT FullRecord FROM dbo.' + QUOTENAME(@Arch)
                + N' WHERE DisableBatch = @Batch) A CROSS APPLY OPENJSON(A.FullRecord) WITH (' + @With + N') J;';
        END
        ELSE
        BEGIN
            -- Deactivated before 0325: one row per unit, for the certifications one per Id (the same row archived twice counts once).
            SET @Key = CASE WHEN @Live = N'MsmeCertifications' THEN N'Id' ELSE N'ZedId' END;
            SELECT @Cols = STRING_AGG(CAST(QUOTENAME(c.name) AS nvarchar(max)), N', ') WITHIN GROUP (ORDER BY c.column_id)
            FROM sys.columns c JOIN sys.columns a ON a.object_id = OBJECT_ID(N'dbo.' + @Arch) AND a.name = c.name
            WHERE c.object_id = OBJECT_ID(N'dbo.' + @Live) AND c.is_computed = 0 AND (c.is_identity = 0 OR @Live = N'MsmeCertifications');
            IF @Live <> N'MsmeCertifications' SET @Identity = 0;
            SET @Sql = N'INSERT INTO dbo.' + QUOTENAME(@Live) + N' (' + @Cols + N') SELECT ' + @Cols + N' FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY ' + @Key
                + N' ORDER BY (SELECT NULL)) AS RowNo__ FROM dbo.' + QUOTENAME(@Arch) + N' WHERE ZedId = @ZedId) A WHERE RowNo__ = 1;';
        END;
        IF @Cols IS NOT NULL
        BEGIN
            IF @Identity = 1 SET @Sql = N'SET IDENTITY_INSERT dbo.' + QUOTENAME(@Live) + N' ON; ' + @Sql + N' SET IDENTITY_INSERT dbo.' + QUOTENAME(@Live) + N' OFF;';
            EXEC sys.sp_executesql @Sql, N'@ZedId varchar(100), @Batch uniqueidentifier', @ZedId, @Batch;
        END;
        FETCH NEXT FROM T INTO @Live, @Arch;
    END;
    CLOSE T;
    DEALLOCATE T;

    -- The login as it was (not known for the older ones: active).
    IF ISNULL(@LoginWasActive, 1) = 1 UPDATE dbo.Users SET IsActive = 1 WHERE UserId = @ZedId;

    UPDATE dbo.MsmeDeletedRecords SET RevertToLive = 'Yes', RevertedOn = GETDATE(), RevertedBy = @UserId, RevertRemarks = @DisableRemarks
    WHERE ZedId = @ZedId AND ISNULL(RevertToLive, '') <> 'Yes';

    DECLARE @Recount sysname = N'dbo.SP_MSME_DUPLICATE_UDYAM_PADDRESS_COUNTS_UPDATE';
    IF OBJECT_ID(@Recount) IS NOT NULL
    BEGIN
        DECLARE @Udyam varchar(50), @PAddress varchar(500);
        SELECT TOP (1) @Udyam = B.UdyogAadharNo, @PAddress = M.PAddress
        FROM dbo.Msme M LEFT JOIN dbo.MsmeBasicInformation B ON B.ZedId = M.ZedId WHERE M.ZedId = @ZedId;
        EXEC @Recount @Udyam, @PAddress;
    END;

    COMMIT TRAN;
END
GO
