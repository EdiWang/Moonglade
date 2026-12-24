-- PostgreSQL, after script 21 and before the release without post keywords.
-- Stop all hosts and back up first. This permanently discards post search aliases.
BEGIN;
ALTER TABLE public.post DROP COLUMN IF EXISTS keywords;
COMMIT;
