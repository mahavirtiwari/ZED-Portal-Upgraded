-- 0177_index_maintenance_procedure.sql  (all three databases)
-- 2026-12-15 (index review): SQL Server Express has no SQL Agent, so nothing kept indexes and statistics in shape. This adds
-- dbo.SP_V4_INDEX_MAINTENANCE, which Zed.Jobs runs every Sunday at 05:00 (Jobs:IndexMaintenance, docs/JOBS.md) in each
-- database. One run:
--   1. heaps (tables without a clustered index) of @MinPages pages or more whose forwarded rows are @HeapForwardedPercent %
--      of their rows or more: ALTER TABLE ... REBUILD (this rebuilds the table's other indexes too);
--   2. on the other tables, indexes of @MinPages pages or more: REBUILD from @RebuildAbove % fragmentation, REORGANIZE from
--      @ReorganizeAbove % (REBUILD when page locks are off, which REORGANIZE needs);
--   3. statistics with changes since their last update: UPDATE STATISTICS (default sampling).
-- Each table is looked at, and each action run, waiting at most 30 s for a lock; then it is skipped and reported as failed,
-- so the job never holds up the portal for long; no new action starts after @MaxMinutes. Not ONLINE: SQL Server Express has no online rebuild, so a table is locked
-- while its index is rebuilt (seconds at today's sizes; Sunday 05:00 is the quietest hour). The result set lists every
-- action with its outcome; when any failed, the procedure ends with error 50177 naming the first failure, which Zed.Jobs
-- records in dbo.V4JobRuns. @DryRun = 1 lists the actions without running them.
-- EXECUTE AS OWNER: the job's login (zed_v4_jobs) may only execute procedures; the rebuilds need the owner's rights. This
-- needs a database owner that is a valid login (warned below otherwise; fix with ALTER AUTHORIZATION ON DATABASE).
-- Re-runnable: CREATE OR ALTER.
SET NOCOUNT ON;
IF SUSER_SNAME((SELECT owner_sid FROM sys.databases WHERE database_id = DB_ID())) IS NULL
    PRINT N'WARNING: the owner of ' + DB_NAME() + N' is not a valid login, so SP_V4_INDEX_MAINTENANCE (EXECUTE AS OWNER) '
        + N'will fail. Fix: ALTER AUTHORIZATION ON DATABASE::' + QUOTENAME(DB_NAME()) + N' TO <a sysadmin login>;';
GO
-- Filtered indexes and indexed computed columns can only be rebuilt with these options on; the first two are kept with
-- the procedure when it is created, the others are set inside it.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO
CREATE OR ALTER PROCEDURE dbo.SP_V4_INDEX_MAINTENANCE
    @DryRun bit = 0,
    @MinPages int = 1000,
    @ReorganizeAbove decimal(5, 2) = 5,
    @RebuildAbove decimal(5, 2) = 30,
    @HeapForwardedPercent decimal(5, 2) = 10,
    @MaxMinutes int = 60
WITH EXECUTE AS OWNER
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT OFF;
    SET ANSI_WARNINGS ON; SET ANSI_PADDING ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET NUMERIC_ROUNDABORT OFF;
    SET LOCK_TIMEOUT 30000;
    DECLARE @Start datetime2(0) = SYSDATETIME();
    DECLARE @Work TABLE (Seq int IDENTITY(1, 1) PRIMARY KEY, Kind varchar(20) NOT NULL, ObjectId int NOT NULL, TableName nvarchar(300) NOT NULL,
                         ItemName sysname NULL, Detail nvarchar(200) NULL, Sql nvarchar(max) NOT NULL, Outcome nvarchar(400) NULL);

    -- Steps 1 and 2 look at each table of @MinPages pages or more on its own (sizes from sys.dm_db_partition_stats, which
    -- takes no locks), so a table that stays locked is listed as a failed check and the others are still looked at.
    DECLARE @Tables TABLE (ObjectId int PRIMARY KEY, TableName nvarchar(300) NOT NULL, HeapPages bigint NOT NULL, IndexPages bigint NOT NULL);
    INSERT @Tables (ObjectId, TableName, HeapPages, IndexPages)
    SELECT o.object_id, QUOTENAME(s.name) + N'.' + QUOTENAME(o.name),
           SUM(CASE WHEN ps.index_id = 0 THEN ps.in_row_data_page_count ELSE 0 END),
           MAX(CASE WHEN ps.index_id > 0 THEN ps.in_row_data_page_count ELSE 0 END)
    FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
    JOIN sys.dm_db_partition_stats ps ON ps.object_id = o.object_id
    WHERE o.type = 'U' AND o.is_ms_shipped = 0
    GROUP BY o.object_id, s.name, o.name
    HAVING SUM(CASE WHEN ps.index_id = 0 THEN ps.in_row_data_page_count ELSE 0 END) >= @MinPages
        OR MAX(CASE WHEN ps.index_id > 0 THEN ps.in_row_data_page_count ELSE 0 END) >= @MinPages;
    DECLARE @Obj int = 0, @Tbl nvarchar(300), @HeapPages bigint, @IndexPages bigint, @Fwd bigint, @Rows bigint;
    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @Obj = ObjectId, @Tbl = TableName, @HeapPages = HeapPages, @IndexPages = IndexPages
        FROM @Tables WHERE ObjectId > @Obj ORDER BY ObjectId;
        IF @@ROWCOUNT = 0 BREAK;
        BEGIN TRY
            -- 1. A heap with many forwarded rows (SAMPLED: LIMITED does not count them) is rebuilt whole, which rebuilds
            --    its other indexes too.
            SELECT @Fwd = NULL, @Rows = NULL;
            IF @HeapPages >= @MinPages
                SELECT @Fwd = SUM(forwarded_record_count), @Rows = SUM(record_count)
                FROM sys.dm_db_index_physical_stats(DB_ID(), @Obj, 0, NULL, 'SAMPLED') WHERE index_level = 0;
            IF @Rows > 0 AND @Fwd * 100.0 / @Rows >= @HeapForwardedPercent
                INSERT @Work (Kind, ObjectId, TableName, ItemName, Detail, Sql)
                VALUES ('REBUILD TABLE', @Obj, @Tbl, NULL,
                        CONCAT(CAST(@Fwd * 100.0 / @Rows AS decimal(5, 1)), N'% forwarded rows, ', @HeapPages, N' pages'),
                        N'ALTER TABLE ' + @Tbl + N' REBUILD;');
            -- 2. Otherwise its fragmented indexes (LIMITED read).
            ELSE IF @IndexPages >= @MinPages
                INSERT @Work (Kind, ObjectId, TableName, ItemName, Detail, Sql)
                SELECT CASE WHEN f.Frag >= @RebuildAbove OR i.allow_page_locks = 0 THEN 'REBUILD' ELSE 'REORGANIZE' END,
                       @Obj, @Tbl, i.name,
                       CONCAT(CAST(f.Frag AS decimal(5, 1)), N'% fragmented, ', f.Pages, N' pages'),
                       N'ALTER INDEX ' + QUOTENAME(i.name) + N' ON ' + @Tbl
                         + CASE WHEN f.Frag >= @RebuildAbove OR i.allow_page_locks = 0 THEN N' REBUILD;' ELSE N' REORGANIZE;' END
                FROM (SELECT index_id, MAX(avg_fragmentation_in_percent) AS Frag, SUM(page_count) AS Pages
                      FROM sys.dm_db_index_physical_stats(DB_ID(), @Obj, NULL, NULL, 'LIMITED')
                      WHERE index_id > 0 AND alloc_unit_type_desc = N'IN_ROW_DATA' AND index_level = 0
                      GROUP BY index_id) f
                JOIN sys.indexes i ON i.object_id = @Obj AND i.index_id = f.index_id
                WHERE i.type IN (1, 2) AND i.is_disabled = 0 AND i.is_hypothetical = 0
                  AND f.Pages >= @MinPages AND f.Frag >= @ReorganizeAbove
                ORDER BY f.Pages DESC;
        END TRY
        BEGIN CATCH
            INSERT @Work (Kind, ObjectId, TableName, ItemName, Detail, Sql, Outcome)
            VALUES ('CHECK', @Obj, @Tbl, NULL, N'fragmentation / forwarded rows not read', N'', LEFT(N'failed: ' + ERROR_MESSAGE(), 400));
        END CATCH
    END

    -- Steps 1 and 2 run now; step 3 is listed afterwards, so the statistics a rebuild refreshed are not updated twice.
    DECLARE @Seq int = 0, @Sql nvarchar(max), @Failed int = 0, @FirstFailure nvarchar(400), @Phase int = 1;
    WHILE @Phase <= 2
    BEGIN
        IF @Phase = 2
        BEGIN
            -- 3. Statistics changed since their last update.
            INSERT @Work (Kind, ObjectId, TableName, ItemName, Detail, Sql)
            SELECT 'STATISTICS', o.object_id, QUOTENAME(s.name) + N'.' + QUOTENAME(o.name), st.name,
                   CONCAT(sp.modification_counter, N' changes, ', sp.rows, N' rows'),
                   N'UPDATE STATISTICS ' + QUOTENAME(s.name) + N'.' + QUOTENAME(o.name) + N' ' + QUOTENAME(st.name) + N';'
            FROM sys.stats st
            JOIN sys.objects o ON o.object_id = st.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            CROSS APPLY sys.dm_db_stats_properties(st.object_id, st.stats_id) sp
            WHERE o.type = 'U' AND o.is_ms_shipped = 0 AND sp.modification_counter > 0
            ORDER BY o.name, st.name;
        END
        WHILE 1 = 1
        BEGIN
            SELECT TOP (1) @Seq = Seq, @Sql = Sql FROM @Work WHERE Seq > @Seq ORDER BY Seq;
            IF @@ROWCOUNT = 0 BREAK;
            IF EXISTS (SELECT 1 FROM @Work WHERE Seq = @Seq AND Kind = 'CHECK')
            BEGIN
                SET @Failed += 1;
                IF @FirstFailure IS NULL
                    SET @FirstFailure = (SELECT LEFT(N'CHECK ' + TableName + N': ' + SUBSTRING(Outcome, 9, 400), 400) FROM @Work WHERE Seq = @Seq);
                CONTINUE;
            END
            IF @DryRun = 1
            BEGIN
                UPDATE @Work SET Outcome = N'dry run: not run' WHERE Seq = @Seq;
                CONTINUE;
            END
            IF DATEDIFF(MINUTE, @Start, SYSDATETIME()) >= @MaxMinutes
            BEGIN
                UPDATE @Work SET Outcome = CONCAT(N'not started: the ', @MaxMinutes, N'-minute limit was reached') WHERE Seq = @Seq;
                CONTINUE;
            END
            BEGIN TRY
                EXEC sys.sp_executesql @Sql;
                UPDATE @Work SET Outcome = N'done' WHERE Seq = @Seq;
            END TRY
            BEGIN CATCH
                IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
                SET @Failed += 1;
                UPDATE @Work SET Outcome = LEFT(N'failed: ' + ERROR_MESSAGE(), 400) WHERE Seq = @Seq;
                IF @FirstFailure IS NULL
                    SET @FirstFailure = LEFT((SELECT Kind + N' ' + TableName + ISNULL(N'.' + ItemName, N'') FROM @Work WHERE Seq = @Seq)
                                             + N': ' + ERROR_MESSAGE(), 400);
            END CATCH
        END
        SET @Phase += 1;
    END

    SELECT Seq, Kind, TableName, ItemName, Detail, Outcome FROM @Work ORDER BY Seq;
    IF @Failed > 0
    BEGIN
        DECLARE @Msg nvarchar(2048) = CONCAT(DB_NAME(), N': ', @Failed, N' of ', (SELECT COUNT(*) FROM @Work),
                                             N' maintenance actions failed; first: ', @FirstFailure);
        THROW 50177, @Msg, 1;
    END
END
GO
