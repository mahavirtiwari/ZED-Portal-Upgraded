-- 0280_case_tables_id_index.sql  (all three databases)
-- 2026-12-24 (full application run): two assessors who saved different cases at the same moment got "An error occurred"
-- (SQL error 1205, deadlock) after a wait of some seconds. The case tables are heaps, and the saves of the desktop, remote and
-- onsite assessment change one row by its Id (SP_ASSESSMENT_DA_UPDATE_*, SP_ASSESSMENT_RA_UPDATE_*, the edit lease), but 0176
-- gave these tables an index by ZedId only. Without an index on Id each save reads the whole table and waits for every row
-- another save holds, also of other cases; two saves that each hold a row wait for each other. This adds an index on Id, so a
-- save touches its own row only. Nothing is made unique; no clustered index or primary key is added; no data is changed.
-- Not ONLINE (SQL Server Express): each table is locked for the build, milliseconds at today's sizes.
-- Re-runnable: a table that already has an index starting with Id, and a table missing in a database, are skipped.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
DECLARE @T sysname, @Sql nvarchar(max);
DECLARE c CURSOR LOCAL STATIC FOR
    SELECT v.T FROM (VALUES (N'MsmeCertifications'), (N'MsmeSections'), (N'MsmeRequirements'), (N'MsmeOptions'), (N'MsmeEvidences'), (N'MsmeProducts')) v(T)
    WHERE OBJECT_ID(N'dbo.' + v.T, N'U') IS NOT NULL AND COL_LENGTH(N'dbo.' + v.T, N'Id') IS NOT NULL;
OPEN c;
FETCH NEXT FROM c INTO @T;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.index_columns ic
                   JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id AND i.is_disabled = 0 AND i.has_filter = 0
                   JOIN sys.columns k ON k.object_id = ic.object_id AND k.column_id = ic.column_id
                   WHERE ic.object_id = OBJECT_ID(N'dbo.' + @T, N'U') AND ic.key_ordinal = 1 AND k.name = N'Id')
    BEGIN
        SET @Sql = N'CREATE NONCLUSTERED INDEX ' + QUOTENAME(N'IX_' + @T + N'_Id') + N' ON dbo.' + QUOTENAME(@T) + N' (Id);';
        EXEC sys.sp_executesql @Sql;
        PRINT N'Created ' + @T + N'.IX_' + @T + N'_Id';
    END
    FETCH NEXT FROM c INTO @T;
END
CLOSE c;
DEALLOCATE c;
GO
