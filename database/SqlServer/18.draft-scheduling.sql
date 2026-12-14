-- SQL Server: after script 17, before the draft scheduling release.
-- Stop all application hosts and back up the database first.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF COL_LENGTH(N'dbo.Post', N'DeletedAtUtc') IS NULL
        OR COL_LENGTH(N'dbo.Post', N'DeletedByAccountId') IS NULL
        OR COL_LENGTH(N'dbo.Post', N'ScheduledPublishTimeUtc') IS NULL
        THROW 50180, 'Apply the Moonglade upgrades through script 17 first.', 1;

    UPDATE dbo.Post WITH (TABLOCKX) SET PostStatus = N'draft' WHERE LOWER(PostStatus) = N'scheduled';
    UPDATE dbo.Post SET ScheduledPublishTimeUtc = NULL
        WHERE IsDeleted = 1 AND ScheduledPublishTimeUtc IS NOT NULL;

    -- Prefer the live post, then the lowest canonical ID among recycled copies.
    DECLARE @id uniqueidentifier, @slug nvarchar(128), @published date,
        @newSlug nvarchar(128), @newRoute nvarchar(256);
    DECLARE conflicts CURSOR LOCAL STATIC READ_ONLY FOR
        SELECT Id, Slug, Published FROM (
            SELECT Id, IsDeleted, Slug, CONVERT(date, PubDateUtc) AS Published,
                ROW_NUMBER() OVER (PARTITION BY CONVERT(date, PubDateUtc), LOWER(Slug)
                    ORDER BY IsDeleted, CONVERT(char(36), Id)) AS SlugRank,
                ROW_NUMBER() OVER (PARTITION BY LOWER(RouteLink)
                    ORDER BY IsDeleted, CONVERT(char(36), Id)) AS RouteRank,
                RouteLink
            FROM dbo.Post WHERE LOWER(PostStatus) = N'published'
        ) ranked
        WHERE IsDeleted = 1 AND ((Slug IS NOT NULL AND Published IS NOT NULL AND SlugRank > 1)
            OR (RouteLink IS NOT NULL AND RouteRank > 1));
    OPEN conflicts;
    FETCH NEXT FROM conflicts INTO @id, @slug, @published;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        IF @published IS NULL OR NULLIF(TRIM(@slug), N'') IS NULL
            THROW 50182, 'Cannot resolve recycled route without publication date and slug.', 1;
        WHILE 1 = 1
        BEGIN
            SET @newSlug = LEFT(@slug, 119) + N'-' + LOWER(LEFT(CONVERT(char(36), NEWID()), 8));
            SET @newRoute = CONCAT(LEFT(CONVERT(char(10), @published, 23), 4), N'/', MONTH(@published),
                N'/', DAY(@published), N'/', LOWER(@newSlug));
            IF NOT EXISTS (SELECT 1 FROM dbo.Post WHERE LOWER(PostStatus) = N'published'
                AND (LOWER(RouteLink) = @newRoute OR (CONVERT(date, PubDateUtc) = @published AND LOWER(Slug) = LOWER(@newSlug))))
                BREAK;
        END;
        UPDATE dbo.Post SET Slug = @newSlug, RouteLink = @newRoute WHERE Id = @id;
        FETCH NEXT FROM conflicts INTO @id, @slug, @published;
    END;
    CLOSE conflicts;
    DEALLOCATE conflicts;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF CURSOR_STATUS('local', 'conflicts') >= 0 CLOSE conflicts;
    IF CURSOR_STATUS('local', 'conflicts') >= -1 DEALLOCATE conflicts;
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
