-- SQL Server, after script 22 and before Moonglade 17.0.
-- Stop all hosts and back up first. New abstracts may intentionally use this suffix.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (
    SELECT 1 FROM sys.fn_listextendedproperty(
        N'Moonglade:23', N'SCHEMA', N'dbo', N'TABLE', N'Post', N'COLUMN', N'ContentAbstract')
)
BEGIN
    UPDATE dbo.Post
    SET ContentAbstract = LEFT(ContentAbstract, LEN(ContentAbstract) - 2)
    WHERE RIGHT(ContentAbstract, 2) COLLATE Latin1_General_100_BIN2 = NCHAR(160) + NCHAR(8230);

    EXEC sys.sp_addextendedproperty
        @name = N'Moonglade:23', @value = 1,
        @level0type = N'SCHEMA', @level0name = N'dbo',
        @level1type = N'TABLE', @level1name = N'Post',
        @level2type = N'COLUMN', @level2name = N'ContentAbstract';
END;

COMMIT TRANSACTION;
