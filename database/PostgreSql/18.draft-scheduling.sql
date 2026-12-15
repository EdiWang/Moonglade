-- PostgreSQL: after script 17, before the draft scheduling release.
-- Stop all application hosts and back up the database first.
BEGIN;
DO $upgrade$
DECLARE
    item record;
    new_slug text;
    new_route text;
BEGIN
    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'post'
          AND column_name IN ('deleted_at_utc', 'deleted_by_account_id', 'scheduled_publish_time_utc')) <> 3 THEN
        RAISE EXCEPTION 'Apply the Moonglade upgrades through script 17 first.';
    END IF;

    LOCK TABLE public.post IN SHARE ROW EXCLUSIVE MODE;
    UPDATE public.post SET post_status = 'draft' WHERE lower(post_status) = 'scheduled';
    UPDATE public.post SET scheduled_publish_time_utc = NULL
        WHERE is_deleted AND scheduled_publish_time_utc IS NOT NULL;

    -- Prefer the live post, then the lowest canonical ID among recycled copies.
    FOR item IN
        SELECT * FROM (
            SELECT id, is_deleted, slug, pub_date_utc AT TIME ZONE 'UTC' AS published,
                row_number() OVER (PARTITION BY (pub_date_utc AT TIME ZONE 'UTC')::date, lower(slug)
                    ORDER BY is_deleted, id) AS slug_rank,
                row_number() OVER (PARTITION BY lower(route_link) ORDER BY is_deleted, id) AS route_rank,
                route_link
            FROM public.post WHERE lower(post_status) = 'published'
        ) ranked
        WHERE is_deleted AND ((slug IS NOT NULL AND published IS NOT NULL AND slug_rank > 1)
            OR (route_link IS NOT NULL AND route_rank > 1))
    LOOP
        IF item.published IS NULL OR nullif(btrim(item.slug), '') IS NULL THEN
            RAISE EXCEPTION 'Cannot resolve recycled route for post % without publication date and slug.', item.id;
        END IF;
        LOOP
            new_slug := left(item.slug, 119) || '-' || left(gen_random_uuid()::text, 8);
            new_route := to_char(item.published, 'YYYY/FMMM/FMDD') || '/' || lower(new_slug);
            EXIT WHEN NOT EXISTS (SELECT FROM public.post
                WHERE lower(post_status) = 'published' AND (lower(route_link) = new_route
                    OR ((pub_date_utc AT TIME ZONE 'UTC')::date = item.published::date AND lower(slug) = lower(new_slug))));
        END LOOP;
        UPDATE public.post SET slug = new_slug, route_link = new_route WHERE id = item.id;
    END LOOP;
END
$upgrade$;
COMMIT;
