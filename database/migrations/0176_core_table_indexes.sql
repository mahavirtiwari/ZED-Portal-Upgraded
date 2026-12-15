-- 0176_core_table_indexes.sql  (all three databases)
-- 2026-12-15 (index review): the legacy tables the portal reads most are heaps (no clustered index, no primary key) with no
-- index at all, so every lookup of one unit reads the whole table. Nearly every procedure and backend query on them filters
-- by ZedId (with Certification / SectionType / NcCount) or, for Users, by UserId, Email or MobileNo. This adds one
-- nonclustered index per table on that column, with the few small columns those queries test next as INCLUDE columns.
-- Keys are single columns on purpose: rows of one ZED ID keep the order they are read in today, so a legacy query without
-- ORDER BY returns its rows as before. Nothing is made unique and no clustered index or primary key is added.
-- Size and time: each index holds the key (varchar(50)) plus a row locator and the INCLUDE columns, about 60-90 bytes a
-- row; on the zedv3 tables (data since 2026-11-06) each builds in well under a second. Not ONLINE: SQL Server Express has
-- no online index build, so each table is locked for the build (milliseconds at today's sizes).
-- Re-runnable: an index that exists is skipped; a table or column missing in a database is skipped.
SET NOCOUNT ON;
DECLARE @Ix TABLE (Seq int IDENTITY(1, 1) PRIMARY KEY, TableName sysname NOT NULL, IndexName sysname NOT NULL, KeyCol sysname NOT NULL, Inc nvarchar(400) NULL);
INSERT @Ix (TableName, IndexName, KeyCol, Inc) VALUES
    (N'MsmeCertifications',         N'IX_MsmeCertifications_ZedId',         N'ZedId',  N'Certification,CertificationStatus,NcCount'),
    (N'Msme',                       N'IX_Msme_ZedId',                       N'ZedId',  NULL),
    (N'MsmeBasicInformation',       N'IX_MsmeBasicInformation_ZedId',       N'ZedId',  NULL),
    (N'MsmeHistory',                N'IX_MsmeHistory_ZedId',                N'ZedId',  N'CertificationType'),
    (N'MsmeRequirements',           N'IX_MsmeRequirements_ZedId',           N'ZedId',  N'SectionType,NcCount'),
    (N'MsmeSections',               N'IX_MsmeSections_ZedId',               N'ZedId',  N'SectionType,NcCount'),
    (N'MsmeOptions',                N'IX_MsmeOptions_ZedId',                N'ZedId',  N'SectionType,NcCount'),
    (N'MsmeEvidences',              N'IX_MsmeEvidences_ZedId',              N'ZedId',  N'SectionType,NcCount'),
    (N'MsmePaymentInfo',            N'IX_MsmePaymentInfo_ZedId',            N'ZedId',  N'Certification'),
    (N'PaymentGateWayTransactions', N'IX_PaymentGateWayTransactions_ZedId', N'ZedId',  N'Certification,PaymentRefId'),
    (N'SaPhotos',                   N'IX_SaPhotos_ZedId',                   N'ZedId',  N'Certification,NcCount,PhotoType'),
    (N'SaRequirementPhotos',        N'IX_SaRequirementPhotos_ZedId',        N'ZedId',  N'Certification,NcCount,RequirementId'),
    (N'AssessorComments',           N'IX_AssessorComments_ZedId',           N'ZedId',  N'Certification'),
    (N'Meetings',                   N'IX_Meetings_ZedId',                   N'ZedId',  N'CertificationType,MeetingType'),
    (N'MeetingParticipants',        N'IX_MeetingParticipants_ZedId',        N'ZedId',  N'CertificationType,MeetingType'),
    (N'Users',                      N'IX_Users_UserId',                     N'UserId', N'RoleId,IsActive'),
    (N'Users',                      N'IX_Users_Email',                      N'Email',  NULL),
    (N'Users',                      N'IX_Users_MobileNo',                   N'MobileNo', NULL);

DECLARE @Seq int = 0, @T sysname, @N sysname, @K sysname, @Inc nvarchar(400), @IncSql nvarchar(800), @Ok bit, @Sql nvarchar(max);
WHILE 1 = 1
BEGIN
    SELECT TOP (1) @Seq = Seq, @T = TableName, @N = IndexName, @K = KeyCol, @Inc = Inc FROM @Ix WHERE Seq > @Seq ORDER BY Seq;
    IF @@ROWCOUNT = 0 BREAK;
    IF OBJECT_ID(N'dbo.' + QUOTENAME(@T), N'U') IS NULL OR COL_LENGTH(N'dbo.' + @T, @K) IS NULL
       OR EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.' + QUOTENAME(@T)) AND name = @N)
        CONTINUE;
    -- A key column of MAX length cannot be indexed: skip rather than fail.
    IF COL_LENGTH(N'dbo.' + @T, @K) = -1 CONTINUE;
    SELECT @Ok = 1, @IncSql = NULL;
    SELECT @IncSql = CONCAT(@IncSql + N', ', QUOTENAME(LTRIM(RTRIM(value))))
    FROM STRING_SPLIT(ISNULL(@Inc, N''), N',')
    WHERE LTRIM(RTRIM(value)) <> N'' AND COL_LENGTH(N'dbo.' + @T, LTRIM(RTRIM(value))) IS NOT NULL;
    SET @Sql = N'CREATE NONCLUSTERED INDEX ' + QUOTENAME(@N) + N' ON dbo.' + QUOTENAME(@T) + N' (' + QUOTENAME(@K) + N')'
             + ISNULL(N' INCLUDE (' + @IncSql + N')', N'') + N';';
    EXEC sys.sp_executesql @Sql;
    PRINT N'Created ' + @T + N'.' + @N;
END
GO
