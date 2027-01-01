-- Diagnostic only; execute only in a separately authorized synthetic lab.
-- This is not a completeness, permissions, writer or owner qualification.
SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) AS server_name,
       DB_NAME() AS database_name, DB_ID() AS database_id,
       CONVERT(nvarchar(128),CONNECTIONPROPERTY('local_net_address')) AS address,
       CONVERT(int,CONNECTIONPROPERTY('local_tcp_port')) AS port;
SELECT s.name,s.schema_id,p.name AS owner_name,CONVERT(varchar(170),p.sid,2) AS owner_sid
FROM sys.schemas s LEFT JOIN sys.database_principals p ON p.principal_id=s.principal_id
WHERE s.name=N'bg_compose';
SELECT o.name,o.type,o.object_id,o.parent_object_id
FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id
WHERE s.name=N'bg_compose' ORDER BY o.object_id;
SELECT t.name AS table_name,t.object_id,c.name AS column_name,c.column_id,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.is_nullable
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
WHERE s.name=N'bg_compose' ORDER BY t.object_id,c.column_id;
SELECT t.name AS table_name,t.object_id,i.name AS index_name,i.index_id,i.type,i.is_unique,i.is_primary_key,i.is_unique_constraint
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.indexes i ON i.object_id=t.object_id
WHERE s.name=N'bg_compose' AND i.index_id>0 ORDER BY t.object_id,i.index_id;
SELECT f.name,f.object_id,f.parent_object_id,f.referenced_object_id,f.key_index_id,f.is_disabled,f.is_not_trusted,
       f.delete_referential_action,f.update_referential_action,fc.constraint_column_id,fc.parent_column_id,fc.referenced_column_id
FROM sys.foreign_keys f JOIN sys.schemas s ON s.schema_id=f.schema_id JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=f.object_id
WHERE s.name=N'bg_compose' ORDER BY f.object_id,fc.constraint_column_id;
