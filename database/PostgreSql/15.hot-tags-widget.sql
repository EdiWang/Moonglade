-- PostgreSQL: upgrade the fixed tags sidebar to the Hot Tags widget after script 14.
-- Stop all hosts and back up the database before running this script.
BEGIN;
LOCK TABLE public.blog_configuration, public.widget IN SHARE ROW EXCLUSIVE MODE;

DO $upgrade$
DECLARE
    general json;
    amount integer := 10;
    raw_amount text;
    occurrences integer;
    next_order integer;
BEGIN
    -- Widget absence alone cannot distinguish a legacy sidebar from a later deletion.
    IF EXISTS (SELECT 1 FROM public.blog_configuration WHERE cfg_key = 'Migration15HotTags') THEN
        RETURN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM public.blog_configuration) THEN
        RAISE EXCEPTION 'Missing installation settings; initialize fresh databases with the application.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM public.widget WHERE widget_type = 'HotTags') THEN
        BEGIN
            SELECT cfg_value::json INTO general FROM public.blog_configuration WHERE cfg_key = 'GeneralSettings';
        EXCEPTION WHEN invalid_text_representation THEN
            RAISE EXCEPTION 'GeneralSettings must contain a valid JSON object.';
        END;
        IF FOUND AND json_typeof(general) IS DISTINCT FROM 'object' THEN
            RAISE EXCEPTION 'GeneralSettings must contain a valid JSON object.';
        END IF;

        SELECT count(*), min(value::text) INTO occurrences, raw_amount FROM json_each(general)
        WHERE lower(key COLLATE "C") = 'hottagamount';
        IF occurrences > 0 THEN
            IF occurrences > 1 OR raw_amount !~ '^(-?0|[1-9]|1[0-9]|20)$' THEN
                RAISE EXCEPTION 'Resolve invalid or duplicate GeneralSettings.hotTagAmount (integer 0-20).';
            END IF;
            amount := raw_amount::integer;
        END IF;

        SELECT COALESCE(max(sort_order), -1) + 1 INTO next_order FROM public.widget WHERE region = 'BeforeTags';
        INSERT INTO public.widget (id, title, widget_type, content_type, content_code, region, sort_order, is_enabled, created_time_utc)
        VALUES (gen_random_uuid(), 'Tags', 'HotTags', 'JSON', format('{"count":%s}', COALESCE(NULLIF(amount, 0), 10)),
                'BeforeTags', next_order, amount > 0, CURRENT_TIMESTAMP);
    END IF;

    INSERT INTO public.blog_configuration (cfg_key, cfg_value, last_modified_time_utc)
    VALUES ('Migration15HotTags', '{}', CURRENT_TIMESTAMP);
END
$upgrade$;
COMMIT;
