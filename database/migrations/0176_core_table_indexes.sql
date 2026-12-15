-- 0176_core_table_indexes.sql  (all three databases)
-- 2026-12-15 (index review): the legacy tables the portal reads most are heaps (no clustered index, no primary key) with no
-- index at all, so every lookup of one unit reads the whole table. Nearly every procedure and backend query on them filters
-- by ZedId (with Certification / SectionType / NcCount) or, for Users, by UserId, Email or MobileNo; the agency and assessor
-- lists filter MsmeCertifications by CertificationBodyUserId, DesktopAssessorId or SiteAssessorId, the state lists Msme by
-- StateId, and the Udyam and same-PAN checks MsmeBasicInformation by UdyogAadharNo and PanNo. This adds one nonclustered
-- index per lookup, with the few small columns those queries read next as INCLUDE columns.
-- Row order: an index on a heap keeps the rows of one key in the byte order of their row addresses, which is not the order
-- a table scan returns them in (tested on a 69,000-row heap). So each key is followed by the table's creation-order column
-- (the identity Id, or MsmeId, which a sequence gives at registration): a legacy query without ORDER BY that uses one of
-- these indexes returns the rows of one unit / agency / assessor in the order they were created. A table scan's order is
-- not fixed either (updates and deletes move rows and new rows fill the gaps), so this is the steadiest order there is.
-- Nothing is made unique and no clustered index or primary key is added.
-- 2026-12-15 correction: the first version used single-column keys; an index of that name with other key or INCLUDE
-- columns is rebuilt here to the shape below (CREATE ... WITH DROP_EXISTING, one statement per index).
-- Size and time: each index holds the key (varchar(50) or int), the order column, a row locator and the INCLUDE columns,
-- about 60-100 bytes a row; on the zedv3 tables (data since 2026-11-06) each builds in well under a second. Not ONLINE:
-- SQL Server Express has no online index build, so each table is locked for the build (milliseconds at today's sizes).
-- Re-runnable: an index that already has this shape is skipped; a table or key column missing in a database is skipped.
SET NOCOUNT ON;
DECLARE @Ix TABLE (Seq int IDENTITY(1, 1) PRIMARY KEY, TableName sysname NOT NULL, IndexName sysname NOT NULL, KeyCol sysname NOT NULL, Inc nvarchar(400) NULL);
-- KeyCol is followed by the table's identity column (MsmeId for Msme, which has none) when the table has one.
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
    (N'Users',                      N'IX_Users_MobileNo',                   N'MobileNo', NULL),
    -- agency and assessor lists, state lists, Udyam and same-PAN checks
    (N'MsmeCertifications',   N'IX_MsmeCertifications_CertificationBodyUserId', N'CertificationBodyUserId', N'ZedId,Certification,CertificationStatus'),
    (N'MsmeCertifications',   N'IX_MsmeCertifications_DesktopAssessorId',       N'DesktopAssessorId',       N'ZedId,Certification,CertificationStatus'),
    (N'MsmeCertifications',   N'IX_MsmeCertifications_SiteAssessorId',          N'SiteAssessorId',          N'ZedId,Certification,CertificationStatus'),
    (N'Msme',                 N'IX_Msme_StateId',                               N'StateId',                 N'ZedId,DistrictId'),
    (N'MsmeBasicInformation', N'IX_MsmeBasicInformation_UdyogAadharNo',         N'UdyogAadharNo',           N'ZedId'),
    (N'MsmeBasicInformation', N'IX_MsmeBasicInformation_PanNo',                 N'PanNo',                   N'ZedId');

DECLARE @Seq int = 0, @T sysname, @N sysname, @K sysname, @Inc nvarchar(400), @Obj int, @Ord sysname, @IncSql nvarchar(800),
        @Want nvarchar(800), @Have nvarchar(800), @Sql nvarchar(max);
WHILE 1 = 1
BEGIN
    SELECT TOP (1) @Seq = Seq, @T = TableName, @N = IndexName, @K = KeyCol, @Inc = Inc FROM @Ix WHERE Seq > @Seq ORDER BY Seq;
    IF @@ROWCOUNT = 0 BREAK;
    SET @Obj = OBJECT_ID(N'dbo.' + QUOTENAME(@T), N'U');
    -- A missing table or key column, or a key column of MAX length (cannot be a key): skip rather than fail.
    IF @Obj IS NULL OR COL_LENGTH(N'dbo.' + @T, @K) IS NULL OR COL_LENGTH(N'dbo.' + @T, @K) = -1 CONTINUE;
    SET @Ord = (SELECT name FROM sys.identity_columns WHERE object_id = @Obj);
    IF @Ord IS NULL AND @T = N'Msme' AND COL_LENGTH(N'dbo.Msme', N'MsmeId') IS NOT NULL SET @Ord = N'MsmeId';
    IF @Ord = @K SET @Ord = NULL;
    SET @IncSql = (SELECT STRING_AGG(QUOTENAME(v), N', ') WITHIN GROUP (ORDER BY v)
                   FROM (SELECT DISTINCT LTRIM(RTRIM(value)) AS v FROM STRING_SPLIT(ISNULL(@Inc, N''), N',')) x
                   WHERE v <> N'' AND v NOT IN (@K, ISNULL(@Ord, N'')) AND COL_LENGTH(N'dbo.' + @T, v) IS NOT NULL);
    -- The shape as text: key columns in order | included columns by name.
    SET @Want = QUOTENAME(@K) + ISNULL(N', ' + QUOTENAME(@Ord), N'') + N'|' + ISNULL(@IncSql, N'');
    SET @Have = NULL;
    SELECT @Have = (SELECT STRING_AGG(QUOTENAME(c.name), N', ') WITHIN GROUP (ORDER BY ic.key_ordinal)
                    FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                    WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0)
                 + N'|' + ISNULL((SELECT STRING_AGG(QUOTENAME(c.name), N', ') WITHIN GROUP (ORDER BY c.name)
                    FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                    WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 1), N'')
    FROM sys.indexes i WHERE i.object_id = @Obj AND i.name = @N;
    IF @Have = @Want CONTINUE;
    SET @Sql = N'CREATE NONCLUSTERED INDEX ' + QUOTENAME(@N) + N' ON dbo.' + QUOTENAME(@T) + N' (' + QUOTENAME(@K) + ISNULL(N', ' + QUOTENAME(@Ord), N'') + N')'
             + ISNULL(N' INCLUDE (' + @IncSql + N')', N'')
             + CASE WHEN @Have IS NULL THEN N';' ELSE N' WITH (DROP_EXISTING = ON);' END;
    EXEC sys.sp_executesql @Sql;
    PRINT CASE WHEN @Have IS NULL THEN N'Created ' ELSE N'Rebuilt (new shape) ' END + @T + N'.' + @N
        + N' (' + QUOTENAME(@K) + ISNULL(N', ' + QUOTENAME(@Ord), N'') + N')' + ISNULL(N' INCLUDE (' + @IncSql + N')', N'');
END
GO
