-- PostgreSQL: after script 16, before the release enforcing unique page slugs.
-- Stop application hosts and back up the database first.
BEGIN;
DO $upgrade$
BEGIN
    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'blog_page'
          AND column_name IN ('slug', 'deleted_at_utc', 'deleted_by_account_id')) <> 3 THEN
        RAISE EXCEPTION 'Apply the Moonglade upgrades through script 16 first.';
    END IF;

    LOCK TABLE public.blog_page IN SHARE MODE;
    IF EXISTS (SELECT FROM public.blog_page WHERE slug COLLATE "C" !~ '^[a-z0-9][a-z0-9-]*$') THEN
        RAISE EXCEPTION 'Review noncanonical page slugs before upgrading. No URLs were changed.';
    END IF;
    IF EXISTS (SELECT FROM public.blog_page WHERE slug IS NOT NULL GROUP BY slug HAVING count(*) > 1) THEN
        RAISE EXCEPTION 'Resolve duplicate page slugs, including recycled pages, before upgrading.';
    END IF;

    CREATE UNIQUE INDEX IF NOT EXISTS "UX_BlogPage_Slug" ON public.blog_page (slug);
    IF NOT EXISTS (
        SELECT FROM pg_index i
        JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
        WHERE i.indrelid = 'public.blog_page'::regclass
          AND i.indexrelid = 'public."UX_BlogPage_Slug"'::regclass
          AND i.indisunique AND i.indisvalid AND i.indimmediate
          AND pg_get_indexdef(i.indexrelid) NOT LIKE '%NULLS NOT DISTINCT%'
          AND i.indpred IS NULL AND i.indnkeyatts = 1 AND a.attname = 'slug'
    ) THEN
        RAISE EXCEPTION 'Incompatible UX_BlogPage_Slug index.';
    END IF;
END
$upgrade$;
COMMIT;
