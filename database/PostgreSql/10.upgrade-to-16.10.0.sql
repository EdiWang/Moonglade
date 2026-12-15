-- PostgreSQL: upgrade the standard legacy or 16.9.0 schema to 16.10.0 (former steps 1-10).
-- Stop all hosts, back up and rehearse on a restored copy. See database/README.md.
-- Run outside any transaction with psql -v ON_ERROR_STOP=1 as the table owner.
-- Each step commits separately. Legacy activity history and local credentials are discarded.
-- Skip this file once upgraded to 16.10.0 or later.

-- Step 1. Category integer identity
-- PostgreSQL: upgrade the GUID-based Category schema to integer identity IDs.
-- Prerequisites: public."Category" and public."PostCategory" with their original
-- primary keys, a Category foreign key, and a single-column CategoryId index.
-- Category content and article GUIDs are preserved; old category GUIDs are not.

BEGIN;

DO $migration$
DECLARE
    category_table regclass := to_regclass('public."Category"');
    post_category_table regclass := to_regclass('public."PostCategory"');
    id_column smallint;
    category_id_column smallint;
    post_id_column smallint;
    id_type oid;
    category_id_type oid;
    category_pk text;
    category_pk_index oid;
    post_category_pk text;
    post_category_pk_index oid;
    category_fk text;
    category_fk_definition text;
    category_index oid;
    category_index_definition text;
    identity_sequence regclass;
    category_not_null text;
    post_category_not_null text;
    replacement_not_null text;
BEGIN
    -- Step 2 has already renamed the tables on 16.9.0 and on reruns.
    IF category_table IS NULL AND post_category_table IS NULL
        AND to_regclass('public.category') IS NOT NULL
        AND to_regclass('public.post_category') IS NOT NULL THEN
        RETURN;
    END IF;

    IF category_table IS NULL OR post_category_table IS NULL THEN
        RAISE EXCEPTION 'Category migration requires public."Category" and public."PostCategory".';
    END IF;

    LOCK TABLE public."Category", public."PostCategory" IN ACCESS EXCLUSIVE MODE;

    SELECT attnum, atttypid INTO id_column, id_type
    FROM pg_attribute WHERE attrelid = category_table AND attname = 'Id' AND NOT attisdropped;
    SELECT attnum, atttypid INTO category_id_column, category_id_type
    FROM pg_attribute WHERE attrelid = post_category_table AND attname = 'CategoryId' AND NOT attisdropped;
    SELECT attnum INTO post_id_column
    FROM pg_attribute WHERE attrelid = post_category_table AND attname = 'PostId' AND NOT attisdropped;
    IF post_id_column IS NULL OR NOT EXISTS (
        SELECT 1 FROM pg_attribute WHERE attrelid = post_category_table AND attnum = post_id_column
            AND atttypid = 'uuid'::regtype) THEN
        RAISE EXCEPTION 'Category migration requires UUID article IDs in public."PostCategory"."PostId".';
    END IF;

    IF id_type = 'integer'::regtype AND category_id_type = 'integer'::regtype THEN
        identity_sequence := pg_get_serial_sequence('public."Category"', 'Id')::regclass;
        IF NOT EXISTS (
            SELECT 1 FROM pg_attribute WHERE attrelid = category_table AND attnum = id_column
                AND attidentity IN ('a', 'd') AND attnotnull)
            OR NOT EXISTS (
                SELECT 1 FROM pg_attribute WHERE attrelid = post_category_table
                    AND attnum = category_id_column AND attnotnull)
            OR NOT EXISTS (
                SELECT 1 FROM pg_sequence WHERE seqrelid = identity_sequence
                    AND seqstart = 100 AND seqincrement = 1) THEN
            RAISE EXCEPTION 'Integer category columns exist but do not match the required identity schema.';
        END IF;
        -- Do not reset the sequence or modify later administrator edits.
        RETURN;
    END IF;

    IF id_type IS NULL OR category_id_type IS NULL OR post_id_column IS NULL
        OR id_type <> 'uuid'::regtype OR category_id_type <> 'uuid'::regtype THEN
        RAISE EXCEPTION 'Category migration requires UUID columns, or an already upgraded integer identity schema.';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_attribute
        WHERE (attrelid = category_table AND attname = 'IdInt'
            OR attrelid = post_category_table AND attname = 'CategoryIdInt') AND NOT attisdropped) THEN
        RAISE EXCEPTION 'Temporary migration columns already exist. Restore or inspect the schema before retrying.';
    END IF;

    SELECT conname, conindid INTO category_pk, category_pk_index
    FROM pg_constraint WHERE conrelid = category_table AND contype = 'p'
        AND conkey = ARRAY[id_column];
    SELECT conname, conindid INTO post_category_pk, post_category_pk_index
    FROM pg_constraint WHERE conrelid = post_category_table AND contype = 'p'
        AND conkey = ARRAY[post_id_column, category_id_column];
    IF category_pk IS NULL OR post_category_pk IS NULL THEN
        RAISE EXCEPTION 'Unexpected category primary keys. Adapt the migration to this schema before execution.';
    END IF;

    SELECT conname, pg_get_constraintdef(oid) INTO category_fk, category_fk_definition
    FROM pg_constraint WHERE conrelid = post_category_table AND confrelid = category_table
        AND contype = 'f' AND conkey = ARRAY[category_id_column] AND confkey = ARRAY[id_column];
    IF category_fk IS NULL
        OR (SELECT count(*) FROM pg_constraint WHERE confrelid = category_table AND contype = 'f') <> 1 THEN
        RAISE EXCEPTION 'Unexpected category foreign keys. Adapt the migration to this schema before execution.';
    END IF;

    SELECT indexrelid, pg_get_indexdef(indexrelid) INTO category_index, category_index_definition
    FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid
    JOIN pg_am a ON a.oid = c.relam
    WHERE i.indrelid = post_category_table AND i.indnatts = 1 AND i.indkey[0] = category_id_column
        AND NOT i.indisunique AND i.indpred IS NULL AND a.amname = 'btree';
    IF category_index IS NULL
        OR EXISTS (
            SELECT 1 FROM pg_depend d JOIN pg_index i ON i.indexrelid = d.objid
            WHERE d.classid = 'pg_class'::regclass AND d.refclassid = 'pg_class'::regclass
                AND (d.refobjid = category_table AND d.refobjsubid = id_column
                    AND i.indexrelid <> category_pk_index
                    OR d.refobjid = post_category_table AND d.refobjsubid = category_id_column
                        AND i.indexrelid NOT IN (post_category_pk_index, category_index)))
        OR EXISTS (
            SELECT 1 FROM pg_constraint WHERE contype = 'c'
                AND (conrelid = category_table OR conrelid = post_category_table)) THEN
        RAISE EXCEPTION 'Unexpected category indexes or check constraints. Adapt the migration before execution.';
    END IF;

    -- PostgreSQL 18 represents NOT NULL as named constraints.
    SELECT conname INTO category_not_null
    FROM pg_constraint WHERE conrelid = category_table AND contype = 'n'
        AND conkey = ARRAY[id_column];
    SELECT conname INTO post_category_not_null
    FROM pg_constraint WHERE conrelid = post_category_table AND contype = 'n'
        AND conkey = ARRAY[category_id_column];

    ALTER TABLE public."Category" ADD COLUMN "IdInt" integer
        GENERATED BY DEFAULT AS IDENTITY (START WITH 100 INCREMENT BY 1);
    ALTER TABLE public."PostCategory" ADD COLUMN "CategoryIdInt" integer;

    UPDATE public."PostCategory" pc SET "CategoryIdInt" = c."IdInt"
    FROM public."Category" c WHERE c."Id" = pc."CategoryId";
    IF EXISTS (SELECT 1 FROM public."PostCategory" WHERE "CategoryIdInt" IS NULL) THEN
        RAISE EXCEPTION 'Unmapped article category. Repair orphaned associations before migration.';
    END IF;

    EXECUTE format('ALTER TABLE public."PostCategory" DROP CONSTRAINT %I', category_fk);
    EXECUTE format('ALTER TABLE public."PostCategory" DROP CONSTRAINT %I', post_category_pk);
    EXECUTE format('ALTER TABLE public."Category" DROP CONSTRAINT %I', category_pk);
    EXECUTE format('DROP INDEX %s', category_index::regclass);

    ALTER TABLE public."PostCategory" DROP COLUMN "CategoryId";
    ALTER TABLE public."Category" DROP COLUMN "Id";
    ALTER TABLE public."PostCategory" ALTER COLUMN "CategoryIdInt" SET NOT NULL;
    ALTER TABLE public."Category" RENAME COLUMN "IdInt" TO "Id";
    ALTER TABLE public."PostCategory" RENAME COLUMN "CategoryIdInt" TO "CategoryId";

    EXECUTE format('ALTER TABLE public."Category" ADD CONSTRAINT %I PRIMARY KEY ("Id")', category_pk);
    EXECUTE format('ALTER TABLE public."PostCategory" ADD CONSTRAINT %I PRIMARY KEY ("PostId", "CategoryId")', post_category_pk);
    EXECUTE category_index_definition;
    EXECUTE format('ALTER TABLE public."PostCategory" ADD CONSTRAINT %I %s', category_fk, category_fk_definition);

    IF category_not_null IS NOT NULL THEN
        SELECT c.conname INTO replacement_not_null
        FROM pg_constraint c JOIN pg_attribute a ON a.attrelid = c.conrelid AND c.conkey = ARRAY[a.attnum]
        WHERE c.conrelid = category_table AND c.contype = 'n' AND a.attname = 'Id';
        IF replacement_not_null IS NULL THEN
            RAISE EXCEPTION 'Missing NOT NULL constraint on the migrated Category.Id.';
        END IF;
        IF replacement_not_null <> category_not_null THEN
            EXECUTE format('ALTER TABLE public."Category" RENAME CONSTRAINT %I TO %I',
                replacement_not_null, category_not_null);
        END IF;
    END IF;
    IF post_category_not_null IS NOT NULL THEN
        SELECT c.conname INTO replacement_not_null
        FROM pg_constraint c JOIN pg_attribute a ON a.attrelid = c.conrelid AND c.conkey = ARRAY[a.attnum]
        WHERE c.conrelid = post_category_table AND c.contype = 'n' AND a.attname = 'CategoryId';
        IF replacement_not_null IS NULL THEN
            RAISE EXCEPTION 'Missing NOT NULL constraint on the migrated PostCategory.CategoryId.';
        END IF;
        IF replacement_not_null <> post_category_not_null THEN
            EXECUTE format('ALTER TABLE public."PostCategory" RENAME CONSTRAINT %I TO %I',
                replacement_not_null, post_category_not_null);
        END IF;
    END IF;
END;
$migration$;

COMMIT;

-- Step 2. Snake case names
-- PostgreSQL: upgrade the standard public schema to snake_case table and column names.
-- Names of constraints, indexes, and sequences are retained; their dependencies follow renames.
BEGIN;
SET LOCAL lock_timeout = '10s';
SET LOCAL statement_timeout = '5min';

DO $migration$
DECLARE
    names record;
    column_info record;
    old_table oid;
    new_table oid;
    table_id oid;
    source_name text;
    target_column text;
BEGIN
    table_id := COALESCE(to_regclass('public."Category"'), to_regclass('public.category'));
    IF table_id IS NULL OR NOT EXISTS (
        SELECT 1 FROM pg_attribute
        WHERE attrelid = table_id AND attname IN ('Id', 'id')
            AND atttypid = 'integer'::regtype AND NOT attisdropped
    ) THEN
        RAISE EXCEPTION 'This upgrade requires integer category IDs; apply step 1 first.';
    END IF;

    FOR names IN SELECT * FROM (VALUES
        ('ActivityLog', 'activity_log'),
        ('BlogAsset', 'blog_asset'),
        ('BlogConfiguration', 'blog_configuration'),
        ('BlogPage', 'blog_page'),
        ('BlogTheme', 'blog_theme'),
        ('Category', 'category'),
        ('Comment', 'comment'),
        ('CommentReply', 'comment_reply'),
        ('EmailOutboxMessage', 'email_outbox_message'),
        ('Mention', 'mention'),
        ('Post', 'post'),
        ('PostCategory', 'post_category'),
        ('PostTag', 'post_tag'),
        ('PostView', 'post_view'),
        ('PostViewDaily', 'post_view_daily'),
        ('SiteVerificationFile', 'site_verification_file'),
        ('StyleSheet', 'style_sheet'),
        ('Tag', 'tag'),
        ('Widget', 'widget')
    ) AS tables(old_name, new_name)
    LOOP
        old_table := to_regclass(format('public.%I', names.old_name));
        new_table := to_regclass(format('public.%I', names.new_name));
        IF old_table IS NOT NULL AND new_table IS NOT NULL THEN
            RAISE EXCEPTION 'Both public.% and public.% exist; resolve the naming conflict before upgrading.',
                names.old_name, names.new_name;
        END IF;
        table_id := COALESCE(old_table, new_table);
        IF table_id IS NULL THEN
            RAISE EXCEPTION 'Required table public.% (or public.%) is missing.', names.old_name, names.new_name;
        END IF;
        source_name := CASE WHEN old_table IS NOT NULL THEN names.old_name ELSE names.new_name END;
        EXECUTE format('LOCK TABLE public.%I IN ACCESS EXCLUSIVE MODE', source_name);

        FOR column_info IN
            SELECT attname FROM pg_attribute
            WHERE attrelid = table_id AND attnum > 0 AND NOT attisdropped
            ORDER BY attnum
        LOOP
            target_column := lower(regexp_replace(regexp_replace(column_info.attname,
                '([A-Z]+)([A-Z][a-z])', '\1_\2', 'g'), '([a-z])([A-Z])', '\1_\2', 'g'));
            IF target_column = column_info.attname THEN CONTINUE; END IF;
            IF EXISTS (SELECT 1 FROM pg_attribute
                WHERE attrelid = table_id AND attname = target_column AND NOT attisdropped) THEN
                RAISE EXCEPTION 'Column naming conflict in public.%: % and %.',
                    source_name, column_info.attname, target_column;
            END IF;
            EXECUTE format('ALTER TABLE public.%I RENAME COLUMN %I TO %I',
                source_name, column_info.attname, target_column);
        END LOOP;

        IF old_table IS NOT NULL THEN
            EXECUTE format('ALTER TABLE public.%I RENAME TO %I', source_name, names.new_name);
        END IF;
    END LOOP;
END
$migration$;

COMMIT;

-- Step 3. Activity log events
-- PostgreSQL: replace legacy activity history with stable activity event keys.
-- The public.activity_log table must have the complete standard legacy or new shape.
-- Only the recognized legacy cutover deletes activity history. Other tables,
-- the existing table/primary key/identity sequence, and new history are retained.

BEGIN;
SET LOCAL lock_timeout = '10s';
SET LOCAL statement_timeout = '5min';

DO $migration$
DECLARE
    activity_table regclass := to_regclass('public.activity_log');
    id_column smallint;
    primary_key oid;
    primary_key_index oid;
    identity_sequence regclass;
    legacy_shape boolean;
    new_shape boolean;
BEGIN
    IF activity_table IS NULL THEN
        RAISE EXCEPTION 'Activity upgrade requires public.activity_log; complete prerequisite upgrades first. No history was deleted.';
    END IF;

    LOCK TABLE public.activity_log IN ACCESS EXCLUSIVE MODE;

    IF to_regclass('public.activity_log') IS DISTINCT FROM activity_table THEN
        RAISE EXCEPTION 'Activity table identity changed while acquiring the lock. No history was deleted.';
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_class
        WHERE oid = activity_table AND relkind = 'r' AND relpersistence = 'p'
            AND NOT relispartition AND NOT relrowsecurity AND NOT relforcerowsecurity)
        OR EXISTS (
            SELECT 1 FROM pg_inherits
            WHERE inhrelid = activity_table OR inhparent = activity_table) THEN
        RAISE EXCEPTION 'Unexpected activity table inheritance, partitioning, persistence, or row security. No history was deleted.';
    END IF;

    SELECT count(*) = 9 AND NOT EXISTS (
        SELECT 1
        FROM (VALUES
            ('id', 'bigint'::regtype, -1, true),
            ('event_id', 'integer'::regtype, -1, true),
            ('event_time_utc', 'timestamp with time zone'::regtype, -1, false),
            ('actor_id', 'character varying'::regtype, 104, false),
            ('operation', 'character varying'::regtype, 104, false),
            ('target_name', 'character varying'::regtype, 204, false),
            ('meta_data', 'text'::regtype, -1, false),
            ('ip_address', 'character varying'::regtype, 54, false),
            ('user_agent', 'character varying'::regtype, 516, false)
        ) AS expected(column_name, column_type, type_modifier, required)
        LEFT JOIN pg_attribute a ON a.attrelid = activity_table
            AND a.attname = expected.column_name AND a.attnum > 0 AND NOT a.attisdropped
        WHERE a.attnum IS NULL OR a.atttypid <> expected.column_type
            OR a.atttypmod <> expected.type_modifier OR a.attnotnull <> expected.required
    ) INTO legacy_shape
    FROM pg_attribute
    WHERE attrelid = activity_table AND attnum > 0 AND NOT attisdropped;

    SELECT count(*) = 10 AND NOT EXISTS (
        SELECT 1
        FROM (VALUES
            ('id', 'bigint'::regtype, -1, true),
            ('event_key', 'character varying'::regtype, 104, true),
            ('event_time_utc', 'timestamp with time zone'::regtype, -1, true),
            ('actor_kind', 'integer'::regtype, -1, true),
            ('actor_display_name', 'character varying'::regtype, 104, false),
            ('target_id', 'character varying'::regtype, 104, false),
            ('target_display_name', 'character varying'::regtype, 204, false),
            ('ip_address', 'character varying'::regtype, 54, false),
            ('user_agent', 'character varying'::regtype, 516, false),
            ('details', 'text'::regtype, -1, false)
        ) AS expected(column_name, column_type, type_modifier, required)
        LEFT JOIN pg_attribute a ON a.attrelid = activity_table
            AND a.attname = expected.column_name AND a.attnum > 0 AND NOT a.attisdropped
        WHERE a.attnum IS NULL OR a.atttypid <> expected.column_type
            OR a.atttypmod <> expected.type_modifier OR a.attnotnull <> expected.required
    ) INTO new_shape
    FROM pg_attribute
    WHERE attrelid = activity_table AND attnum > 0 AND NOT attisdropped;

    IF NOT legacy_shape AND NOT new_shape THEN
        RAISE EXCEPTION 'Unrecognized activity column names, types, lengths, or nullability (expected all 9 legacy or all 10 new columns). No history was deleted.';
    END IF;

    SELECT attnum INTO id_column
    FROM pg_attribute WHERE attrelid = activity_table AND attname = 'id' AND NOT attisdropped;
    identity_sequence := pg_get_serial_sequence('public.activity_log', 'id')::regclass;
    IF NOT EXISTS (
        SELECT 1 FROM pg_attribute WHERE attrelid = activity_table AND attnum = id_column
            AND attidentity IN ('a', 'd') AND attnotnull)
        OR NOT EXISTS (
            SELECT 1 FROM pg_sequence
            WHERE seqrelid = identity_sequence AND seqtypid = 'bigint'::regtype)
        OR EXISTS (
            SELECT 1 FROM pg_attribute
            WHERE attrelid = activity_table AND attnum > 0 AND NOT attisdropped
                AND (attgenerated <> '' OR atthasdef
                    OR (attnum <> id_column AND attidentity <> ''))) THEN
        RAISE EXCEPTION 'Unexpected activity identity, generated column, or default. No history was deleted.';
    END IF;

    SELECT oid, conindid INTO primary_key, primary_key_index
    FROM pg_constraint
    WHERE conrelid = activity_table AND contype = 'p' AND conkey = ARRAY[id_column]
        AND convalidated AND NOT condeferrable;
    IF primary_key IS NULL
        OR NOT EXISTS (
            SELECT 1 FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            JOIN pg_am a ON a.oid = c.relam
            WHERE i.indexrelid = primary_key_index AND i.indisprimary AND i.indisunique
                AND i.indisvalid AND i.indisready AND i.indnatts = 1
                AND i.indkey[0] = id_column AND i.indpred IS NULL
                AND i.indexprs IS NULL AND a.amname = 'btree')
        OR EXISTS (
            SELECT 1 FROM pg_index
            WHERE indrelid = activity_table AND indexrelid <> primary_key_index)
        OR EXISTS (
            SELECT 1 FROM pg_constraint
            WHERE (contype = 'f' AND confrelid = activity_table)
                OR (conrelid = activity_table AND oid <> primary_key
                    AND (contype <> 'n' OR cardinality(conkey) <> 1
                        OR NOT convalidated OR NOT EXISTS (
                            SELECT 1 FROM pg_attribute
                            WHERE attrelid = activity_table AND attnum = conkey[1]
                                AND attnotnull AND NOT attisdropped)))) THEN
        RAISE EXCEPTION 'Unexpected activity primary key, foreign key, index, or constraint. No history was deleted.';
    END IF;

    -- NOT NULL constraints are catalog objects in PostgreSQL 18. Allow those,
    -- the row/TOAST types, retained primary key, and owned identity sequence only.
    IF EXISTS (
        SELECT 1 FROM pg_depend d
        WHERE d.refclassid = 'pg_class'::regclass AND d.refobjid = activity_table
            AND NOT (
                (d.classid = 'pg_type'::regclass AND d.deptype = 'i'
                    AND d.refobjsubid = 0 AND d.objid = (
                        SELECT reltype FROM pg_class WHERE oid = activity_table))
                OR (d.classid = 'pg_class'::regclass AND (
                    d.objid = primary_key_index
                    OR (d.objid = identity_sequence AND d.refobjsubid = id_column
                        AND d.deptype = 'i')
                    OR (d.objid = (SELECT reltoastrelid FROM pg_class WHERE oid = activity_table)
                        AND d.refobjsubid = 0 AND d.deptype = 'i')))
                OR (d.classid = 'pg_constraint'::regclass AND (
                    d.objid = primary_key OR EXISTS (
                        SELECT 1 FROM pg_constraint
                        WHERE oid = d.objid AND conrelid = activity_table AND contype = 'n')))
            ))
        OR EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = activity_table)
        OR EXISTS (SELECT 1 FROM pg_rewrite WHERE ev_class = activity_table)
        OR EXISTS (SELECT 1 FROM pg_event_trigger WHERE evtenabled <> 'D') THEN
        RAISE EXCEPTION 'Unexpected activity dependency, trigger, rule, policy, or database event trigger. Have a DBA inspect the schema. No history was deleted.';
    END IF;

    IF new_shape THEN
        -- Do not delete rows, consume sequence values, or reset the generator.
        RETURN;
    END IF;

    DELETE FROM public.activity_log;
    ALTER TABLE public.activity_log
        DROP COLUMN event_id,
        DROP COLUMN actor_id,
        DROP COLUMN operation,
        DROP COLUMN target_name,
        DROP COLUMN meta_data;
    ALTER TABLE public.activity_log ALTER COLUMN event_time_utc SET NOT NULL;
    ALTER TABLE public.activity_log
        ADD COLUMN event_key character varying(100) NOT NULL,
        ADD COLUMN actor_kind integer NOT NULL,
        ADD COLUMN actor_display_name character varying(100),
        ADD COLUMN target_id character varying(100),
        ADD COLUMN target_display_name character varying(200),
        ADD COLUMN details text;
END
$migration$;

COMMIT;

-- Step 4. SEO settings
BEGIN;
LOCK TABLE public.blog_configuration IN SHARE ROW EXCLUSIVE MODE;

DO $upgrade$
DECLARE
    general json;
    advanced json;
    seo json;
    duplicate_keys boolean;
BEGIN
    IF EXISTS (SELECT 1 FROM public.blog_configuration WHERE cfg_key = 'SEOSettings') THEN
        RETURN;
    END IF;

    BEGIN
        SELECT cfg_value::json INTO general FROM public.blog_configuration WHERE cfg_key = 'GeneralSettings';
        SELECT cfg_value::json INTO advanced FROM public.blog_configuration WHERE cfg_key = 'AdvancedSettings';
    EXCEPTION WHEN invalid_text_representation THEN
        RAISE EXCEPTION 'GeneralSettings and AdvancedSettings must contain valid JSON objects before the SEO upgrade.';
    END;

    IF json_typeof(general) <> 'object' OR json_typeof(advanced) <> 'object' THEN
        RAISE EXCEPTION 'GeneralSettings and AdvancedSettings must contain valid JSON objects before the SEO upgrade.';
    END IF;

    WITH fields(group_name, name) AS (
        VALUES ('GeneralSettings', 'canonicalPrefix'),
               ('GeneralSettings', 'metaKeyword'),
               ('GeneralSettings', 'useDublinCoreMetaData'),
               ('GeneralSettings', 'dcLicenseUrl'),
               ('AdvancedSettings', 'enableSiteMap'),
               ('AdvancedSettings', 'enableJsonLdBlogPosting')
    ), legacy_values AS (
        SELECT 'GeneralSettings' AS group_name, key, value FROM json_each(general)
        UNION ALL
        SELECT 'AdvancedSettings', key, value FROM json_each(advanced)
    )
    SELECT COALESCE(json_object_agg(fields.name, legacy_values.value), '{}'::json),
           COUNT(*) <> COUNT(DISTINCT fields.name)
    INTO seo, duplicate_keys
    FROM fields JOIN legacy_values
        ON legacy_values.group_name = fields.group_name AND lower(legacy_values.key COLLATE "C") = lower(fields.name COLLATE "C");

    IF duplicate_keys THEN
        RAISE EXCEPTION 'Resolve duplicate SEO fields in GeneralSettings or AdvancedSettings before running this upgrade.';
    END IF;

    INSERT INTO public.blog_configuration (cfg_key, cfg_value, last_modified_time_utc)
    VALUES ('SEOSettings', seo::text, CURRENT_TIMESTAMP);
END
$upgrade$;

COMMIT;

-- Step 5. SEO robots.txt
BEGIN;
LOCK TABLE public.blog_configuration IN SHARE ROW EXCLUSIVE MODE;

DO $upgrade$
DECLARE
    seo json;
    advanced json;
    legacy_values json[];
    robots json;
BEGIN
    BEGIN
        SELECT cfg_value::json INTO seo FROM public.blog_configuration WHERE cfg_key = 'SEOSettings';
    EXCEPTION WHEN invalid_text_representation THEN
        RAISE EXCEPTION 'SEOSettings must contain a valid JSON object before the robots.txt upgrade.';
    END;

    IF seo IS NULL OR json_typeof(seo) <> 'object' THEN
        RAISE EXCEPTION 'A valid SEOSettings row is required. Run step 4 first if the row is missing.';
    END IF;

    IF EXISTS (SELECT 1 FROM json_each(seo) WHERE lower(key COLLATE "C") = 'robotstxtcontent') THEN
        RETURN;
    END IF;

    BEGIN
        SELECT cfg_value::json INTO advanced FROM public.blog_configuration WHERE cfg_key = 'AdvancedSettings';
    EXCEPTION WHEN invalid_text_representation THEN
        RAISE EXCEPTION 'AdvancedSettings must contain a valid JSON object before the robots.txt upgrade.';
    END;

    IF json_typeof(advanced) <> 'object' THEN
        RAISE EXCEPTION 'AdvancedSettings must contain a valid JSON object before the robots.txt upgrade.';
    END IF;

    SELECT array_agg(value) INTO legacy_values
    FROM json_each(advanced)
    WHERE lower(key COLLATE "C") = 'robotstxtcontent';

    IF legacy_values IS NULL THEN
        RETURN;
    END IF;

    robots := legacy_values[1];
    IF cardinality(legacy_values) <> 1 OR json_typeof(robots) NOT IN ('string', 'null')
       OR length(regexp_replace(robots #>> '{}', U&'[\+010000-\+10FFFF]', 'xx', 'g')) > 1024 THEN
        RAISE EXCEPTION 'Resolve the invalid or duplicate robotsTxtContent in AdvancedSettings before running this upgrade.';
    END IF;

    SELECT json_object_agg(member.key, member.value ORDER BY member.ordinality) INTO seo
    FROM (
        SELECT * FROM json_each(seo) WITH ORDINALITY
        UNION ALL
        SELECT 'robotsTxtContent', robots, NULL::bigint
    ) AS member;

    UPDATE public.blog_configuration
    SET cfg_value = seo::text, last_modified_time_utc = CURRENT_TIMESTAMP
    WHERE cfg_key = 'SEOSettings';
END
$upgrade$;

COMMIT;

-- Step 6. Owner account
-- Preparatory account storage, before the account/setup runtime cutover.
-- Requires the existing public schema with integer category IDs and snake_case names.
BEGIN;

DO $upgrade$
BEGIN
    IF to_regclass('public.blog_configuration') IS NULL THEN
        RAISE EXCEPTION 'The existing snake_case Moonglade schema is required before adding owner account storage.';
    END IF;

    IF to_regclass('public.owner_account') IS NULL THEN
        CREATE TABLE public.owner_account (
            id uuid NOT NULL,
            slot integer NOT NULL,
            email character varying(254) NOT NULL,
            normalized_email character varying(254) NOT NULL,
            revision uuid NOT NULL,
            local_initialized_utc timestamp with time zone NULL,
            password_hash character varying(256) NULL,
            password_salt character varying(128) NULL,
            totp_secret character varying(128) NULL,
            CONSTRAINT "PK_OwnerAccount" PRIMARY KEY (id),
            CONSTRAINT "CK_OwnerAccount_Slot" CHECK (slot = 1),
            CONSTRAINT "CK_OwnerAccount_LocalCredentials" CHECK (
                (local_initialized_utc IS NULL AND password_hash IS NULL AND password_salt IS NULL AND totp_secret IS NULL)
                OR (local_initialized_utc IS NOT NULL AND password_hash IS NOT NULL AND password_hash <> ''
                    AND password_salt IS NOT NULL AND password_salt <> '' AND (totp_secret IS NULL OR totp_secret <> '')))
        );
        CREATE UNIQUE INDEX "IX_OwnerAccount_Slot" ON public.owner_account (slot);
        CREATE UNIQUE INDEX "IX_OwnerAccount_NormalizedEmail" ON public.owner_account (normalized_email);
    END IF;

    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'owner_account') <> 9
        OR EXISTS (
            SELECT 1 FROM (VALUES
                ('id', 'uuid', 'NO', NULL::integer),
                ('slot', 'integer', 'NO', NULL::integer),
                ('email', 'character varying', 'NO', 254),
                ('normalized_email', 'character varying', 'NO', 254),
                ('revision', 'uuid', 'NO', NULL::integer),
                ('local_initialized_utc', 'timestamp with time zone', 'YES', NULL::integer),
                ('password_hash', 'character varying', 'YES', 256),
                ('password_salt', 'character varying', 'YES', 128),
                ('totp_secret', 'character varying', 'YES', 128)
            ) AS expected(name, type, nullable, length)
            LEFT JOIN information_schema.columns actual
                ON actual.table_schema = 'public' AND actual.table_name = 'owner_account'
                AND actual.column_name = expected.name
            WHERE actual.column_name IS NULL OR actual.data_type <> expected.type
                OR actual.is_nullable <> expected.nullable
                OR actual.character_maximum_length IS DISTINCT FROM expected.length
        )
        OR (SELECT count(*) FROM pg_constraint
            WHERE conrelid = 'public.owner_account'::regclass AND convalidated
            AND conname IN ('PK_OwnerAccount', 'CK_OwnerAccount_Slot', 'CK_OwnerAccount_LocalCredentials')) <> 3
        OR (SELECT count(*) FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid
            WHERE i.indrelid = 'public.owner_account'::regclass AND i.indisunique AND i.indisvalid
                AND i.indpred IS NULL AND i.indexprs IS NULL
                AND c.relname IN ('IX_OwnerAccount_Slot', 'IX_OwnerAccount_NormalizedEmail')) <> 2
    THEN
        RAISE EXCEPTION 'Owner account storage has an unsupported or incomplete schema. No existing data was changed.';
    END IF;
END
$upgrade$;

COMMIT;

-- Step 7. Owner account cutover
-- Account/email cutover for the release introducing first-run owner setup.
BEGIN;
LOCK TABLE public.blog_configuration, public.owner_account IN SHARE ROW EXCLUSIVE MODE;

DO $upgrade$
DECLARE
    general json;
    addresses json[];
    address text;
    cleaned json;
BEGIN
    BEGIN
        SELECT cfg_value::json INTO general
        FROM public.blog_configuration WHERE cfg_key = 'GeneralSettings';
    EXCEPTION WHEN invalid_text_representation THEN
        RAISE EXCEPTION 'GeneralSettings must contain a valid JSON object before the owner account cutover.';
    END;
    IF general IS NULL OR json_typeof(general) <> 'object' THEN
        RAISE EXCEPTION 'A GeneralSettings JSON object is required before the owner account cutover.';
    END IF;

    SELECT array_agg(value) INTO addresses FROM json_each(general)
    WHERE lower(key COLLATE "C") = 'owneremail';
    IF cardinality(addresses) > 1 THEN
        RAISE EXCEPTION 'Resolve duplicate OwnerEmail fields before the owner account cutover.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM public.owner_account) AND addresses IS NOT NULL THEN
        address := btrim(addresses[1] #>> '{}');
        IF json_typeof(addresses[1]) <> 'string' OR address IS NULL
            OR address = '' OR address ~ E'[\\r\\n]'
            OR address !~ '^[^@]+@[^@]+$'
            OR length(regexp_replace(address, U&'[\+010000-\+10FFFF]', 'xx', 'g')) > 254
            OR length(regexp_replace(upper(address), U&'[\+010000-\+10FFFF]', 'xx', 'g')) > 254 THEN
            RAISE EXCEPTION 'Resolve the invalid public OwnerEmail before the owner account cutover. No credentials were changed.';
        END IF;
        INSERT INTO public.owner_account
            (id, slot, email, normalized_email, revision, local_initialized_utc, password_hash, password_salt, totp_secret)
        VALUES
            (gen_random_uuid(), 1, address, upper(address), gen_random_uuid(), NULL, NULL, NULL, NULL);
    END IF;

    IF addresses IS NOT NULL THEN
        -- Keep unrelated members (including duplicate keys) and their JSON values.
        SELECT coalesce(json_object_agg(key, value ORDER BY ordinality), '{}'::json)
        INTO cleaned FROM json_each(general) WITH ORDINALITY
        WHERE lower(key COLLATE "C") <> 'owneremail';
        UPDATE public.blog_configuration SET cfg_value = cleaned::text
        WHERE cfg_key = 'GeneralSettings';
    END IF;

    DELETE FROM public.blog_configuration WHERE cfg_key = 'LocalAccountSettings';
END
$upgrade$;

COMMIT;

-- Step 8. Owner avatar
BEGIN;
LOCK TABLE public.blog_configuration, public.blog_asset IN SHARE ROW EXCLUSIVE MODE;

DO $upgrade$
DECLARE
    legacy_id constant uuid := '0922e4dc-b47b-44e2-a493-05d4e624381c';
    general json;
    preferences json[];
    enabled boolean := false;
    image text;
BEGIN
    IF to_regclass('public.owner_avatar') IS NOT NULL THEN
        RETURN;
    END IF;

    SELECT cfg_value::json INTO general FROM public.blog_configuration WHERE cfg_key = 'GeneralSettings';
    IF FOUND AND (general IS NULL OR json_typeof(general) <> 'object') THEN
        RAISE EXCEPTION 'GeneralSettings must be a JSON object before the owner avatar cutover.';
    END IF;

    SELECT array_agg(value) INTO preferences FROM json_each(general)
    WHERE lower(key COLLATE "C") = 'usegravatarasprofilepicture';
    IF cardinality(preferences) > 1 OR (preferences IS NOT NULL AND json_typeof(preferences[1]) <> 'boolean') THEN
        RAISE EXCEPTION 'Resolve the invalid Gravatar preference before the owner avatar cutover.';
    END IF;
    IF preferences IS NOT NULL THEN
        enabled := (preferences[1] #>> '{}')::boolean;
    END IF;

    CREATE TABLE public.owner_avatar (
        id integer PRIMARY KEY,
        use_gravatar boolean NOT NULL,
        image_base64 text NULL,
        CONSTRAINT "CK_OwnerAvatar_Slot" CHECK (id = 1)
    );

    SELECT base64data INTO image FROM public.blog_asset WHERE id = legacy_id;
    IF enabled OR image IS NOT NULL THEN
        INSERT INTO public.owner_avatar (id, use_gravatar, image_base64) VALUES (1, enabled, image);
    END IF;

    IF EXISTS (SELECT 1 FROM json_each(general) WHERE lower(key COLLATE "C") IN ('usegravatarasprofilepicture', 'avatarurl')) THEN
        UPDATE public.blog_configuration SET cfg_value = (
            SELECT coalesce(json_object_agg(key, value ORDER BY ordinality), '{}'::json)::text
            FROM json_each(general) WITH ORDINALITY
            WHERE lower(key COLLATE "C") NOT IN ('usegravatarasprofilepicture', 'avatarurl')
        ) WHERE cfg_key = 'GeneralSettings';
    END IF;

    DELETE FROM public.blog_asset WHERE id = legacy_id;
END
$upgrade$;

COMMIT;

-- Step 9. Owner presentation
BEGIN;
LOCK TABLE public.blog_configuration, public.owner_avatar IN SHARE ROW EXCLUSIVE MODE;

DO $upgrade$
DECLARE
    general json;
    names json[];
    descriptions json[];
    owner_name text;
    owner_description text;
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'public' AND table_name = 'owner_avatar' AND column_name = 'name')
       AND EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'public' AND table_name = 'owner_avatar' AND column_name = 'description') THEN
        RETURN;
    END IF;

    SELECT cfg_value::json INTO general FROM public.blog_configuration WHERE cfg_key = 'GeneralSettings';
    IF FOUND AND (general IS NULL OR json_typeof(general) <> 'object') THEN
        RAISE EXCEPTION 'GeneralSettings must contain a JSON object before the owner profile cutover.';
    END IF;

    SELECT array_agg(value) FILTER (WHERE lower(key COLLATE "C") = 'ownername'),
           array_agg(value) FILTER (WHERE lower(key COLLATE "C") = 'description')
    INTO names, descriptions FROM json_each(general);
    owner_name := names[1] #>> '{}';
    owner_description := descriptions[1] #>> '{}';
    IF cardinality(names) > 1 OR cardinality(descriptions) > 1
       OR (names IS NOT NULL AND (json_typeof(names[1]) <> 'string' OR owner_name !~ '[^[:space:]]'
           OR length(regexp_replace(owner_name, U&'[\+010000-\+10FFFF]', 'xx', 'g')) > 32))
       OR (descriptions IS NOT NULL AND (json_typeof(descriptions[1]) <> 'string' OR owner_description !~ '[^[:space:]]'
           OR length(regexp_replace(owner_description, U&'[\+010000-\+10FFFF]', 'xx', 'g')) > 256)) THEN
        RAISE EXCEPTION 'Resolve invalid or duplicate owner name and description fields before the cutover.';
    END IF;

    ALTER TABLE public.owner_avatar ADD COLUMN name varchar(32), ADD COLUMN description varchar(256);
    IF names IS NOT NULL OR descriptions IS NOT NULL THEN
        INSERT INTO public.owner_avatar (id, use_gravatar, name, description)
        VALUES (1, false, owner_name, owner_description)
        ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, description = EXCLUDED.description;

        UPDATE public.blog_configuration SET cfg_value = (
            SELECT coalesce(json_object_agg(key, value ORDER BY ordinality), '{}'::json)::text
            FROM json_each(general) WITH ORDINALITY
            WHERE lower(key COLLATE "C") NOT IN ('ownername', 'description')
        ) WHERE cfg_key = 'GeneralSettings';
    END IF;
END
$upgrade$;

COMMIT;

-- Step 10. Owner OIDC
BEGIN;

CREATE TABLE IF NOT EXISTS public.owner_oidc (
    id integer NOT NULL CONSTRAINT "PK_OwnerOidc" PRIMARY KEY,
    owner_id uuid NOT NULL CONSTRAINT "FK_OwnerOidc_OwnerAccount_OwnerId"
        REFERENCES public.owner_account (id) ON DELETE CASCADE,
    revision uuid NOT NULL,
    enabled boolean NOT NULL,
    display_name character varying(100) NOT NULL,
    authority character varying(500) NOT NULL,
    client_id character varying(500) NOT NULL,
    protected_secret text NOT NULL,
    issuer character varying(500),
    subject character varying(255),
    account_label character varying(255),
    session_revision uuid,
    CONSTRAINT "CK_OwnerOidc_Slot" CHECK (id = 1)
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_OwnerOidc_OwnerId" ON public.owner_oidc (owner_id);

CREATE TABLE IF NOT EXISTS public.data_protection_keys (
    id integer GENERATED BY DEFAULT AS IDENTITY CONSTRAINT "PK_DataProtectionKeys" PRIMARY KEY,
    friendly_name text,
    xml text
);

COMMIT;
