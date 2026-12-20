-- SQL Server: after script 20, before starting Moonglade with LiteBus 8.3.
-- Stop all hosts and workers and back up the database first.
SET ANSI_NULLS, ANSI_PADDING, ANSI_WARNINGS, ARITHABORT, CONCAT_NULL_YIELDS_NULL, QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @outbox int = OBJECT_ID(N'dbo.LitebusOutboxMessages', N'U');
    IF (SELECT COUNT(*) FROM sys.columns
        WHERE object_id = @outbox AND user_type_id = TYPE_ID(N'nvarchar') AND is_nullable = 1
          AND ((name = N'tenant_id' AND max_length IN (512, 900))
            OR (name = N'idempotency_key' AND max_length = 900))) <> 2
        THROW 50210, 'Unexpected LiteBus Outbox key columns. Check scripts 19 and 20.', 1;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = @outbox AND name = N'IX_LitebusOutboxMessages_tenant_id_idempotency_key'
          AND is_unique = 1 AND is_disabled = 0 AND filter_definition = N'([idempotency_key] IS NOT NULL)'
          AND INDEX_COL(N'dbo.LitebusOutboxMessages', index_id, 1) = N'tenant_id'
          AND INDEX_COL(N'dbo.LitebusOutboxMessages', index_id, 2) = N'idempotency_key'
          AND INDEX_COL(N'dbo.LitebusOutboxMessages', index_id, 3) IS NULL)
        THROW 50211, 'Missing or unexpected LiteBus Outbox unique index. Inspect the schema before retrying.', 1;

    IF COL_LENGTH(N'dbo.LitebusOutboxMessages', N'tenant_id') = 900
    BEGIN
        IF EXISTS (SELECT 1 FROM dbo.LitebusOutboxMessages WITH (TABLOCKX, HOLDLOCK)
                   WHERE DATALENGTH(tenant_id) > 512)
            THROW 50212, 'Outbox tenant_id exceeds nvarchar(256). Review affected messages before retrying.', 1;

        DROP INDEX [IX_LitebusOutboxMessages_tenant_id_idempotency_key] ON dbo.LitebusOutboxMessages;
        ALTER TABLE dbo.LitebusOutboxMessages ALTER COLUMN tenant_id nvarchar(256) NULL;
        CREATE UNIQUE INDEX [IX_LitebusOutboxMessages_tenant_id_idempotency_key]
            ON dbo.LitebusOutboxMessages (tenant_id, idempotency_key) WHERE idempotency_key IS NOT NULL;
    END;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
