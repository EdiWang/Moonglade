-- SQL Server: upgrade the script 13 schema to the post deletion tracking release.
-- Stop application hosts and back up the database first. Historical values remain unknown.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.BlogAccount', N'U') IS NULL OR OBJECT_ID(N'dbo.Post', N'U') IS NULL
        THROW 50140, 'Apply the Moonglade upgrades through script 13 first.', 1;

    IF COL_LENGTH(N'dbo.Post', N'DeletedAtUtc') IS NULL
        ALTER TABLE dbo.Post ADD DeletedAtUtc datetime2(7) NULL;
    IF COL_LENGTH(N'dbo.Post', N'DeletedByAccountId') IS NULL
        ALTER TABLE dbo.Post ADD DeletedByAccountId uniqueidentifier NULL;

    IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Post')
        AND is_nullable = 1 AND default_object_id = 0 AND is_computed = 0
        AND ((name = N'DeletedAtUtc' AND TYPE_NAME(user_type_id) = N'datetime2' AND scale = 7)
            OR (name = N'DeletedByAccountId' AND TYPE_NAME(user_type_id) = N'uniqueidentifier'))) <> 2
        THROW 50141, 'Incompatible post deletion tracking columns.', 1;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
