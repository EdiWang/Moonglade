-- PostgreSQL: after script 19, before the release without the legacy email queue.
-- Stop all hosts and back up the database. No messages are migrated.
BEGIN;

DO $upgrade$
BEGIN
    IF to_regclass('public.litebus_outbox_messages') IS NULL THEN
        RAISE EXCEPTION 'Apply Moonglade script 19 before removing the legacy email queue.';
    END IF;

    IF to_regclass('public.email_outbox_message') IS NOT NULL THEN
        LOCK TABLE public.email_outbox_message IN ACCESS EXCLUSIVE MODE;
        IF EXISTS (SELECT 1 FROM public.email_outbox_message) THEN
            RAISE EXCEPTION 'The legacy email queue is not empty. Review its messages before retrying.';
        END IF;

        DROP TABLE public.email_outbox_message;
    END IF;
END $upgrade$;

COMMIT;
