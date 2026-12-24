-- PostgreSQL, after script 22 and before Moonglade 17.0.
-- Stop all hosts and back up first. New abstracts may intentionally use this suffix.
BEGIN;
LOCK TABLE public.post IN SHARE ROW EXCLUSIVE MODE;

DO $$
DECLARE
    suffix CONSTANT text := U&'\00A0\2026';
    marker CONSTANT text := '[Moonglade:23]';
    previous_comment text;
BEGIN
    SELECT col_description(attrelid, attnum) INTO STRICT previous_comment
    FROM pg_attribute
    WHERE attrelid = 'public.post'::regclass AND attname = 'content_abstract';

    IF strpos(coalesce(previous_comment, ''), marker) = 0 THEN
        UPDATE public.post
        SET content_abstract = left(content_abstract, -2)
        WHERE right(content_abstract, 2) COLLATE "C" = suffix;

        EXECUTE format('COMMENT ON COLUMN public.post.content_abstract IS %L',
                       concat_ws(E'\n', previous_comment, marker));
    END IF;
END $$;
COMMIT;
