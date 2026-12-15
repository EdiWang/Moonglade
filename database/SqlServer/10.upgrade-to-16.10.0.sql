-- SQL Server: upgrade the standard legacy or 16.9.0 schema to 16.10.0 (former steps 1-10).
-- Stop all hosts, back up and rehearse on a restored copy. See database/README.md.
-- Run outside any transaction with sqlcmd -b with maintenance rights.
-- Each step commits separately. Legacy activity history and local credentials are discarded.
-- Skip this file once upgraded to 16.10.0 or later.

IF @@TRANCOUNT <> 0
    THROW 51000, 'Run the upgrade outside an existing transaction.', 1;
GO

-- Step 1. Category integer identity
-- SQL Server: upgrade the GUID-based Category schema to integer identity IDs.
-- Prerequisites: dbo.Category and dbo.PostCategory with their original primary
-- keys, a Category foreign key, and a single-column CategoryId index.
-- Category content and article GUIDs are preserved; old category GUIDs are not.

SET XACT_ABORT ON;
SET NOCOUNT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @Category int = OBJECT_ID(N'dbo.Category', N'U');
    DECLARE @PostCategory int = OBJECT_ID(N'dbo.PostCategory', N'U');
    IF @Category IS NULL OR @PostCategory IS NULL
        THROW 51000, 'Category migration requires dbo.Category and dbo.PostCategory.', 1;

    DECLARE @RowCount bigint;
    SELECT @RowCount = COUNT_BIG(*) FROM dbo.Category WITH (TABLOCKX, HOLDLOCK);
    SELECT @RowCount = COUNT_BIG(*) FROM dbo.PostCategory WITH (TABLOCKX, HOLDLOCK);

    DECLARE @Id int = COLUMNPROPERTY(@Category, N'Id', 'ColumnId');
    DECLARE @CategoryId int = COLUMNPROPERTY(@PostCategory, N'CategoryId', 'ColumnId');
    DECLARE @PostId int = COLUMNPROPERTY(@PostCategory, N'PostId', 'ColumnId');
    DECLARE @IdType sysname = (
        SELECT TYPE_NAME(system_type_id) FROM sys.columns WHERE object_id = @Category AND column_id = @Id);
    DECLARE @CategoryIdType sysname = (
        SELECT TYPE_NAME(system_type_id) FROM sys.columns WHERE object_id = @PostCategory AND column_id = @CategoryId);
    IF @PostId IS NULL OR NOT EXISTS (
        SELECT 1 FROM sys.columns WHERE object_id = @PostCategory AND column_id = @PostId
            AND system_type_id = TYPE_ID(N'uniqueidentifier'))
        THROW 51000, 'Category migration requires GUID article IDs in dbo.PostCategory.PostId.', 1;

    IF @IdType = N'int' AND @CategoryIdType = N'int'
    BEGIN
        IF NOT EXISTS (
            SELECT 1 FROM sys.identity_columns
            WHERE object_id = @Category AND column_id = @Id
                AND CONVERT(bigint, seed_value) = 100 AND CONVERT(bigint, increment_value) = 1)
            OR EXISTS (
                SELECT 1 FROM sys.columns
                WHERE (object_id = @Category AND column_id = @Id
                    OR object_id = @PostCategory AND column_id = @CategoryId) AND is_nullable = 1)
            THROW 51000, 'Integer category columns exist but do not match the required identity schema.', 1;

        -- Do not reseed: subsequent inserts, deletions, and administrator edits
        -- must remain untouched when the script is run again.
        COMMIT TRANSACTION;
        RETURN;
    END;

    IF @IdType IS NULL OR @CategoryIdType IS NULL OR @PostId IS NULL
        OR @IdType <> N'uniqueidentifier' OR @CategoryIdType <> N'uniqueidentifier'
        THROW 51000, 'Category migration requires GUID columns, or an already upgraded integer identity schema.', 1;
    IF COL_LENGTH(N'dbo.Category', N'IdInt') IS NOT NULL
        OR COL_LENGTH(N'dbo.PostCategory', N'CategoryIdInt') IS NOT NULL
        THROW 51000, 'Temporary migration columns already exist. Restore or inspect the schema before retrying.', 1;

    DECLARE @CategoryPk sysname, @CategoryPkIndex int, @CategoryPkType nvarchar(60);
    DECLARE @PostCategoryPk sysname, @PostCategoryPkIndex int, @PostCategoryPkType nvarchar(60);
    SELECT @CategoryPk = k.name, @CategoryPkIndex = k.unique_index_id, @CategoryPkType = i.type_desc
    FROM sys.key_constraints k
    JOIN sys.indexes i ON i.object_id = k.parent_object_id AND i.index_id = k.unique_index_id
    WHERE k.parent_object_id = @Category AND k.type = 'PK';
    SELECT @PostCategoryPk = k.name, @PostCategoryPkIndex = k.unique_index_id, @PostCategoryPkType = i.type_desc
    FROM sys.key_constraints k
    JOIN sys.indexes i ON i.object_id = k.parent_object_id AND i.index_id = k.unique_index_id
    WHERE k.parent_object_id = @PostCategory AND k.type = 'PK';

    IF @CategoryPk IS NULL OR @PostCategoryPk IS NULL
        OR (SELECT COUNT(*) FROM sys.index_columns
            WHERE object_id = @Category AND index_id = @CategoryPkIndex AND key_ordinal > 0) <> 1
        OR NOT EXISTS (SELECT 1 FROM sys.index_columns
            WHERE object_id = @Category AND index_id = @CategoryPkIndex AND column_id = @Id AND key_ordinal = 1)
        OR (SELECT COUNT(*) FROM sys.index_columns
            WHERE object_id = @PostCategory AND index_id = @PostCategoryPkIndex AND key_ordinal > 0) <> 2
        OR NOT EXISTS (SELECT 1 FROM sys.index_columns
            WHERE object_id = @PostCategory AND index_id = @PostCategoryPkIndex AND column_id = @PostId AND key_ordinal = 1)
        OR NOT EXISTS (SELECT 1 FROM sys.index_columns
            WHERE object_id = @PostCategory AND index_id = @PostCategoryPkIndex AND column_id = @CategoryId AND key_ordinal = 2)
        THROW 51000, 'Unexpected category primary keys. Adapt the migration to this schema before execution.', 1;

    DECLARE @ForeignKey sysname, @DeleteAction nvarchar(60), @UpdateAction nvarchar(60);
    SELECT @ForeignKey = f.name,
        @DeleteAction = REPLACE(f.delete_referential_action_desc, '_', ' '),
        @UpdateAction = REPLACE(f.update_referential_action_desc, '_', ' ')
    FROM sys.foreign_keys f
    JOIN sys.foreign_key_columns c ON c.constraint_object_id = f.object_id
    WHERE f.parent_object_id = @PostCategory AND f.referenced_object_id = @Category
        AND c.parent_column_id = @CategoryId AND c.referenced_column_id = @Id
        AND (SELECT COUNT(*) FROM sys.foreign_key_columns WHERE constraint_object_id = f.object_id) = 1;
    IF @ForeignKey IS NULL
        OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE referenced_object_id = @Category) <> 1
        THROW 51000, 'Unexpected category foreign keys. Adapt the migration to this schema before execution.', 1;

    DECLARE @CategoryIndex sysname, @CategoryIndexId int, @IndexDescending bit;
    SELECT @CategoryIndex = i.name, @CategoryIndexId = i.index_id, @IndexDescending = c.is_descending_key
    FROM sys.indexes i
    JOIN sys.index_columns c ON c.object_id = i.object_id AND c.index_id = i.index_id
    WHERE i.object_id = @PostCategory AND c.column_id = @CategoryId
        AND i.type = 2 AND i.is_unique = 0 AND i.has_filter = 0
        AND (SELECT COUNT(*) FROM sys.index_columns
            WHERE object_id = i.object_id AND index_id = i.index_id) = 1;
    IF @CategoryIndex IS NULL
        OR EXISTS (
            SELECT 1 FROM sys.index_columns
            WHERE object_id = @Category AND column_id = @Id AND index_id <> @CategoryPkIndex
                OR object_id = @PostCategory AND column_id = @CategoryId
                    AND index_id NOT IN (@PostCategoryPkIndex, @CategoryIndexId))
        OR EXISTS (
            SELECT 1 FROM sys.check_constraints
            WHERE parent_object_id IN (@Category, @PostCategory))
        THROW 51000, 'Unexpected category indexes or check constraints. Adapt the migration before execution.', 1;

    DECLARE @Sql nvarchar(max) = N'
        ALTER TABLE dbo.Category ADD IdInt int IDENTITY(100, 1) NOT NULL;
        ALTER TABLE dbo.PostCategory ADD CategoryIdInt int NULL;';
    EXEC sys.sp_executesql @Sql;

    EXEC sys.sp_executesql N'
        UPDATE pc SET CategoryIdInt = c.IdInt
        FROM dbo.PostCategory pc JOIN dbo.Category c ON c.Id = pc.CategoryId;
        IF EXISTS (SELECT 1 FROM dbo.PostCategory WHERE CategoryIdInt IS NULL)
            THROW 51000, ''Unmapped article category. Repair orphaned associations before migration.'', 1;';

    SET @Sql = N'ALTER TABLE dbo.PostCategory DROP CONSTRAINT ' + QUOTENAME(@ForeignKey) + N';
        ALTER TABLE dbo.PostCategory DROP CONSTRAINT ' + QUOTENAME(@PostCategoryPk) + N';
        ALTER TABLE dbo.Category DROP CONSTRAINT ' + QUOTENAME(@CategoryPk) + N';
        DROP INDEX ' + QUOTENAME(@CategoryIndex) + N' ON dbo.PostCategory;';
    EXEC sys.sp_executesql @Sql;

    DECLARE @Default sysname;
    SELECT @Default = name FROM sys.default_constraints
        WHERE parent_object_id = @Category AND parent_column_id = @Id;
    IF @Default IS NOT NULL
    BEGIN
        SET @Sql = N'ALTER TABLE dbo.Category DROP CONSTRAINT ' + QUOTENAME(@Default) + N';';
        EXEC sys.sp_executesql @Sql;
    END;
    SET @Default = NULL;
    SELECT @Default = name FROM sys.default_constraints
        WHERE parent_object_id = @PostCategory AND parent_column_id = @CategoryId;
    IF @Default IS NOT NULL
    BEGIN
        SET @Sql = N'ALTER TABLE dbo.PostCategory DROP CONSTRAINT ' + QUOTENAME(@Default) + N';';
        EXEC sys.sp_executesql @Sql;
    END;

    EXEC sys.sp_executesql N'
        ALTER TABLE dbo.PostCategory DROP COLUMN CategoryId;
        ALTER TABLE dbo.Category DROP COLUMN Id;
        ALTER TABLE dbo.PostCategory ALTER COLUMN CategoryIdInt int NOT NULL;';
    EXEC sys.sp_rename N'dbo.Category.IdInt', N'Id', N'COLUMN';
    EXEC sys.sp_rename N'dbo.PostCategory.CategoryIdInt', N'CategoryId', N'COLUMN';

    SET @Sql = N'ALTER TABLE dbo.Category ADD CONSTRAINT ' + QUOTENAME(@CategoryPk)
        + N' PRIMARY KEY ' + @CategoryPkType + N' (Id);
        ALTER TABLE dbo.PostCategory ADD CONSTRAINT ' + QUOTENAME(@PostCategoryPk)
        + N' PRIMARY KEY ' + @PostCategoryPkType + N' (PostId, CategoryId);
        CREATE INDEX ' + QUOTENAME(@CategoryIndex) + N' ON dbo.PostCategory (CategoryId '
        + CASE WHEN @IndexDescending = 1 THEN N'DESC' ELSE N'ASC' END + N');
        ALTER TABLE dbo.PostCategory WITH CHECK ADD CONSTRAINT ' + QUOTENAME(@ForeignKey)
        + N' FOREIGN KEY (CategoryId) REFERENCES dbo.Category (Id) ON DELETE ' + @DeleteAction
        + N' ON UPDATE ' + @UpdateAction + N';';
    EXEC sys.sp_executesql @Sql;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

-- Step 2. Snake case names
-- SQL Server retains PascalCase table and column names.

-- Step 3. Activity log events
-- SQL Server: replace legacy activity history with stable activity event keys.
-- Prerequisite: category integer IDs; dbo.ActivityLog must have the complete
-- standard legacy or new shape. SQL Server retains PascalCase names.
-- Only the recognized legacy cutover deletes activity history. Other tables,
-- the existing table/primary key/identity generator, and new history are retained.

SET XACT_ABORT ON;
SET NOCOUNT ON;
SET LOCK_TIMEOUT 10000;

IF @@TRANCOUNT <> 0
    THROW 51000, 'Run the activity upgrade standalone, outside an existing transaction.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @Activity int = OBJECT_ID(N'dbo.ActivityLog', N'U');
    IF @Activity IS NULL
        THROW 51000, 'Activity upgrade requires dbo.ActivityLog. No history was deleted.', 1;
    IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
        THROW 51000, 'Activity upgrade requires database VIEW DEFINITION to inspect all dependencies. No history was deleted.', 1;

    DECLARE @RowCount bigint;
    EXEC sys.sp_executesql
        N'SELECT @RowCount = COUNT_BIG(*) FROM dbo.ActivityLog WITH (TABLOCKX, HOLDLOCK);',
        N'@RowCount bigint OUTPUT', @RowCount OUTPUT;
    IF OBJECT_ID(N'dbo.ActivityLog', N'U') <> @Activity
        THROW 51000, 'Activity table identity changed while acquiring the lock. No history was deleted.', 1;

    IF NOT EXISTS (
        SELECT 1 FROM sys.tables WHERE object_id = @Activity
            AND name COLLATE Latin1_General_100_BIN2 = N'ActivityLog'
            AND SCHEMA_NAME(schema_id) COLLATE Latin1_General_100_BIN2 = N'dbo'
            AND temporal_type = 0 AND is_memory_optimized = 0 AND is_filetable = 0
            AND is_tracked_by_cdc = 0 AND is_replicated = 0 AND is_merge_published = 0
            AND is_sync_tran_subscribed = 0)
        THROW 51000, 'Unexpected activity table naming, temporal, memory, CDC, or replication configuration. No history was deleted.', 1;

    DECLARE @Expected TABLE (
        Shape varchar(6) NOT NULL,
        ColumnName sysname NOT NULL,
        TypeId int NOT NULL,
        MaxLength smallint NOT NULL,
        Scale tinyint NOT NULL,
        IsNullable bit NOT NULL
    );
    -- sys.columns reports nvarchar limits in bytes, not characters.
    INSERT INTO @Expected (Shape, ColumnName, TypeId, MaxLength, Scale, IsNullable)
    VALUES
        ('legacy', N'Id', TYPE_ID(N'bigint'), 8, 0, 0),
        ('legacy', N'EventId', TYPE_ID(N'int'), 4, 0, 0),
        ('legacy', N'EventTimeUtc', TYPE_ID(N'datetime2'), 8, 7, 1),
        ('legacy', N'ActorId', TYPE_ID(N'nvarchar'), 200, 0, 1),
        ('legacy', N'Operation', TYPE_ID(N'nvarchar'), 200, 0, 1),
        ('legacy', N'TargetName', TYPE_ID(N'nvarchar'), 400, 0, 1),
        ('legacy', N'MetaData', TYPE_ID(N'nvarchar'), -1, 0, 1),
        ('legacy', N'IpAddress', TYPE_ID(N'nvarchar'), 100, 0, 1),
        ('legacy', N'UserAgent', TYPE_ID(N'nvarchar'), 1024, 0, 1),
        ('new', N'Id', TYPE_ID(N'bigint'), 8, 0, 0),
        ('new', N'EventKey', TYPE_ID(N'nvarchar'), 200, 0, 0),
        ('new', N'EventTimeUtc', TYPE_ID(N'datetime2'), 8, 7, 0),
        ('new', N'ActorKind', TYPE_ID(N'int'), 4, 0, 0),
        ('new', N'ActorDisplayName', TYPE_ID(N'nvarchar'), 200, 0, 1),
        ('new', N'TargetId', TYPE_ID(N'nvarchar'), 200, 0, 1),
        ('new', N'TargetDisplayName', TYPE_ID(N'nvarchar'), 400, 0, 1),
        ('new', N'IpAddress', TYPE_ID(N'nvarchar'), 100, 0, 1),
        ('new', N'UserAgent', TYPE_ID(N'nvarchar'), 1024, 0, 1),
        ('new', N'Details', TYPE_ID(N'nvarchar'), -1, 0, 1);

    DECLARE @ColumnCount int = (SELECT COUNT(*) FROM sys.columns WHERE object_id = @Activity);
    DECLARE @LegacyShape bit = 0, @NewShape bit = 0;
    IF @ColumnCount = 9 AND NOT EXISTS (
        SELECT 1 FROM @Expected e
        LEFT JOIN sys.columns c ON c.object_id = @Activity
            AND c.name COLLATE Latin1_General_100_BIN2 = e.ColumnName COLLATE Latin1_General_100_BIN2
        WHERE e.Shape = 'legacy' AND (c.column_id IS NULL OR c.system_type_id <> e.TypeId
            OR c.user_type_id <> e.TypeId OR c.max_length <> e.MaxLength
            OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable))
        SET @LegacyShape = 1;
    IF @ColumnCount = 10 AND NOT EXISTS (
        SELECT 1 FROM @Expected e
        LEFT JOIN sys.columns c ON c.object_id = @Activity
            AND c.name COLLATE Latin1_General_100_BIN2 = e.ColumnName COLLATE Latin1_General_100_BIN2
        WHERE e.Shape = 'new' AND (c.column_id IS NULL OR c.system_type_id <> e.TypeId
            OR c.user_type_id <> e.TypeId OR c.max_length <> e.MaxLength
            OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable))
        SET @NewShape = 1;
    IF @LegacyShape = 0 AND @NewShape = 0
        THROW 51000, 'Unrecognized activity column names, types, lengths, or nullability (expected all 9 legacy or all 10 new columns). No history was deleted.', 1;

    DECLARE @Id int = COLUMNPROPERTY(@Activity, N'Id', 'ColumnId');
    IF NOT EXISTS (
        SELECT 1 FROM sys.identity_columns
        WHERE object_id = @Activity AND column_id = @Id
            AND system_type_id = TYPE_ID(N'bigint') AND is_nullable = 0)
        OR EXISTS (
            SELECT 1 FROM sys.columns WHERE object_id = @Activity
                AND (is_computed = 1 OR default_object_id <> 0 OR rule_object_id <> 0
                    OR is_sparse = 1 OR is_column_set = 1 OR is_filestream = 1
                    OR is_rowguidcol = 1 OR generated_always_type <> 0 OR is_hidden = 1
                    OR encryption_type IS NOT NULL OR (column_id <> @Id AND is_identity = 1)))
        OR EXISTS (SELECT 1 FROM sys.masked_columns WHERE object_id = @Activity AND is_masked = 1)
        THROW 51000, 'Unexpected activity identity, generated column, default, rule, or special column configuration. No history was deleted.', 1;

    DECLARE @PrimaryKey int, @PrimaryKeyIndex int;
    SELECT @PrimaryKey = object_id, @PrimaryKeyIndex = unique_index_id
    FROM sys.key_constraints WHERE parent_object_id = @Activity AND type = 'PK';
    IF @PrimaryKey IS NULL
        OR NOT EXISTS (
            SELECT 1 FROM sys.indexes
            WHERE object_id = @Activity AND index_id = @PrimaryKeyIndex
                AND type IN (1, 2) AND is_primary_key = 1 AND is_unique = 1
                AND is_disabled = 0 AND is_hypothetical = 0 AND has_filter = 0)
        OR (SELECT COUNT(*) FROM sys.index_columns
            WHERE object_id = @Activity AND index_id = @PrimaryKeyIndex) <> 1
        OR NOT EXISTS (
            SELECT 1 FROM sys.index_columns
            WHERE object_id = @Activity AND index_id = @PrimaryKeyIndex
                AND column_id = @Id AND key_ordinal = 1 AND is_included_column = 0)
        OR EXISTS (
            SELECT 1 FROM sys.indexes
            WHERE object_id = @Activity AND index_id > 0 AND index_id <> @PrimaryKeyIndex)
        OR EXISTS (
            SELECT 1 FROM sys.foreign_keys
            WHERE parent_object_id = @Activity OR referenced_object_id = @Activity)
        OR EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = @Activity)
        OR EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = @Activity)
        THROW 51000, 'Unexpected activity primary key, foreign key, index, or constraint. No history was deleted.', 1;

    IF EXISTS (SELECT 1 FROM sys.triggers WHERE parent_id = @Activity)
        OR EXISTS (SELECT 1 FROM sys.triggers WHERE parent_class = 0 AND is_disabled = 0)
        OR EXISTS (SELECT 1 FROM sys.security_predicates WHERE target_object_id = @Activity)
        OR EXISTS (SELECT 1 FROM sys.change_tracking_tables WHERE object_id = @Activity)
        OR EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = @Activity)
        OR EXISTS (
            SELECT 1 FROM sys.stats
            WHERE object_id = @Activity AND user_created = 1 AND stats_id <> @PrimaryKeyIndex)
        OR EXISTS (
            SELECT 1 FROM sys.sql_expression_dependencies
            WHERE referencing_id = @Activity OR referenced_id = @Activity
                OR (referenced_entity_name COLLATE Latin1_General_100_BIN2 = N'ActivityLog'
                    AND referenced_schema_name COLLATE Latin1_General_100_BIN2 = N'dbo'
                    AND referenced_server_name IS NULL
                    AND (referenced_database_name IS NULL OR referenced_database_name = DB_NAME())))
        OR EXISTS (
            SELECT 1 FROM sys.synonyms
            WHERE PARSENAME(base_object_name, 1) COLLATE Latin1_General_100_BIN2 = N'ActivityLog'
                AND PARSENAME(base_object_name, 2) COLLATE Latin1_General_100_BIN2 = N'dbo'
                AND PARSENAME(base_object_name, 4) IS NULL
                AND (PARSENAME(base_object_name, 3) IS NULL OR PARSENAME(base_object_name, 3) = DB_NAME()))
        THROW 51000, 'Unexpected activity dependency, trigger, policy, tracking, synonym, manual statistics, or database DDL trigger. Have a DBA inspect the schema. No history was deleted.', 1;

    IF @NewShape = 1
    BEGIN
        -- Do not delete rows or reseed the identity, including after later writes.
        COMMIT TRANSACTION;
        RETURN;
    END;

    -- Keep shape-dependent DDL in a separate batch so it also compiles on reruns.
    EXEC sys.sp_executesql N'
        DELETE FROM dbo.ActivityLog;
        ALTER TABLE dbo.ActivityLog DROP COLUMN EventId, ActorId, Operation, TargetName, MetaData;
        ALTER TABLE dbo.ActivityLog ALTER COLUMN EventTimeUtc datetime2(7) NOT NULL;
        ALTER TABLE dbo.ActivityLog ADD
            EventKey nvarchar(100) NOT NULL,
            ActorKind int NOT NULL,
            ActorDisplayName nvarchar(100) NULL,
            TargetId nvarchar(100) NULL,
            TargetDisplayName nvarchar(200) NULL,
            Details nvarchar(max) NULL;';

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

-- Reset the session timeout even when step 3 returned early.
SET LOCK_TIMEOUT -1;

-- Step 4. SEO settings
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.BlogConfiguration WITH (UPDLOCK, HOLDLOCK) WHERE CfgKey = N'SEOSettings')
BEGIN
    DECLARE @general nvarchar(max) = (SELECT CfgValue FROM dbo.BlogConfiguration WHERE CfgKey = N'GeneralSettings');
    DECLARE @advanced nvarchar(max) = (SELECT CfgValue FROM dbo.BlogConfiguration WHERE CfgKey = N'AdvancedSettings');

    IF ISJSON(@general, OBJECT) = 0 OR ISJSON(@advanced, OBJECT) = 0
        THROW 50000, 'GeneralSettings and AdvancedSettings must contain valid JSON objects before the SEO upgrade.', 1;

    DECLARE @settings TABLE (FieldName nvarchar(64), JsonValue nvarchar(max), JsonType int);

    WITH fields AS (
        SELECT GroupName, FieldName FROM (VALUES
            (N'GeneralSettings', N'canonicalPrefix'),
            (N'GeneralSettings', N'metaKeyword'),
            (N'GeneralSettings', N'useDublinCoreMetaData'),
            (N'GeneralSettings', N'dcLicenseUrl'),
            (N'AdvancedSettings', N'enableSiteMap'),
            (N'AdvancedSettings', N'enableJsonLdBlogPosting')
        ) AS field_map(GroupName, FieldName)
    ), legacy_values AS (
        SELECT N'GeneralSettings' AS GroupName, [key], [value], [type] FROM OPENJSON(@general)
        UNION ALL
        SELECT N'AdvancedSettings', [key], [value], [type] FROM OPENJSON(@advanced)
    )
    INSERT INTO @settings (FieldName, JsonValue, JsonType)
    SELECT fields.FieldName, legacy_values.[value], legacy_values.[type]
    FROM fields JOIN legacy_values ON legacy_values.GroupName = fields.GroupName
        AND LOWER(legacy_values.[key] COLLATE Latin1_General_100_BIN2) = LOWER(fields.FieldName COLLATE Latin1_General_100_BIN2)
        AND DATALENGTH(legacy_values.[key]) = DATALENGTH(fields.FieldName);

    IF EXISTS (SELECT 1 FROM @settings GROUP BY FieldName HAVING COUNT(*) > 1)
        THROW 50001, 'Resolve duplicate SEO fields in GeneralSettings or AdvancedSettings before running this upgrade.', 1;

    DECLARE @seo nvarchar(max);
    SELECT @seo = N'{' + COALESCE(STRING_AGG(N'"' + FieldName + N'":' +
        CASE JsonType
            WHEN 0 THEN N'null'
            WHEN 1 THEN N'"' + STRING_ESCAPE(JsonValue, 'json') + N'"'
            ELSE JsonValue
        END, N','), N'') + N'}'
    FROM @settings;

    INSERT INTO dbo.BlogConfiguration (CfgKey, CfgValue, LastModifiedTimeUtc)
    VALUES (N'SEOSettings', @seo, SYSUTCDATETIME());
END;

COMMIT TRANSACTION;
GO

-- Step 5. SEO robots.txt
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @seo nvarchar(max) = (SELECT CfgValue FROM dbo.BlogConfiguration WITH (UPDLOCK, HOLDLOCK) WHERE CfgKey = N'SEOSettings');

IF ISNULL(ISJSON(@seo, OBJECT), 0) = 0
    THROW 50000, 'A valid SEOSettings row is required. Run step 4 first if the row is missing.', 1;

IF NOT EXISTS (
    SELECT 1 FROM OPENJSON(@seo)
    WHERE LOWER([key] COLLATE Latin1_General_100_BIN2) = N'robotstxtcontent'
      AND DATALENGTH([key]) = DATALENGTH(N'robotsTxtContent')
)
BEGIN
    DECLARE @advanced nvarchar(max) = (SELECT CfgValue FROM dbo.BlogConfiguration WITH (HOLDLOCK) WHERE CfgKey = N'AdvancedSettings');

    IF ISJSON(@advanced, OBJECT) = 0
        THROW 50001, 'AdvancedSettings must contain a valid JSON object before the robots.txt upgrade.', 1;

    DECLARE @legacy TABLE (Content nvarchar(max), JsonType int);
    INSERT INTO @legacy (Content, JsonType)
    SELECT [value], [type] FROM OPENJSON(@advanced)
    WHERE LOWER([key] COLLATE Latin1_General_100_BIN2) = N'robotstxtcontent'
      AND DATALENGTH([key]) = DATALENGTH(N'robotsTxtContent');

    IF (SELECT COUNT(*) FROM @legacy) > 1
       OR EXISTS (SELECT 1 FROM @legacy WHERE JsonType NOT IN (0, 1) OR DATALENGTH(Content) > 2048)
        THROW 50002, 'Resolve the invalid or duplicate robotsTxtContent in AdvancedSettings before running this upgrade.', 1;

    IF EXISTS (SELECT 1 FROM @legacy)
    BEGIN
        DECLARE @robots nvarchar(max) = (SELECT Content FROM @legacy);
        SET @seo = JSON_MODIFY(@seo, '$.robotsTxtContent', COALESCE(@robots, N''));
        IF @robots IS NULL
            SET @seo = JSON_MODIFY(@seo, 'strict $.robotsTxtContent', NULL);

        UPDATE dbo.BlogConfiguration
        SET CfgValue = @seo, LastModifiedTimeUtc = SYSUTCDATETIME()
        WHERE CfgKey = N'SEOSettings';
    END;
END;

COMMIT TRANSACTION;
GO

-- Step 6. Owner account
-- Preparatory account storage, before the account/setup runtime cutover.
-- Requires the existing dbo Moonglade schema with integer category IDs.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.BlogConfiguration', N'U') IS NULL
    THROW 50000, 'The existing Moonglade schema is required before adding owner account storage.', 1;

IF OBJECT_ID(N'dbo.OwnerAccount', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OwnerAccount (
        Id uniqueidentifier NOT NULL,
        Slot int NOT NULL,
        Email nvarchar(254) NOT NULL,
        NormalizedEmail nvarchar(254) NOT NULL,
        Revision uniqueidentifier NOT NULL,
        LocalInitializedUtc datetime2(7) NULL,
        PasswordHash nvarchar(256) NULL,
        PasswordSalt nvarchar(128) NULL,
        TotpSecret nvarchar(128) NULL,
        CONSTRAINT PK_OwnerAccount PRIMARY KEY (Id),
        CONSTRAINT CK_OwnerAccount_Slot CHECK (Slot = 1),
        CONSTRAINT CK_OwnerAccount_LocalCredentials CHECK (
            (LocalInitializedUtc IS NULL AND PasswordHash IS NULL AND PasswordSalt IS NULL AND TotpSecret IS NULL)
            OR (LocalInitializedUtc IS NOT NULL AND PasswordHash IS NOT NULL AND PasswordHash <> ''
                AND PasswordSalt IS NOT NULL AND PasswordSalt <> '' AND (TotpSecret IS NULL OR TotpSecret <> '')))
    );
    CREATE UNIQUE INDEX IX_OwnerAccount_Slot ON dbo.OwnerAccount (Slot);
    CREATE UNIQUE INDEX IX_OwnerAccount_NormalizedEmail ON dbo.OwnerAccount (NormalizedEmail);
END;

IF (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = N'dbo' AND TABLE_NAME = N'OwnerAccount') <> 9
    OR EXISTS (
        SELECT 1 FROM (VALUES
            (N'Id', N'uniqueidentifier', N'NO', NULL),
            (N'Slot', N'int', N'NO', NULL),
            (N'Email', N'nvarchar', N'NO', 254),
            (N'NormalizedEmail', N'nvarchar', N'NO', 254),
            (N'Revision', N'uniqueidentifier', N'NO', NULL),
            (N'LocalInitializedUtc', N'datetime2', N'YES', NULL),
            (N'PasswordHash', N'nvarchar', N'YES', 256),
            (N'PasswordSalt', N'nvarchar', N'YES', 128),
            (N'TotpSecret', N'nvarchar', N'YES', 128)
        ) expected(Name, Type, Nullable, Length)
        LEFT JOIN INFORMATION_SCHEMA.COLUMNS actual
            ON actual.TABLE_SCHEMA = N'dbo' AND actual.TABLE_NAME = N'OwnerAccount'
            AND actual.COLUMN_NAME = expected.Name
        WHERE actual.COLUMN_NAME IS NULL OR actual.DATA_TYPE <> expected.Type
            OR actual.IS_NULLABLE <> expected.Nullable
            OR ISNULL(actual.CHARACTER_MAXIMUM_LENGTH, -1) <> ISNULL(expected.Length, -1)
            OR (expected.Name = N'LocalInitializedUtc' AND actual.DATETIME_PRECISION <> 7)
    )
    OR NOT EXISTS (SELECT 1 FROM sys.key_constraints
        WHERE parent_object_id = OBJECT_ID(N'dbo.OwnerAccount') AND name = N'PK_OwnerAccount' AND type = 'PK')
    OR (SELECT COUNT(*) FROM sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N'dbo.OwnerAccount') AND is_disabled = 0 AND is_not_trusted = 0
        AND name IN (N'CK_OwnerAccount_Slot', N'CK_OwnerAccount_LocalCredentials')) <> 2
    OR (SELECT COUNT(*) FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.OwnerAccount') AND is_unique = 1 AND is_disabled = 0 AND has_filter = 0
        AND name IN (N'IX_OwnerAccount_Slot', N'IX_OwnerAccount_NormalizedEmail')) <> 2
    THROW 50001, 'Owner account storage has an unsupported or incomplete schema. No existing data was changed.', 1;

COMMIT TRANSACTION;
GO

-- Step 7. Owner account cutover
-- Account/email cutover for the release introducing first-run owner setup.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.OwnerAccount', N'U') IS NULL OR OBJECT_ID(N'dbo.BlogConfiguration', N'U') IS NULL
    THROW 50000, 'Run step 6 against the standard Moonglade schema before the account cutover.', 1;

DECLARE @hasOwner bit = CASE WHEN EXISTS (
    SELECT 1 FROM dbo.OwnerAccount WITH (UPDLOCK, HOLDLOCK)) THEN 1 ELSE 0 END;
DECLARE @general nvarchar(max) = (
    SELECT CfgValue FROM dbo.BlogConfiguration WITH (UPDLOCK, HOLDLOCK)
    WHERE CfgKey COLLATE Latin1_General_100_BIN2 = N'GeneralSettings'
        AND DATALENGTH(CfgKey) = DATALENGTH(N'GeneralSettings'));
DECLARE @first int = PATINDEX(N'%[^ ' + NCHAR(9) + NCHAR(10) + NCHAR(13) + N']%',
    @general COLLATE Latin1_General_100_BIN2);
IF ISNULL(ISJSON(@general), 0) = 0 OR SUBSTRING(@general, @first, 1) <> N'{'
    THROW 50001, 'A GeneralSettings JSON object is required before the owner account cutover.', 1;

DECLARE @addresses TABLE (FieldName nvarchar(4000), Address nvarchar(max), JsonType int);
INSERT INTO @addresses (FieldName, Address, JsonType)
SELECT [key], [value], [type] FROM OPENJSON(@general)
WHERE LOWER([key] COLLATE Latin1_General_100_BIN2) = N'owneremail'
    AND DATALENGTH([key]) = DATALENGTH(N'ownerEmail');
IF (SELECT COUNT(*) FROM @addresses) > 1
    THROW 50002, 'Resolve duplicate OwnerEmail fields before the owner account cutover.', 1;

IF @hasOwner = 0 AND EXISTS (SELECT 1 FROM @addresses)
BEGIN
    DECLARE @email nvarchar(max) = (SELECT TRIM(Address) FROM @addresses);
    IF (SELECT JsonType FROM @addresses) <> 1 OR @email IS NULL OR @email = N''
        OR CHARINDEX(NCHAR(13), @email) > 0 OR CHARINDEX(NCHAR(10), @email) > 0
        OR CHARINDEX(N'@', @email) <= 1 OR CHARINDEX(N'@', @email) >= LEN(@email)
        OR CHARINDEX(N'@', @email, CHARINDEX(N'@', @email) + 1) > 0
        OR DATALENGTH(@email) > 508 OR DATALENGTH(UPPER(@email COLLATE Latin1_General_100_BIN2)) > 508
        THROW 50003, 'Resolve the invalid public OwnerEmail before the account cutover. No credentials were changed.', 1;

    INSERT INTO dbo.OwnerAccount
        (Id, Slot, Email, NormalizedEmail, Revision, LocalInitializedUtc, PasswordHash, PasswordSalt, TotpSecret)
    VALUES
        (NEWID(), 1, @email, UPPER(@email COLLATE Latin1_General_100_BIN2), NEWID(), NULL, NULL, NULL, NULL);
END;

IF EXISTS (SELECT 1 FROM @addresses)
BEGIN
    DECLARE @field nvarchar(4000) = (SELECT FieldName FROM @addresses);
    DECLARE @path nvarchar(4000) = N'$."' + @field + N'"';
    -- Removing only the selected member retains unrelated JSON values and row timestamps.
    SET @general = JSON_MODIFY(@general, @path, NULL);
    UPDATE dbo.BlogConfiguration SET CfgValue = @general
    WHERE CfgKey COLLATE Latin1_General_100_BIN2 = N'GeneralSettings'
        AND DATALENGTH(CfgKey) = DATALENGTH(N'GeneralSettings');
END;

DELETE FROM dbo.BlogConfiguration
WHERE CfgKey COLLATE Latin1_General_100_BIN2 = N'LocalAccountSettings'
    AND DATALENGTH(CfgKey) = DATALENGTH(N'LocalAccountSettings');
COMMIT TRANSACTION;
GO

-- Step 8. Owner avatar
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.OwnerAvatar', N'U') IS NULL
BEGIN
    DECLARE @legacyId uniqueidentifier = '0922e4dc-b47b-44e2-a493-05d4e624381c';
    DECLARE @general nvarchar(max) = (
        SELECT CfgValue FROM dbo.BlogConfiguration
        WHERE CfgKey COLLATE Latin1_General_100_BIN2 = N'GeneralSettings'
            AND DATALENGTH(CfgKey) = DATALENGTH(N'GeneralSettings'));
    DECLARE @first int = PATINDEX(N'%[^ ' + NCHAR(9) + NCHAR(10) + NCHAR(13) + N']%', COALESCE(@general, N''));
    IF @general IS NOT NULL AND (ISJSON(@general) <> 1 OR SUBSTRING(@general, @first, 1) <> N'{')
        THROW 50000, 'GeneralSettings must be a JSON object before the owner avatar cutover.', 1;

    DECLARE @preference TABLE (FieldName nvarchar(4000), Enabled nvarchar(max), JsonType int);
    INSERT INTO @preference
    SELECT [key], [value], [type] FROM OPENJSON(@general)
    WHERE LOWER([key] COLLATE Latin1_General_100_BIN2) = N'usegravatarasprofilepicture'
        AND DATALENGTH([key]) = DATALENGTH(N'usegravatarasprofilepicture');
    IF (SELECT COUNT(*) FROM @preference) > 1 OR EXISTS (SELECT 1 FROM @preference WHERE JsonType <> 3)
        THROW 50001, 'Resolve the invalid Gravatar preference before the owner avatar cutover.', 1;

    CREATE TABLE dbo.OwnerAvatar (
        Id int NOT NULL CONSTRAINT PK_OwnerAvatar PRIMARY KEY,
        UseGravatar bit NOT NULL,
        ImageBase64 nvarchar(max) NULL,
        CONSTRAINT CK_OwnerAvatar_Slot CHECK (Id = 1)
    );

    DECLARE @image nvarchar(max) = (SELECT Base64Data FROM dbo.BlogAsset WHERE Id = @legacyId);
    DECLARE @enabled bit = CASE WHEN EXISTS (SELECT 1 FROM @preference WHERE Enabled = N'true') THEN 1 ELSE 0 END;
    IF @enabled = 1 OR @image IS NOT NULL
        INSERT INTO dbo.OwnerAvatar (Id, UseGravatar, ImageBase64) VALUES (1, @enabled, @image);

    DECLARE @field nvarchar(4000) = (SELECT FieldName FROM @preference);
    IF @field IS NOT NULL
        SET @general = JSON_MODIFY(@general, N'$."' + @field + N'"', NULL);

    SET @field = (
        SELECT TOP (1) [key] FROM OPENJSON(@general)
        WHERE LOWER([key] COLLATE Latin1_General_100_BIN2) = N'avatarurl'
            AND DATALENGTH([key]) = DATALENGTH(N'avatarurl'));
    WHILE @field IS NOT NULL
    BEGIN
        SET @general = JSON_MODIFY(@general, N'$."' + @field + N'"', NULL);
        SET @field = (
            SELECT TOP (1) [key] FROM OPENJSON(@general)
            WHERE LOWER([key] COLLATE Latin1_General_100_BIN2) = N'avatarurl'
                AND DATALENGTH([key]) = DATALENGTH(N'avatarurl'));
    END;

    UPDATE dbo.BlogConfiguration SET CfgValue = @general
    WHERE CfgKey COLLATE Latin1_General_100_BIN2 = N'GeneralSettings'
        AND DATALENGTH(CfgKey) = DATALENGTH(N'GeneralSettings')
        AND DATALENGTH(CfgValue) <> DATALENGTH(@general);

    DELETE FROM dbo.BlogAsset WHERE Id = @legacyId;
END;

COMMIT TRANSACTION;
GO

-- Step 9. Owner presentation
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.OwnerAvatar', N'U') IS NULL
    THROW 50000, 'Run step 8 before the owner profile cutover.', 1;

IF COL_LENGTH(N'dbo.OwnerAvatar', N'Name') IS NULL OR COL_LENGTH(N'dbo.OwnerAvatar', N'Description') IS NULL
BEGIN
    DECLARE @general nvarchar(max) = (
        SELECT CfgValue FROM dbo.BlogConfiguration WITH (UPDLOCK, HOLDLOCK)
        WHERE CfgKey COLLATE Latin1_General_100_BIN2 = N'GeneralSettings'
          AND DATALENGTH(CfgKey) = DATALENGTH(N'GeneralSettings'));
    DECLARE @whitespace nvarchar(8) = N' ' + NCHAR(9) + NCHAR(10) + NCHAR(13);
    DECLARE @first int = PATINDEX(N'%[^' + @whitespace + N']%', COALESCE(@general, N''));
    IF @general IS NOT NULL AND (ISJSON(@general) <> 1 OR SUBSTRING(@general, @first, 1) <> N'{')
        THROW 50001, 'GeneralSettings must contain a JSON object before the owner profile cutover.', 1;

    DECLARE @profile TABLE (FieldName nvarchar(4000), FieldKey nvarchar(16), FieldValue nvarchar(max), FieldType int);
    INSERT INTO @profile
    SELECT [key], LOWER([key] COLLATE Latin1_General_100_BIN2), [value], [type] FROM OPENJSON(@general)
    WHERE (LOWER([key] COLLATE Latin1_General_100_BIN2) = N'ownername' AND DATALENGTH([key]) = 18)
       OR (LOWER([key] COLLATE Latin1_General_100_BIN2) = N'description' AND DATALENGTH([key]) = 22);

    IF EXISTS (SELECT 1 FROM @profile GROUP BY FieldKey HAVING COUNT(*) > 1)
       OR EXISTS (SELECT 1 FROM @profile WHERE FieldType <> 1 OR TRIM(@whitespace FROM FieldValue) = N''
                  OR DATALENGTH(FieldValue) > CASE WHEN FieldKey = N'ownername' THEN 64 ELSE 512 END)
        THROW 50002, 'Resolve invalid or duplicate owner name and description fields before the cutover.', 1;

    ALTER TABLE dbo.OwnerAvatar ADD Name nvarchar(32) NULL, Description nvarchar(256) NULL;

    IF EXISTS (SELECT 1 FROM @profile)
    BEGIN
        DECLARE @name nvarchar(32) = (SELECT FieldValue FROM @profile WHERE FieldKey = N'ownername');
        DECLARE @description nvarchar(256) = (SELECT FieldValue FROM @profile WHERE FieldKey = N'description');
        EXEC sys.sp_executesql N'
            UPDATE dbo.OwnerAvatar WITH (UPDLOCK, HOLDLOCK)
            SET Name = @name, Description = @description WHERE Id = 1;
            IF @@ROWCOUNT = 0
                INSERT INTO dbo.OwnerAvatar (Id, UseGravatar, Name, Description) VALUES (1, 0, @name, @description);',
            N'@name nvarchar(32), @description nvarchar(256)', @name, @description;

        DECLARE @nameKey nvarchar(16) = (SELECT FieldName FROM @profile WHERE FieldKey = N'ownername');
        DECLARE @descriptionKey nvarchar(16) = (SELECT FieldName FROM @profile WHERE FieldKey = N'description');
        IF @nameKey IS NOT NULL SET @general = JSON_MODIFY(@general, N'$."' + @nameKey + N'"', NULL);
        IF @descriptionKey IS NOT NULL SET @general = JSON_MODIFY(@general, N'$."' + @descriptionKey + N'"', NULL);
        UPDATE dbo.BlogConfiguration SET CfgValue = @general
        WHERE CfgKey COLLATE Latin1_General_100_BIN2 = N'GeneralSettings'
          AND DATALENGTH(CfgKey) = DATALENGTH(N'GeneralSettings');
    END;
END;

COMMIT TRANSACTION;
GO

-- Step 10. Owner OIDC
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.OwnerOidc', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OwnerOidc (
        Id int NOT NULL CONSTRAINT PK_OwnerOidc PRIMARY KEY,
        OwnerId uniqueidentifier NOT NULL CONSTRAINT FK_OwnerOidc_OwnerAccount_OwnerId
            REFERENCES dbo.OwnerAccount (Id) ON DELETE CASCADE,
        Revision uniqueidentifier NOT NULL,
        Enabled bit NOT NULL,
        DisplayName nvarchar(100) NOT NULL,
        Authority nvarchar(500) NOT NULL,
        ClientId nvarchar(500) NOT NULL,
        ProtectedSecret nvarchar(max) NOT NULL,
        Issuer nvarchar(500) NULL,
        Subject nvarchar(255) NULL,
        AccountLabel nvarchar(255) NULL,
        SessionRevision uniqueidentifier NULL,
        CONSTRAINT CK_OwnerOidc_Slot CHECK (Id = 1)
    );
    CREATE UNIQUE INDEX IX_OwnerOidc_OwnerId ON dbo.OwnerOidc (OwnerId);
END;

IF OBJECT_ID(N'dbo.DataProtectionKeys', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DataProtectionKeys (
        Id int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DataProtectionKeys PRIMARY KEY,
        FriendlyName nvarchar(max) NULL,
        Xml nvarchar(max) NULL
    );
END;

COMMIT TRANSACTION;
GO
