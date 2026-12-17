-- SQL Server: after script 19, before the release without the legacy email queue.
-- Stop all hosts and back up the database. No messages are migrated.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.LitebusOutboxMessages', N'U') IS NULL
        THROW 50200, 'Apply Moonglade script 19 before removing the legacy email queue.', 1;

    IF OBJECT_ID(N'dbo.EmailOutboxMessage', N'U') IS NOT NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM dbo.EmailOutboxMessage WITH (TABLOCKX, HOLDLOCK))
            THROW 50201, 'The legacy email queue is not empty. Review its messages before retrying.', 1;

        DROP TABLE dbo.EmailOutboxMessage;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
