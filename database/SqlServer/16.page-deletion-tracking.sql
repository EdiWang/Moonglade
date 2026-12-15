-- SQL Server: after script 15, before the Pages phase 2 release.
-- Stop application hosts and back up the database first. Historical values remain unknown.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.BlogAccount', N'U') IS NULL OR OBJECT_ID(N'dbo.BlogPage', N'U') IS NULL
        THROW 50160, 'Apply the Moonglade upgrades through script 15 first.', 1;

    IF COL_LENGTH(N'dbo.BlogPage', N'DeletedAtUtc') IS NULL
        ALTER TABLE dbo.BlogPage ADD DeletedAtUtc datetime2(7) NULL;
    IF COL_LENGTH(N'dbo.BlogPage', N'DeletedByAccountId') IS NULL
        ALTER TABLE dbo.BlogPage ADD DeletedByAccountId uniqueidentifier NULL;

    IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.BlogPage')
        AND is_nullable = 1 AND default_object_id = 0 AND is_computed = 0
        AND ((name = N'DeletedAtUtc' AND TYPE_NAME(user_type_id) = N'datetime2' AND scale = 7)
            OR (name = N'DeletedByAccountId' AND TYPE_NAME(user_type_id) = N'uniqueidentifier'))) <> 2
        THROW 50161, 'Incompatible page deletion tracking columns.', 1;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
