-- PostgreSQL: after script 18, before the LiteBus Outbox storage release.
-- Stop all hosts and back up the database. Keep the existing email queue intact.
BEGIN;
DO $upgrade$
BEGIN
    IF to_regclass('public.blog_account') IS NULL OR to_regclass('public.post') IS NULL THEN
        RAISE EXCEPTION 'Apply the Moonglade upgrades through script 18 first.';
    END IF;
END $upgrade$;

CREATE TABLE IF NOT EXISTS public.litebus_outbox_messages (
    message_id uuid NOT NULL,
    contract_name text NOT NULL,
    contract_version integer NOT NULL,
    payload TEXT NOT NULL,
    topic text,
    handler text,
    created_at timestamp with time zone NOT NULL,
    visible_after timestamp with time zone,
    status integer NOT NULL,
    attempt_count integer NOT NULL,
    lease_owner text,
    lease_generation bigint NOT NULL,
    lease_expires_at timestamp with time zone,
    last_error text,
    correlation_id text,
    causation_id text,
    tenant_id text,
    idempotency_key text,
    trace_context jsonb,
    published_at timestamp with time zone,
    last_attempted_at timestamp with time zone,
    first_failed_at timestamp with time zone,
    dead_lettered_at timestamp with time zone,
    last_lease_owner text,
    error_type text,
    CONSTRAINT "PK_litebus_outbox_messages" PRIMARY KEY (message_id)
);

DO $upgrade$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_constraint
        WHERE conrelid = 'public.litebus_outbox_messages'::regclass
          AND contype = 'p' AND pg_get_constraintdef(oid) = 'PRIMARY KEY (message_id)'
    ) OR (SELECT count(*) FROM information_schema.columns
          WHERE table_schema = 'public' AND table_name = 'litebus_outbox_messages'
            AND column_name IN ('message_id', 'contract_name', 'contract_version', 'payload', 'topic', 'handler',
                'created_at', 'visible_after', 'status', 'attempt_count', 'lease_owner', 'lease_generation',
                'lease_expires_at', 'last_error', 'correlation_id', 'causation_id', 'tenant_id', 'idempotency_key',
                'trace_context', 'published_at', 'last_attempted_at', 'first_failed_at', 'dead_lettered_at',
                'last_lease_owner', 'error_type')) <> 25 THEN
        RAISE EXCEPTION 'Incompatible LiteBus Outbox table. Check the schema before retrying.';
    END IF;
END $upgrade$;

CREATE INDEX IF NOT EXISTS "IX_LiteBus_Outbox_CreatedAt" ON public.litebus_outbox_messages (created_at);
CREATE INDEX IF NOT EXISTS "IX_litebus_outbox_messages_status_visible_after_lease_expires_~" ON public.litebus_outbox_messages (status, visible_after, lease_expires_at, created_at);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_litebus_outbox_messages_tenant_id_idempotency_key" ON public.litebus_outbox_messages (tenant_id, idempotency_key) WHERE idempotency_key IS NOT NULL;
CREATE INDEX IF NOT EXISTS "IX_litebus_outbox_messages_topic" ON public.litebus_outbox_messages (topic) WHERE topic IS NOT NULL;

COMMIT;
