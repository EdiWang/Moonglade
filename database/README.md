# Database Migration Scripts

All future database migration SQL scripts belong in this directory. Administrators run them manually before starting an upgraded application; the application does not execute migration scripts.

## Authoring Rules

- When a task changes the database schema or requires migrating existing persisted data, include the corresponding SQL scripts here alongside the application changes. This rule applies to human developers and AI agents.
- Support both PostgreSQL and SQL Server. Clearly identify each script's database provider, applicable source versions or prerequisites, target release, and execution order.
- Use the next execution number as a filename prefix (for example, `11.upgrade-name.sql`). Use the same number for the corresponding scripts in both provider directories.
- Every script must be idempotent. Running it repeatedly must succeed and leave the same intended schema and data without duplicate objects, duplicate rows, or repeated data transformations.
- Check the relevant schema or data state before making changes. Guard table, column, constraint, and index changes, and ensure data updates do not reapply conversions or overwrite subsequent administrator edits on a rerun.
- Preserve UTC semantics, dependent keys and indexes, and existing data. Use transactions where supported by the operations, and document any transaction restrictions.
- The activity event-key cutover is an explicitly approved exception for legacy activity history only: its guarded one-time transition discards those rows. Reruns against the complete target schema must preserve new history, identity state, and all unrelated data.
- Do not restore the discarded cumulative scripts or introduce an automatic migration runner.

## Verification and Execution

Administrators apply the required SQL scripts directly. AI agents verify migration changes with temporary scripts or fixtures in disposable databases and remove those artifacts when finished.

1. Back up the database. When verifying a migration change, use a representative restored pre-upgrade database for each target provider.
2. During migration verification, check the intended schema and data changes, then run the same script again. Both runs must succeed. The second run must preserve the resulting schema and data.
3. Have an administrator apply the required scripts before starting the upgraded application. Use backup restoration if rollback is needed.

## Upgrade Order

Apply only the upgrades needed for your current schema and target release, in numerical order. Fresh installations skip these scripts.

### Upgrade to 16.10.0 (10)

For the standard 16.9.0 schema or the earlier GUID category schema, run [PostgreSQL script 10](PostgreSql/10.upgrade-to-16.10.0.sql) or [SQL Server script 10](SqlServer/10.upgrade-to-16.10.0.sql). This file replaces scripts 1 through 10. If you completed only some of those scripts, run the entire file. If you already completed the former script 10 or have 16.10.0 or later, skip it.

1. Stop every host, back up the database and rehearse on a restored copy. **Step 3 discards legacy activity history. Step 7 removes legacy local credentials.** Keep access restricted until any required [owner setup](../README.md#first-run) is complete.
2. Run the file in a dedicated session outside any transaction with an explicit database target. Use `psql -v ON_ERROR_STOP=1 -f` as the table owner or `sqlcmd -b -i` with maintenance rights. SQL Server requires a client that handles `GO` batches. Stop on the first error.
3. Verify category associations and integer IDs starting at 100, PostgreSQL snake_case names, SEO settings, robots.txt, owner email, avatar, Gravatar preference, name and description. Check OIDC and Data Protection storage even for local-only sign-in. Rerun on the rehearsal copy before applying the same upgrade to the stopped deployment.

Each step commits separately. If a step fails, close the failed session, inspect the error and correct the cause before rerunning the file. Earlier committed steps remain in place. For rollback, restore the pre-upgrade backup and matching application together.

### Upgrade to 16.11.0 (11)

For 16.10.0 to 16.11.0, run `11.owner-oidc-binding-only.sql` after the earlier upgrades. It removes the OIDC enable/disable switch. Existing bindings are preserved, including previously disabled bindings, which resume allowing third-party sign-in.

For releases that include the widget composer or collaborator accounts, continue with the applicable upgrades below.

## Widget Region/Order Upgrade (12)

The widget-composer schema requires [PostgreSQL script 12](PostgreSql/12.widget-regions.sql) or [SQL Server script 12](SqlServer/12.widget-regions.sql), after the applicable upgrades through `11.owner-oidc-binding-only.sql`. The source schema has `DisplayOrder` (`display_order`); the target has `Region`/`SortOrder` (`region`/`sort_order`) and a 128-character title column. Fresh installations create the target schema directly.

1. Stop every application host and back up the database. Verify the upgrade on a restored copy before touching the real database.
2. Run script 12 for the configured provider. It uses one transaction and holds the widget table stable throughout conversion. Invalid legacy positions, oversized titles, and incomplete schemas fail instead of being silently repaired.
3. Verify widget identifiers, content, enabled state, creation timestamps, placement, and ordering, then run the script again. A complete target schema is validated without reapplying conversion or overwriting later administrator edits.
4. Start the matching upgraded application. Check `/admin/widgets` and the public sidebar. Deploy the application and schema together; the previous binary cannot use the new columns.

Conversion maps `[-30,-21]` to `BeforeProfile`, `[-20,-11]` to `BeforeTags`, `[-10,-1]` to `BeforeCategories`, and `[0,999]` to `AfterCategories`. Within each region it assigns zero-based positions ordered by original DisplayOrder, CreatedTimeUtc, then ordinal lowercase canonical GUID string. IDs, content, titles, enabled flags, and UTC metadata are preserved. Empty legacy collections are supported. Subsequent positions are nonnegative integers, without the former numeric-band capacity.

If validation fails, inspect the reported schema or safe widget identifier before retrying; do not manually delete columns or fabricate replacement positions. If PostgreSQL reports an error inside the script transaction, issue `ROLLBACK` or close that session before inspecting or retrying; do not leave an aborted transaction open. For rollback, keep all hosts stopped, restore the pre-upgrade backup, and restore its matching application version. Reverting the application binary alone is insufficient. There is no automatic migration runner or reverse conversion.

## Unified Account Upgrade (13)

Run [PostgreSQL script 13](PostgreSql/13.unified-accounts.sql) or [SQL Server script 13](SqlServer/13.unified-accounts.sql) after the applicable upgrades through script 12. Fresh installations create the unified schema directly.

1. Stop every application host, including replicas and background workers. Take a pre-upgrade database backup with the Data Protection key table, and preserve the deployment configuration and image storage. Rehearse the migration and rollback on a restored copy using the matching previous and new application versions.
2. On the restored copy, run script 13 for the configured provider. It renames the account table and adds collaborator account state and nullable activity actor IDs. An existing owner keeps the same ID and becomes slot 1. The OIDC foreign key, owner credentials, avatar and profile, activity rows and Data Protection records are preserved. Old activity rows keep their original snapshots.
3. On the rehearsal copy, compare the retained data and run script 13 again. The second run validates the unified schema and preserves account data. Restore the applicable starting backup before rehearsing any earlier script.
4. Apply the scripts to the stopped deployment, then start the matching upgraded application. Verify owner sign-in or pending setup, the public profile and an existing OIDC binding where configured. In Account Settings, check the two available collaborator slots. [Account release checklist](../src/Tests/README.md#owner-account-release-acceptance)

If rollback is needed, stop all upgraded hosts before restoring the pre-upgrade database backup and its matching application version. The old application expects the old owner table. Restoring the backup also reverts database changes made after that backup, including any new collaborator accounts and subsequent content changes.

## Post Deletion Tracking (14)

After script 13, stop all hosts and back up the database. Run [PostgreSQL script 14](PostgreSql/14.post-deletion-tracking.sql) or [SQL Server script 14](SqlServer/14.post-deletion-tracking.sql) before starting the release with post deletion tracking. Fresh installations create both columns directly. Rehearse on a restored copy and rerun to verify that deletion timestamps and account IDs remain intact.

Both fields are nullable. Earlier deletions remain unknown. The account ID has no foreign key so removing a collaborator does not affect recycled posts. If recovery is necessary, stop hosts and restore the backup and matching application.

## Hot Tags Widget (15)

**Scheduled publishing is now always on.** If publishing was paused, review all scheduled posts **before** starting the upgraded application. Return posts that should stay unpublished to drafts or reschedule them using the previous application. Overdue posts can publish as soon as the new worker starts. Script 15 does not change posts.

After script 14, stop all hosts, back up the database and rehearse on a restored copy. Run [PostgreSQL script 15](PostgreSql/15.hot-tags-widget.sql) or [SQL Server script 15](SqlServer/15.hot-tags-widget.sql) before starting the release that replaces the fixed tags sidebar. Fresh installations seed an enabled widget showing up to 10 tags; skip this script.

Verify that the new `HotTags` widget appears last in `BeforeTags`, leaving other widgets intact. `GeneralSettings.hotTagAmount` values 1–20 become the widget count. Zero creates a hidden widget with count 10; a missing field or group means enabled with count 10. The old settings JSON is preserved but no longer controls the widget. An existing `HotTags` widget is left intact. Keep the `Migration15HotTags` record in blog configuration: it marks the conversion, not a runtime setting. Rerun the script to confirm it preserves edits and does not recreate deleted widgets.

Invalid or duplicate counts abort the transaction. On PostgreSQL, roll back the failed transaction before correcting the source and retrying. For recovery, stop all hosts and restore the backup and matching application together; the previous application does not recognize `HotTags`.

## Page Deletion Tracking (16)

After script 15, stop all hosts, back up the database and rehearse on a restored copy. Run [PostgreSQL script 16](PostgreSql/16.page-deletion-tracking.sql) or [SQL Server script 16](SqlServer/16.page-deletion-tracking.sql) before starting the Pages phase 2 release. Skip this script for fresh installations.

The nullable deletion UTC timestamp and account ID remain unknown for historical deletions. There is no account foreign key, so removing a collaborator preserves recycled pages. Check page IDs, slugs, publication status and stylesheet references, then rerun to verify existing deletion metadata is preserved. Incompatible columns abort the transaction; on PostgreSQL roll back or close the failed session before retrying. The old application can read the additive schema but cannot maintain deletion versions. For recovery, stop all hosts and restore the backup and matching application together.

## Unique Page Slugs (17)

After script 16, stop all hosts, back up the database and rehearse on a restored copy. Run [PostgreSQL script 17](PostgreSql/17.page-slug-uniqueness.sql) or [SQL Server script 17](SqlServer/17.page-slug-uniqueness.sql) before starting the release enforcing unique page slugs. Fresh installations create the index directly.

`UX_BlogPage_Slug` covers published, draft and recycled pages. Recycling reserves the address until permanent deletion. Historical NULLs have no address and remain untouched. Duplicate addresses, non-NULL slugs outside `[a-z0-9][a-z0-9-]*` (including uppercase letters or a leading hyphen) or an incompatible index abort the transaction. No URLs are rewritten. On PostgreSQL, roll back or close the failed session. Review affected page IDs with the site owner and resolve conflicts manually before retrying.

Verify the unique index, page IDs, slugs and deletion metadata, then rerun to confirm preservation. The old application can read the schema but may fail on duplicate writes. For rollback, stop all hosts and restore the backup and matching application together.

## Draft Scheduling (18)

After script 17, stop every host and publishing worker, back up the database and rehearse on a restored copy. Run [PostgreSQL script 18](PostgreSql/18.draft-scheduling.sql) or [SQL Server script 18](SqlServer/18.draft-scheduling.sql) before starting the draft scheduling release. Fresh installations skip this script.

This data-only upgrade converts scheduled posts to drafts. Active schedules retain their exact UTC timestamps, including overdue times **eligible for publication when workers restart**. Recycled posts lose their schedules.

Check publication dates, live URLs and deletion metadata. Published posts reserve their UTC day and slug even in the Recycle Bin. For duplicate addresses or stored routes, the live post wins; among recycled copies the lowest canonical GUID wins. Only conflicting recycled copies receive a new slug (up to 119 original characters plus a hyphen and eight hexadecimal characters) and matching `yyyy/M/d/slug` route. Review changed addresses before restarting. Rerun to verify converted rows and later schedule edits remain intact.

A conflicting recycled route without a usable date and slug aborts the transaction. On PostgreSQL, roll back or close the failed session before retrying. The previous application cannot interpret draft schedules correctly. To roll back, stop all hosts and restore the backup and matching application together.

## LiteBus Outbox Storage (19)

After script 18, stop all hosts and workers, back up the database and rehearse on a restored copy. Apply [PostgreSQL script 19](PostgreSql/19.litebus-outbox.sql) or [SQL Server script 19](SqlServer/19.litebus-outbox.sql) before starting the storage release. Fresh installations create the table through EF Core.

Verify that `public.litebus_outbox_messages` or `dbo.LitebusOutboxMessages` has 25 columns, a primary key on `message_id` and four secondary indexes. The SQL Server table uses PascalCase. Its columns retain the names used directly by LiteBus lease SQL. Rerunning the script creates missing indexes and preserves existing messages. Stop and inspect any unexpected pre-existing table or index definition. The scripts do not convert an incompatible table. Close a failed PostgreSQL session or roll back before retrying.

SQL Server script 19 creates new tables with the LiteBus 8.3 column widths. Existing tables keep their original widths until script 21.

Script 19 does not move or delete mail. Keep the hosts stopped and continue with script 20 when upgrading to the release without the legacy queue.

## Remove Legacy Email Outbox (20)

After script 19, stop all application instances and workers, back up the database and rehearse on a restored copy. Apply [PostgreSQL script 20](PostgreSql/20.remove-legacy-email-outbox.sql) or [SQL Server script 20](SqlServer/20.remove-legacy-email-outbox.sql) before starting the new Web host. Fresh installations use EF Core and need neither script.

The script requires the LiteBus table and takes an exclusive lock on the old table while checking for rows. It drops only an empty `public.email_outbox_message` or `dbo.EmailOutboxMessage`, including its own indexes. If any row remains, even a sent message, the transaction fails. Roll back or close a failed PostgreSQL session. Review the remaining mail before retrying. There is no automatic migration or purge.

Verify that the old table is gone and that the LiteBus table retains its messages, timestamps and five indexes including the primary key. A rerun with no old table makes no changes. For rollback, stop all instances and restore the pre-upgrade backup before restarting an application that expects the old table. Account for any writes since the backup before restoring.

## LiteBus Outbox Key (21)

After script 20, stop all hosts and workers, back up the database and rehearse on a restored copy. Apply [SQL Server script 21](SqlServer/21.litebus-outbox-key.sql) or [PostgreSQL script 21](PostgreSql/21.litebus-outbox-key.sql) before starting Moonglade with LiteBus 8.3. Fresh installations skip this step.

SQL Server narrows `tenant_id` from `nvarchar(450)` to `nvarchar(256)` and keeps `idempotency_key` at `nvarchar(450)`. The filtered unique index now allows at most 1,412 bytes per key, below the 1,700-byte limit reported in [LiteBus #178](https://github.com/litenova/LiteBus/issues/178). The script locks the table during the change and rolls back if any tenant ID exceeds 512 bytes, including trailing spaces. Review affected messages with the query below and resolve oversized IDs with the producer before retrying. Truncation can merge distinct tenants.

```sql
SELECT message_id, DATALENGTH(tenant_id) AS tenant_bytes
FROM dbo.LitebusOutboxMessages
WHERE DATALENGTH(tenant_id) > 512;
```

PostgreSQL only verifies that both columns remain nullable `text`. On both providers, verify that messages and timestamps are unchanged and the unique index still covers both columns where `idempotency_key IS NOT NULL`. A rerun leaves the target schema and data unchanged. For rollback, restore the backup and matching application together.

## Remove Post Keywords (22)

After script 21, stop all hosts and workers, back up the database and rehearse on a restored copy. Apply [PostgreSQL script 22](PostgreSql/22.remove-post-keywords.sql) or [SQL Server script 22](SqlServer/22.remove-post-keywords.sql) before starting the release without post keywords. Fresh installations skip this script.

**This upgrade permanently deletes all post keywords.** Export posts with the previous version first if you need a separate copy of the search aliases. They are not converted to public tags. Verify that the column is gone and post content, timestamps, tags and category assignments are unchanged. Rerunning the script leaves subsequent edits intact. The previous application requires the column. To roll back, restore the backup and matching application together.

## Remove Legacy Post Abstract Suffix (23)

After script 22 and before starting 17.0, stop all hosts and workers, back up the database and rehearse [PostgreSQL script 23](PostgreSql/23.remove-legacy-abstract-suffix.sql) or [SQL Server script 23](SqlServer/23.remove-legacy-abstract-suffix.sql) on a restored copy. Fresh installations skip this script.

Review matching abstracts first: an intentional ending is indistinguishable from the legacy suffix. The script removes exactly one final non-breaking space plus ellipsis (U+00A0 U+2026) from each matching post, including drafts and recycled posts. Verify that internal occurrences, ordinary spaces, other ellipses and timestamps are unchanged. Keep the `Moonglade:23` marker in the PostgreSQL column comment or SQL Server column extended property so reruns preserve subsequent edits. To undo the cleanup, restore the backup with the matching application.
