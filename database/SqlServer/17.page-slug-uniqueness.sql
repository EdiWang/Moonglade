-- SQL Server: after script 16, before the release enforcing unique page slugs.
-- Stop application hosts and back up the database first.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF COL_LENGTH(N'dbo.BlogPage', N'Slug') IS NULL
        OR COL_LENGTH(N'dbo.BlogPage', N'DeletedAtUtc') IS NULL
        OR COL_LENGTH(N'dbo.BlogPage', N'DeletedByAccountId') IS NULL
        THROW 50170, 'Apply the Moonglade upgrades through script 16 first.', 1;

    IF EXISTS (SELECT 1 FROM dbo.BlogPage WITH (TABLOCK, HOLDLOCK)
        WHERE Slug COLLATE Latin1_General_100_BIN2 NOT LIKE N'[a-z0-9]%'
           OR Slug COLLATE Latin1_General_100_BIN2 LIKE N'%[^a-z0-9-]%')
        THROW 50171, 'Review noncanonical page slugs before upgrading. No URLs were changed.', 1;
    IF EXISTS (SELECT 1 FROM dbo.BlogPage WHERE Slug IS NOT NULL GROUP BY Slug HAVING COUNT(*) > 1)
        THROW 50172, 'Resolve duplicate page slugs, including recycled pages, before upgrading.', 1;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.BlogPage') AND name = N'UX_BlogPage_Slug')
        CREATE UNIQUE INDEX UX_BlogPage_Slug ON dbo.BlogPage (Slug) WHERE Slug IS NOT NULL;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes i
        JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = OBJECT_ID(N'dbo.BlogPage') AND i.name = N'UX_BlogPage_Slug'
          AND i.is_unique = 1 AND i.is_disabled = 0 AND i.ignore_dup_key = 0
          AND i.filter_definition = N'([Slug] IS NOT NULL)'
          AND ic.key_ordinal = 1 AND COL_NAME(i.object_id, ic.column_id) = N'Slug'
          AND NOT EXISTS (SELECT 1 FROM sys.index_columns k
              WHERE k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal > 1)
    )
        THROW 50173, 'Incompatible UX_BlogPage_Slug index.', 1;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
