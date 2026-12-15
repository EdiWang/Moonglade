-- SQL Server: upgrade the fixed tags sidebar to the Hot Tags widget after script 14.
-- Stop all hosts and back up the database before running this script.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- Widget absence alone cannot distinguish a legacy sidebar from a later deletion.
IF NOT EXISTS (SELECT 1 FROM dbo.BlogConfiguration WITH (UPDLOCK, HOLDLOCK) WHERE CfgKey = N'Migration15HotTags')
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.BlogConfiguration)
        THROW 50001, 'Missing installation settings; initialize fresh databases with the application.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.Widget WITH (UPDLOCK, HOLDLOCK) WHERE WidgetType = N'HotTags')
    BEGIN
        DECLARE @general nvarchar(max), @amount int = 10, @nextOrder int;
        SELECT @general = CfgValue FROM dbo.BlogConfiguration WHERE CfgKey = N'GeneralSettings';
        IF @@ROWCOUNT > 0 AND ISNULL(ISJSON(@general, OBJECT), 0) = 0
            THROW 50002, 'GeneralSettings must contain a valid JSON object.', 1;

        SELECT @amount = CASE WHEN [type] = 2 THEN TRY_CONVERT(int, [value]) END
        FROM OPENJSON(@general)
        WHERE LOWER([key] COLLATE Latin1_General_100_BIN2) = N'hottagamount'
          AND DATALENGTH([key]) = DATALENGTH(N'hotTagAmount');
        IF @@ROWCOUNT > 1 OR @amount IS NULL OR @amount NOT BETWEEN 0 AND 20
            THROW 50003, 'Resolve invalid or duplicate GeneralSettings.hotTagAmount (integer 0-20).', 1;

        SELECT @nextOrder = COALESCE(MAX(SortOrder), -1) + 1 FROM dbo.Widget WHERE Region = N'BeforeTags';
        INSERT INTO dbo.Widget (Id, Title, WidgetType, ContentType, ContentCode, Region, SortOrder, IsEnabled, CreatedTimeUtc)
        VALUES (NEWID(), N'Tags', N'HotTags', N'JSON', CONCAT(N'{"count":', COALESCE(NULLIF(@amount, 0), 10), N'}'),
                N'BeforeTags', @nextOrder, IIF(@amount > 0, 1, 0), SYSUTCDATETIME());
    END;

    INSERT INTO dbo.BlogConfiguration (CfgKey, CfgValue, LastModifiedTimeUtc)
    VALUES (N'Migration15HotTags', N'{}', SYSUTCDATETIME());
END;

COMMIT TRANSACTION;
