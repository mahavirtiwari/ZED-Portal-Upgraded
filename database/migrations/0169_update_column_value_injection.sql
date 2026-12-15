-- V4 0169 (2026-12-15, stored procedure review). Run on ZED_CONSULTANT only. Safe to re-run.
--
-- SP_CONSULTANCY_UPDATE_COLUMN_VALUE (legacy, milestone review page of the old consultancy site; V4 does not call it)
-- appended @Id (varchar) unquoted to its dynamic UPDATE: "... WHERE Id = <@Id>", so a caller could add statements of its
-- own (SQL injection, SECURITY-FINDINGS #86). This closes the injection only, with nothing else changed for a valid call:
--   * @Id must be a whole number (it is compared with the bigint Id column, as before); anything else is refused;
--   * the value and the id go to sp_executesql as parameters (no quoting inside the SQL text);
--   * the table and column must exist in dbo (they were already QUOTENAMEd).
-- Same parameters and the same result (the MsmeRequirementBullets row with that Id). The stricter, reviewed fix
-- (database\fixes\consultancy\06a: allow-listed cells, signed-in staff only) or the drop (06b) may still be applied later:
-- this migration changes the procedure only while it still has the injectable text, so it never undoes either of them.
-- Marker: the extended property V4_0169_UpdateColumnValue on dbo.MsmeRequirementBullets.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_CONSULTANT'
    THROW 50169, '0169 runs on ZED_CONSULTANT only.', 1;
GO
IF OBJECT_ID(N'dbo.SP_CONSULTANCY_UPDATE_COLUMN_VALUE', N'P') IS NULL
   OR OBJECT_DEFINITION(OBJECT_ID(N'dbo.SP_CONSULTANCY_UPDATE_COLUMN_VALUE')) NOT LIKE N'%WHERE Id = '', @Id)%'
BEGIN
    PRINT '0169: dbo.SP_CONSULTANCY_UPDATE_COLUMN_VALUE is missing or already fixed; nothing to change.';
    SET NOEXEC ON;
END
GO
CREATE OR ALTER PROC [dbo].[SP_CONSULTANCY_UPDATE_COLUMN_VALUE]
(
	@Id varchar(50) = NULL,
	@TableName varchar(200) = NULL,
	@ColumnName varchar(200) = NULL,
	@ColumnValue varchar(2000) = NULL,
	@UserId varchar(50) = NULL
)
AS
BEGIN
	-- V4_0169: @Id must be a number; the value and the id are passed as parameters (no SQL built from them).
	SET NOCOUNT ON;

	DECLARE @RowId bigint = TRY_CONVERT(bigint, LTRIM(RTRIM(@Id)));
	IF @RowId IS NULL
		THROW 50169, 'Invalid details.', 1;

	IF @ColumnName='Delete' AND @TableName='MsmeRequirementBullets'
	BEGIN
		update MsmeRequirementBullets set ZedId=CONCAT(ZedId,'DELETED'),RequirementId=CONCAT(RequirementId,'DELETED') where Id=@RowId
	END
	ELSE
	BEGIN
		IF OBJECT_ID(N'dbo.' + QUOTENAME(@TableName), N'U') IS NULL OR COL_LENGTH(N'dbo.' + QUOTENAME(@TableName), @ColumnName) IS NULL
			THROW 50169, 'This field cannot be edited.', 1;
		DECLARE @sql nvarchar(max) = CONCAT(N'UPDATE dbo.', QUOTENAME(@TableName), N' SET ', QUOTENAME(@ColumnName), N' = @Value WHERE Id = @RowId;');
		EXEC sys.sp_executesql @sql, N'@Value varchar(2000), @RowId bigint', @Value = @ColumnValue, @RowId = @RowId;
	END

	SELECT * FROM MsmeRequirementBullets WHERE Id = @RowId;
END
GO
SET NOEXEC OFF;
GO
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0
               AND major_id = OBJECT_ID(N'dbo.MsmeRequirementBullets') AND name = N'V4_0169_UpdateColumnValue')
    EXEC sys.sp_addextendedproperty @name = N'V4_0169_UpdateColumnValue', @value = N'injection fix checked',
         @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeRequirementBullets';
GO
