-- PostgreSQL: upgrade the script 13 schema to the post deletion tracking release.
-- Stop application hosts and back up the database first. Historical values remain unknown.
BEGIN;
DO $upgrade$
BEGIN
    IF to_regclass('public.blog_account') IS NULL OR to_regclass('public.post') IS NULL THEN
        RAISE EXCEPTION 'Apply the Moonglade upgrades through script 13 first.';
    END IF;

    ALTER TABLE public.post ADD COLUMN IF NOT EXISTS deleted_at_utc timestamp with time zone;
    ALTER TABLE public.post ADD COLUMN IF NOT EXISTS deleted_by_account_id uuid;

    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'post' AND is_nullable = 'YES'
        AND column_default IS NULL AND ((column_name = 'deleted_at_utc' AND data_type = 'timestamp with time zone' AND datetime_precision = 6)
            OR (column_name = 'deleted_by_account_id' AND data_type = 'uuid'))) <> 2 THEN
        RAISE EXCEPTION 'Incompatible post deletion tracking columns.';
    END IF;
END
$upgrade$;
COMMIT;
