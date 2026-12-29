-- EXPERIMENT ONLY: manually confirm the reviewed pre-state and dedicated
-- disposable database before setting the session-local opt-in below.
-- EXEC sys.sp_set_session_context @key=N'bluegate_default_fixture', @value=1;
-- Run in ONE session after fixture.sql. Always rolls back even on success.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() NOT LIKE N'Bluegate[_]DefaultFixture[_]%' OR
   CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) <> 16 OR
   TRY_CONVERT(int, SESSION_CONTEXT(N'bluegate_default_fixture')) <> 1 OR
   SESSION_CONTEXT(N'bluegate_default_fixture') IS NULL
    THROW 51001, 'Disposable database and explicit session opt-in required', 1;
DECLARE @table_id int=OBJECT_ID(N'[bg_default_fixture].[items]',N'U');
DECLARE @default_id int=OBJECT_ID(N'[bg_default_fixture].[DF_bg_default_items_value]',N'D');
IF @table_id IS NULL OR @default_id IS NULL
    THROW 51002, 'Fixture missing', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @probe int;
    SELECT TOP (1) @probe=[id] FROM [bg_default_fixture].[items] WITH (TABLOCKX,HOLDLOCK);
    IF OBJECT_ID(N'[bg_default_fixture].[items]',N'U')<>@table_id OR
       NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c
                   ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
                   WHERE d.object_id=@default_id AND d.parent_object_id=@table_id
                     AND d.name=N'DF_bg_default_items_value' AND d.is_system_named=0
                     AND d.definition=N'((1))' AND c.name=N'value'
                     AND c.system_type_id=127 AND c.user_type_id=127 AND c.is_nullable=1)
        THROW 51003, 'Fixture drifted before change', 1;
    ALTER TABLE [bg_default_fixture].[items] DROP CONSTRAINT [DF_bg_default_items_value];
    ALTER TABLE [bg_default_fixture].[items] ADD CONSTRAINT [DF_bg_default_items_value] DEFAULT (2) FOR [value];
    IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c
                   ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
                   WHERE d.parent_object_id=@table_id AND d.name=N'DF_bg_default_items_value'
                     AND d.is_system_named=0 AND d.definition=N'((2))' AND c.name=N'value')
        THROW 51004, 'Replacement postcondition failed', 1;
    IF (SELECT COUNT(*) FROM [bg_default_fixture].[items])<>2 OR
       NOT EXISTS (SELECT 1 FROM [bg_default_fixture].[items] WHERE [id]=1 AND [value]=123) OR
       NOT EXISTS (SELECT 1 FROM [bg_default_fixture].[items] WHERE [id]=2 AND [value] IS NULL) OR
       (SELECT COUNT(*) FROM [bg_default_fixture].[sentinel])<>1 OR
       NOT EXISTS (SELECT 1 FROM [bg_default_fixture].[sentinel] WHERE [value]=77)
        THROW 51005, 'Existing rows or sentinel changed', 1;
    INSERT INTO [bg_default_fixture].[items] ([id]) VALUES (3);
    IF NOT EXISTS (SELECT 1 FROM [bg_default_fixture].[items] WHERE [id]=3 AND [value]=2)
        THROW 51006, 'Future insert did not use new default', 1;
    SELECT @table_id AS table_id_before, @default_id AS default_id_before,
           OBJECT_ID(N'[bg_default_fixture].[DF_bg_default_items_value]',N'D') AS default_id_during;
    ROLLBACK TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
IF OBJECT_ID(N'[bg_default_fixture].[items]',N'U')<>@table_id OR
   OBJECT_ID(N'[bg_default_fixture].[DF_bg_default_items_value]',N'D')<>@default_id OR
   NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE object_id=@default_id AND definition=N'((1))') OR
   (SELECT COUNT(*) FROM [bg_default_fixture].[items])<>2 OR
   EXISTS (SELECT 1 FROM [bg_default_fixture].[items] WHERE [id]=3)
    THROW 51007, 'Rollback postcondition failed', 1;
SELECT N'rollback probe passed' AS result;
