-- SQL Server 2022 ONLY. Run in a NEW, disposable database whose name begins
-- Bluegate_DefaultFixture_. No USE, DROP DATABASE, cleanup, or production data.
-- This is an engine experiment, not Bluegate-generated SQL or an apply plan.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() NOT LIKE N'Bluegate[_]DefaultFixture[_]%' OR
   CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) <> 16 OR
   SCHEMA_ID(N'bg_default_fixture') IS NOT NULL
    THROW 51000, 'Wrong database/version or fixture already exists', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    EXEC(N'CREATE SCHEMA [bg_default_fixture] AUTHORIZATION [dbo]');
    CREATE TABLE [bg_default_fixture].[items] (
        [id] int NOT NULL,
        [value] bigint NULL CONSTRAINT [DF_bg_default_items_value] DEFAULT (1)
    );
    CREATE TABLE [bg_default_fixture].[sentinel] ([value] int NOT NULL);
    INSERT INTO [bg_default_fixture].[items] ([id], [value]) VALUES (1, 123), (2, NULL);
    INSERT INTO [bg_default_fixture].[sentinel] ([value]) VALUES (77);
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
-- Capture this result outside the database as the reviewed pre-state.
SELECT DB_NAME() AS database_name, DB_ID() AS database_id,
       @@SERVERNAME AS server_name, SERVERPROPERTY('ServerName') AS instance_name,
       t.object_id AS table_id, t.create_date AS table_create_date,
       d.object_id AS default_id, d.create_date AS default_create_date,
       d.name AS default_name, d.definition, d.is_system_named,
       c.column_id, c.system_type_id, c.user_type_id, c.max_length,
       c.precision, c.scale, c.is_nullable
FROM sys.tables AS t
JOIN sys.schemas AS s ON s.schema_id=t.schema_id
JOIN sys.columns AS c ON c.object_id=t.object_id AND c.name=N'value'
JOIN sys.default_constraints AS d ON d.object_id=c.default_object_id
WHERE s.name=N'bg_default_fixture' AND t.name=N'items';
SELECT * FROM [bg_default_fixture].[items] ORDER BY [id];
SELECT * FROM [bg_default_fixture].[sentinel];
