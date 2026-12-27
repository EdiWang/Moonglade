-- SQL Server: after script 18, before the LiteBus Outbox storage release.
-- Stop all hosts and back up the database. Keep the existing email queue intact.
-- Filtered indexes require these session settings, including under sqlcmd.
SET ANSI_NULLS, ANSI_PADDING, ANSI_WARNINGS, ARITHABORT, CONCAT_NULL_YIELDS_NULL, QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.BlogAccount', N'U') IS NULL OR OBJECT_ID(N'dbo.Post', N'U') IS NULL
        THROW 50190, 'Apply the Moonglade upgrades through script 18 first.', 1;

    IF OBJECT_ID(N'dbo.LitebusOutboxMessages', N'U') IS NULL
    BEGIN
        CREATE TABLE [dbo].[LitebusOutboxMessages] (
            [message_id] uniqueidentifier NOT NULL,
            [contract_name] nvarchar(max) NOT NULL,
            [contract_version] int NOT NULL,
            [payload] nvarchar(max) NOT NULL,
            [topic] nvarchar(450) NULL,
            [handler] nvarchar(max) NULL,
            [created_at] datetimeoffset NOT NULL,
            [visible_after] datetimeoffset NULL,
            [status] int NOT NULL,
            [attempt_count] int NOT NULL,
            [lease_owner] nvarchar(max) NULL,
            [lease_generation] bigint NOT NULL,
            [lease_expires_at] datetimeoffset NULL,
            [last_error] nvarchar(max) NULL,
            [correlation_id] nvarchar(max) NULL,
            [causation_id] nvarchar(max) NULL,
            [tenant_id] nvarchar(256) NULL,
            [idempotency_key] nvarchar(450) NULL,
            [trace_context] nvarchar(max) NULL,
            [published_at] datetimeoffset NULL,
            [last_attempted_at] datetimeoffset NULL,
            [first_failed_at] datetimeoffset NULL,
            [dead_lettered_at] datetimeoffset NULL,
            [last_lease_owner] nvarchar(max) NULL,
            [error_type] nvarchar(max) NULL,
            CONSTRAINT [PK_LitebusOutboxMessages] PRIMARY KEY ([message_id])
        );
    END;

    DECLARE @outbox int = OBJECT_ID(N'dbo.LitebusOutboxMessages', N'U');
    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes WHERE object_id = @outbox AND is_primary_key = 1
        AND INDEX_COL(N'dbo.LitebusOutboxMessages', index_id, 1) = N'message_id'
        AND INDEX_COL(N'dbo.LitebusOutboxMessages', index_id, 2) IS NULL
    ) OR (SELECT COUNT(*) FROM sys.columns WHERE object_id = @outbox
          AND name IN ('message_id', 'contract_name', 'contract_version', 'payload', 'topic', 'handler',
              'created_at', 'visible_after', 'status', 'attempt_count', 'lease_owner', 'lease_generation',
              'lease_expires_at', 'last_error', 'correlation_id', 'causation_id', 'tenant_id', 'idempotency_key',
              'trace_context', 'published_at', 'last_attempted_at', 'first_failed_at', 'dead_lettered_at',
              'last_lease_owner', 'error_type')) <> 25
        THROW 50191, 'Incompatible LiteBus Outbox table. Check the schema before retrying.', 1;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @outbox AND name = N'IX_LiteBus_Outbox_CreatedAt')
        CREATE INDEX [IX_LiteBus_Outbox_CreatedAt] ON [dbo].[LitebusOutboxMessages] ([created_at]);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @outbox AND name = N'IX_LitebusOutboxMessages_status_visible_after_lease_expires_at_created_at')
        CREATE INDEX [IX_LitebusOutboxMessages_status_visible_after_lease_expires_at_created_at] ON [dbo].[LitebusOutboxMessages] ([status], [visible_after], [lease_expires_at], [created_at]);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @outbox AND name = N'IX_LitebusOutboxMessages_tenant_id_idempotency_key')
        CREATE UNIQUE INDEX [IX_LitebusOutboxMessages_tenant_id_idempotency_key] ON [dbo].[LitebusOutboxMessages] ([tenant_id], [idempotency_key]) WHERE idempotency_key IS NOT NULL;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @outbox AND name = N'IX_LitebusOutboxMessages_topic')
        CREATE INDEX [IX_LitebusOutboxMessages_topic] ON [dbo].[LitebusOutboxMessages] ([topic]) WHERE topic IS NOT NULL;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
