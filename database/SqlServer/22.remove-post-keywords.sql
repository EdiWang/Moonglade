-- SQL Server, after script 21 and before the release without post keywords.
-- Stop all hosts and back up first. This permanently discards post search aliases.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
ALTER TABLE dbo.Post DROP COLUMN IF EXISTS Keywords;
COMMIT TRANSACTION;
