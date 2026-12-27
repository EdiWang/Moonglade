-- PostgreSQL: after script 20, before starting Moonglade with LiteBus 8.3.
-- Only SQL Server changes. Verify the existing PostgreSQL text mappings.
DO $upgrade$
BEGIN
    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'litebus_outbox_messages'
          AND column_name IN ('tenant_id', 'idempotency_key')
          AND data_type = 'text' AND is_nullable = 'YES') <> 2 THEN
        RAISE EXCEPTION 'Unexpected LiteBus Outbox key columns. Check scripts 19 and 20.';
    END IF;
END $upgrade$;
