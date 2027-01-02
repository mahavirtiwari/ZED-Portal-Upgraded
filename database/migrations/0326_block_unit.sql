-- V4 0326 (2027-01-02, the user on rules 103 / 110: "Should we have a block?", "Yes, please go ahead."): an applicant is blocked, not
-- deactivated, when the unit has shifted or closed or there is a complaint. ZEDCS_V2_LIVE only. Safe to re-run.
--   dbo.Msme  BlockedOn, BlockedBy, BlockReason (SHIFTED, CLOSED, COMPLAINT, OTHER), BlockRemarks, ShiftedToZedId (the unit's new ZED ID),
--             BlockLoginWasActive. The unit, its certificates and payments stay where they are, so no number changes.
--   SP_V4_LEVEL_SURVEILLANCE_SCHEDULE, SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION: a blocked unit is left out (no notice,
--             reminder, suspension or renewal mail) until it is unblocked.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50328, '0326_block_unit runs on ZEDCS_V2_LIVE only.', 1;
GO
IF COL_LENGTH('dbo.Msme', 'BlockedOn') IS NULL ALTER TABLE dbo.Msme ADD BlockedOn datetime NULL;
IF COL_LENGTH('dbo.Msme', 'BlockedBy') IS NULL ALTER TABLE dbo.Msme ADD BlockedBy varchar(50) NULL;
IF COL_LENGTH('dbo.Msme', 'BlockReason') IS NULL ALTER TABLE dbo.Msme ADD BlockReason varchar(20) NULL;
IF COL_LENGTH('dbo.Msme', 'BlockRemarks') IS NULL ALTER TABLE dbo.Msme ADD BlockRemarks nvarchar(2000) NULL;
IF COL_LENGTH('dbo.Msme', 'ShiftedToZedId') IS NULL ALTER TABLE dbo.Msme ADD ShiftedToZedId varchar(50) NULL;
IF COL_LENGTH('dbo.Msme', 'BlockLoginWasActive') IS NULL ALTER TABLE dbo.Msme ADD BlockLoginWasActive bit NULL;
GO
DECLARE @Edits TABLE (Obj sysname, Find nvarchar(400), Replacement nvarchar(500));
INSERT INTO @Edits VALUES
    (N'dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE', N'WHERE C.Certification = @c AND C.CertificationStatusDate IS NOT NULL',
     N'WHERE M.BlockedOn IS NULL /* V4 0326 */ AND C.Certification = @c AND C.CertificationStatusDate IS NOT NULL'),
    (N'dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION', N'WHERE (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL',
     N'WHERE M.BlockedOn IS NULL /* V4 0326 */ AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL');
DECLARE @Obj sysname, @Find nvarchar(400), @Rep nvarchar(500), @Def nvarchar(max), @Count int, @At int, @Msg nvarchar(2048);
DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Obj, Find, Replacement FROM @Edits;
OPEN e;
FETCH NEXT FROM e INTO @Obj, @Find, @Rep;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Def = OBJECT_DEFINITION(OBJECT_ID(@Obj, 'P'));
    SET @Count = (DATALENGTH(@Def) - DATALENGTH(REPLACE(@Def, @Find, N''))) / DATALENGTH(@Find);
    IF CHARINDEX(N'V4 0326', @Def) > 0
        PRINT CONCAT(@Obj, N': already edited.');
    ELSE IF ISNULL(@Count, 0) <> 1
    BEGIN
        SET @Msg = CONCAT(@Obj, N': the units'' filter was found ', ISNULL(@Count, 0), N' time(s), expected 1. Nothing was changed in it.');
        THROW 50329, @Msg, 1;
    END
    ELSE
    BEGIN
        SET @Def = REPLACE(@Def, @Find, @Rep);
        SET @At = PATINDEX(N'%CREATE%PROC%', @Def);
        SET @Def = STUFF(@Def, @At, 6, N'ALTER');
        -- "CREATE OR ALTER": "ALTER OR ALTER" is not a statement.
        IF @Def LIKE N'%ALTER[ ]OR[ ]ALTER%PROC%' SET @Def = REPLACE(@Def, N'ALTER OR ALTER', N'ALTER');
        EXEC sys.sp_executesql @Def;
        PRINT CONCAT(@Obj, N': blocked units are left out.');
    END
    FETCH NEXT FROM e INTO @Obj, @Find, @Rep;
END
CLOSE e;
DEALLOCATE e;
GO
