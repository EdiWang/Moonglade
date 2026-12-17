# Email delivery with LiteBus Outbox

Replace Moonglade's database queue and worker with LiteBus Outbox to reduce the code and tests Moonglade maintains. Keep email policy, message content and SMTP delivery in Moonglade.Email. This file is the current execution plan and handoff for any agent continuing the work.

## Current state

- **Next action** — Wait for B6 acceptance before committing the final documentation.
- **Active work and blockers** — B6 verification complete. Development PostgreSQL is upgraded through script 20. No deployment performed.
- **Runtime** — All four notifications use LiteBus. Native cleanup is enabled. The processor starts only with available SMTP. Fresh installations create only the LiteBus queue. Existing databases use script 20 after script 19.

| Batch | Depends on | Work | Verification evidence | Owner acceptance | Local commit |
| --- | --- | --- | --- | --- | --- |
| B1 · Integration feasibility | Owner start | Complete | Web build clean, Email 111/111, Web 1003/1003, Setup 85/85 | Commit present | `9fa74bff8` |
| B1.1 · Native event dispatch and comment isolation | B1 | Complete | LiteBus 8.1.0, Web build clean, solution 2469/2469, isolated dispatch passed | Accepted | `33defe6cd` |
| B2 · Database storage | B1.1 | Complete | Web build clean, solution 2471/2471, both providers tested | Accepted | `59030b268` |
| B3 · Typed email events and handlers | B2 | Complete | Web build clean, Email 117/117, solution 2477/2477 | Accepted | `b668ae217` |
| B4 · Switch delivery | B3 | Complete | Solution 2482/2482, PostgreSQL, Edge and Mailpit passed | Accepted | `ef9633f25` |
| B5 · Remove legacy infrastructure | B4 | Complete | Solution 2448/2448, fresh installs and script 20 verified on both providers | Accepted | `9506f21ae` |
| B6 · Integrated acceptance | B5 | Complete | .NET 2448/2448, Node 181/181, four isolated Release scenarios passed | Pending | — |

## How to resume and maintain this file

1. Work from the repository root. Read [AGENTS.md](../AGENTS.md), check `git status --short` and recent local commits, then compare the table with the actual files. Preserve unrelated edits. Never infer acceptance from a passing test or infer permission to start from a completed dependency.
2. Confirm the authorized batch. Keep each batch buildable, runnable and independently reviewable. For material uncertainties, ask the owner in plain language, give a concrete example of the user-visible effect, explain the options and recommend one. Wait for the decision before proceeding with dependent work. Continue unrelated checks. Use clear English technical terms and avoid jargon.
3. Update the current state and the affected row **at every batch completion**, before handing off for acceptance. Record actual test counts, database and browser results where applicable, outstanding failures, skipped checks and the next action. If interrupted, record the exact resume point and any unresolved decision. Keep only current facts and concise evidence. Replace obsolete text and remove resolved questions. Omit conversations, discussion history and secrets.
4. Report the changes and verification to the owner. After explicit acceptance, include the updated tracker in the local batch commit. Record its short hash once available in the working copy for the next update. Keep the hash of the final commit discoverable by its subject via Git if needed. Wait for explicit authorization before starting the next batch. Do not push, deploy or change production data.
5. Follow the repository's skill instructions for each batch, especially database upgrades, settings and integrated acceptance. Update durable documentation with each behavior change. Check `git status --short` before finishing.

## Approved scope

- Use LiteBus 8.1.0 Outbox and its EF Core storage for PostgreSQL and SQL Server. Run inside the Web host. No external broker or separate worker service.
- **Use native LiteBus configuration exclusively for Outbox.** Remove `Email:OutboxWorker`, its binding, validator and examples when switching. No aliases, translation layer or duplicate options model. Keep SMTP configuration and blog notification preferences. Document the actual native settings, defaults and upgrade steps.
- **Enable native LiteBus cleanup.** Retain successful deliveries for **30 days by default**, configurable through the native retention option. Keep dead letters for manual handling indefinitely. Protect pending, leased and retryable messages regardless of age. Do not add a cleanup worker or dead-letter purge.
- Script 20 requires an empty legacy Outbox at cutover. Breaking changes to the Outbox schema, message format and configuration are allowed. No data copy, replay, dual writes, compatibility reader or runtime switch. Preserve all unrelated data and all new LiteBus messages on upgrade reruns.
- **Comment submission takes priority over notification delivery.** Commit the comment first. Attempt notification preparation and `IOutbox.EnqueueAsync` in a separate unit of work after commit. Keep failures inside the notification error boundary, log the comment ID and return the normal success response with the correct moderation state. A failed enqueue or crash in this window can lose the notification. Never enlist email in the comment transaction, use `ITransactionalOutbox` for email or install an email staging interceptor. Preserve post-commit timing for replies and mentions. After enqueue, delivery is at least once and interruption after SMTP acceptance can cause a duplicate.
- No new management UI, unrelated background jobs or general-purpose messaging abstraction.

## Integration decisions

- **Dispatch.** Use [LiteBus.Outbox.Dispatch.InProcess](https://litebus.io/docs/catalog/dispatch/outbox-in-process) 8.1.0 with `UseInProcessDispatch()` and the default required-handler check. Register stable contract names and versions for four typed email request events. Use one `IEventHandler<T>` per type. Keep request-side events distinct from durable events so delivery cannot enqueue itself. No custom Outbox dispatcher, generic queue wrapper, string routing or nested JSON.
- **Recipients and sender.** Persist one typed event per recipient with the prepared content and sender display name captured at enqueue. Each address has independent attempts and results. A blank display name blocks new mail including test sends. Renaming or clearing it leaves queued messages deliverable with their saved name. Never persist the settings snapshot or SMTP credentials.
- **Storage.** Reuse the BlogDbContext model. Implement `IOutboxDbContext`, configure the LiteBus entity after provider conventions, and use the same schema and table names for mapping and leasing. Register a factory for each concrete provider context and preserve one scoped BlogDbContext per request. The store creates an independent instance per operation. Use the existing fresh-install path. SQL Server uses `dbo.LitebusOutboxMessages` and PostgreSQL uses `public.litebus_outbox_messages`. Preserve the column names required by native LiteBus lease SQL.
- **Processing.** Configure host `PollInterval=00:00:30`, `Retry.MaxAttempts=3` and `Retry.InitialDelay=00:01:00`. Keep native defaults for batch size, lease, heartbeat, concurrency, adaptive polling, exponential backoff, jitter and maximum delay. Classify permanent SMTP errors through the exception wrapped by LiteBus. Retry timing varies around the configured delays.
- **Cleanup.** Call `EnableCleanup` and bind `OutboxCleanupHostOptions`. Set `Retention=30.00:00:00` explicitly because the library default is null. The default `Interval` is one hour. Only Published rows older than the cutoff qualify, using PublishedAt with CreatedAt as fallback. DeadLetteredAt does not trigger cleanup. Bind `LiteBus:Outbox:Cleanup`, `LiteBus:Outbox:Host` and `LiteBus:Outbox:Processor` directly to native options.

## Code and behavior to preserve

Start with [Web registration](../src/Moonglade.Web/Extensions/ServiceCollectionExtensions.cs), [Email registration](../src/Moonglade.Email/ServiceCollectionExtensions.cs), [Email sources](../src/Moonglade.Email/), [database initialization](../src/Moonglade.Setup/StartUpInitializer.cs) and [email operations](operations.md#email-notifications). Check the concrete provider registrations under `src/Moonglade.Data.PostgreSql` and `src/Moonglade.Data.SqlServer`. Recheck package versions and the [LiteBus EF Core adapter](https://litebus.io/docs/integrations/outbox-ef-core-storage) against installed APIs.

- Existing entry points are CommentEvent, CommentReplyEvent, MentionEvent and TestEmailEvent. Preserve eligibility checks, owner lookup, missing-profile behavior, content encoding and template selection.
- Keep Edi.TemplateEmail, MessageBuilder, SMTP delivery and EmailDeliveryFailureClassifier. Use fresh per-attempt email settings with the saved display name and current host SMTP configuration. Disabled or invalid SMTP leaves the site online, blocks new mail and test sends, and keeps queued messages pending until valid startup configuration is applied. Do not pause the processor on display-name changes.
- Invalid payloads and permanent failures go to dead letter. Treat unknown delivery errors as transient and respect cancellation.

## Batch specifications

### B1 · Integration feasibility

- [x] Baseline at `0add69e3e` and after references: Web build with zero warnings or errors, Email 111, Web 1003 and Setup 85 passed with no skips. .NET 10 target, SDK 11.0.101, EF Core and SQL Server 10.0.16, Npgsql EF 10.0.4. No provider version change.
- [x] B6 comparison baseline including blank lines: 15 production files, 778 lines (Email/Core `*Outbox*.cs` and `*EmailNotification*.cs`, Data/Entities and Data/Configurations `EmailOutbox*.cs`). Four test files, 733 lines (Email.Tests/Outbox and Configuration/`*Outbox*.cs`). Count replacement files and report changes in shared files separately.
- [x] Email references LiteBus.Outbox. Data references LiteBus and LiteBus.Outbox.Storage.EntityFrameworkCore. Web references LiteBus.Extensions.Microsoft.DependencyInjection and LiteBus.Outbox.Dispatch.InProcess.
- [x] Isolated .NET host with SQLite EF storage verified native options binding, retry scheduling and dead-letter handling on attempt three using accelerated due times.
- [x] Native cleanup deleted a 31-day-old publication and kept a 10-day-old publication created 60 days ago. A seven-day override removed both. Old dead letters and all three unfinished states survived both runs.
- [x] Factory prototypes generated PostgreSQL and SQL Server create scripts offline with the blog and LiteBus tables. Factory instances differed from request instances. A second independent SQLite context skipped schema creation after blog initialization. Actual provider installation, upgrade and contention tests belong to B2. No SMTP, browser or production checks in B1.

### B1.1 · Native event dispatch and comment isolation

- [x] All five direct references and all 29 distinct LiteBus packages resolved across the solution use [8.1.0](https://github.com/litenova/LiteBus/releases/tag/v8.1.0). In a temporary .NET 10 host with scope validation and SQLite, a versioned typed event passed through IOutbox and the official dispatcher to an event handler. Three separate messages retained the captured display name. Success became Published, a synthetic busy mailbox scheduled a retry and a permanent rejection immediately became DeadLettered. The existing classifier recognized the underlying SmtpCommandException inside LiteBusDispatchException. No SMTP server was contacted.
- [x] In isolated SQLite tests, both IOutboxProcessor.ProcessPendingAsync and OutboxTestHarness.DeliverOneHopAsync produced the same results. A controlled TimeProvider advanced to either side of VisibleAfter without sleeping. No early retry occurred. The third transient failure went to dead letter. After 31 days, the native retention store removed only the successful row and preserved both dead letters.
- [x] Web build passed. All 2469 solution tests passed (zero skipped), including Web 1006/1006 and Email 111/111, with an unrelated CS8602 in DashboardTests.cs. In `CommentControllerTests.Create_WithRealPersistence_SavesCommentIndependentlyOfEmail`, SQLite rejected the current queue insert. For both review modes the controller returned OK, the comment persisted with the expected approval state, the enqueue error was logged and the queue stayed empty.

### B2 · Database storage

- [x] Both provider factories share the request context within a scope and create independent instances for the LiteBus store. The startup empty-database check includes LiteBus messages. Web build passed. All 2471 tests passed, including Setup and Web registration tests. The existing DashboardTests.cs CS8602 warning remains.
- [x] [Script 19](../database/README.md#litebus-outbox-storage-19) verified on disposable PostgreSQL 18.7 and SQL Server 2022 databases. The final SQL Server naming check used a restored seeded fixture with the new table removed. Fresh StartUpInitializer runs seeded one post and eleven settings on each provider. Upgraded and fresh columns and indexes matched. Reruns preserved the blog, settings and new messages. Missing indexes were recreated and invalid tables rejected.
- [x] On both fresh and upgraded databases, exactly one of two competing claims succeeded. A further claim failed before expiry. After expiry a second owner reclaimed the message and persisted Published with UTC timestamps and two attempts. No email worker, SMTP server or browser was needed for these storage checks.
- [x] Development PostgreSQL was backed up and restored in isolation. Script 19 ran twice on the restore and once on the confirmed development database. Verified 25 columns, five indexes including the primary key, zero new messages and unchanged posts, settings and legacy queue contents.

### B3 · Typed email events and handlers

- [x] [EmailRequests.cs](../src/Moonglade.Email/EmailRequests.cs) defines four version 1 contracts and one delivery class implementing the four typed event handler interfaces. Each request captures the display name and one address. Replies use the validated Reply.Email as the single address. Reuse the existing message builder, templates and SMTP settings.
- [x] [EmailRequestTests.cs](../src/Tests/Moonglade.Email.Tests/Outbox/EmailRequestTests.cs) verifies all contracts through SQLite EF storage and the LiteBus 8.1 in-process adapter. Envelopes and stored rows have no tenant or idempotency key, including a 5,000-character comment. Keep the official SQL Server index mapping.
- [x] The isolated test host disables polling, uses OutboxTestHarness to inspect typed payloads and dead letters, and advances a test clock across VisibleAfter. Tests cover independent recipients, sender snapshots across retries, invalid fields, malformed JSON, cancellation, wrapped SMTP failures, recovery and retry exhaustion. The SMTP substitute records rendered mail without sending it.
- [x] Web build passed without warnings. Email passed 117/117 and the solution passed 2477/2477 with no skips. The unrelated DashboardTests.cs CS8602 remains.

### B4 · Switch delivery

- [x] Comment, reply, Webmention and test notifications enqueue typed requests directly through `IOutbox`. Web registers the four contracts, in-process dispatch, permanent failure classifier, one processor when SMTP is available and native cleanup. Only LiteBus owns polling, retries and cleanup. See [operations](operations.md#upgrading-email-delivery) for the breaking configuration change.
- [x] HTTP POST to `/api/comment/{postId}` with a SQLite trigger rejecting LiteBus inserts returned 200 in both review modes. Each request stored exactly one comment with correct approval, logged the failure and queued no email. Normal requests persisted the expected typed payload. Email tests cover replies, mentions, test sends, disabled notifications, blank names and owner changes.
- [x] Edge at 1600 × 1000, isolated PostgreSQL and local Mailpit verified the admin settings and test-send flow. A queued message survived a name change and restart with SMTP port zero, with zero attempts. Restoring SMTP delivered it with the original name. Two subsequent test sends used the updated name. Three messages were published once each and the legacy table stayed empty. A nonnumeric port left the site accessible with a configuration error and test sending disabled. Disabling notifications also disabled test sending.
- [x] Solution passed 2482/2482 with no skips, including Email 118/118 and Web 1011/1011. The existing DashboardTests.cs CS8602 warning remains. Registration tests cover native defaults, overrides, cleanup and processor availability. Script 19 supplies the LiteBus schema.

### B5 · Remove legacy infrastructure

- [x] Removed the old queue, worker, processor, options, EF mapping, startup query, manual JSON routing, distribution lists and obsolete tests. Preserved template identifiers, single-address and payload validation and SMTP failure classification. No parallel queue, retry loop, compatibility binding or custom cleanup remains. Removed the direct Email reference to Data and the Email test dependency on EF InMemory.
- [x] [Script 20](../database/README.md#remove-legacy-email-outbox-20) verified on PostgreSQL 18.7 and SQL Server 2022 using native backups of seeded B4 databases restored into separate targets. Both refused to drop a legacy table containing one row. With empty legacy tables, the first run, plain rerun and rerun after edits preserved the LiteBus message ID, payload, UTC timestamp, updated attempt count, post edits and eleven settings. The B5 Web host started on both upgraded databases.
- [x] Fresh Web initialization on each provider created only the LiteBus queue with five indexes, one seeded post and eleven settings. Temporary hosts, databases and rehearsal files were removed. Web build passed with zero warnings. Setup 85/85, Email 85/85, Web 1011/1011 and solution 2448/2448 passed with no skips.
- [x] Compared with B4, production source and project files decreased by 831 lines net and test source and project files by 862. Email retains 18 C# files (740 lines) and Email tests retain nine (1566 lines), including blank lines.
- [x] Development PostgreSQL backup verified by SHA-256 and isolated restore. After a successful rehearsal, the six authorized successful legacy records were matched under lock and removed in the script 20 transaction. Verified 370 posts, 13 settings, zero LiteBus messages and five LiteBus indexes.

### B6 · Integrated acceptance

- [x] Tested `9506f21ae` on 2026-12-17. The .NET 10 Release Web build passed without warnings. Published Web DLL SHA-256 was `F2F32B5D7F3647FB3FA9E6E7D875993DCE73ECD9E2CF1CD5669B508C7640B74C`. Neither publish directory contained private development settings. All 2448 .NET tests and 181 Node tests passed with no skips. The test build retains the existing DashboardTests.cs CS8602 warning.
- [x] Used Production mode on loopback HTTPS, separate image roots and synthetic identities. Edge ran at 1600 × 1000 CSS pixels in English (US) with light color preference. The SMTP sink was local. The Webmention check published a synthetic verified `MentionEvent` using the Web service registrations and Release assemblies. It covered owner lookup, enqueue, rendering and delivery. No public source fetch, live SMTP provider or production deployment was tested.

| Database | Path | Installation, upgrade and recovery | Browser and local SMTP |
| --- | --- | --- | --- |
| PostgreSQL 18.7 | Fresh | Passed EF creation, seeding, owner setup, readiness and restart | Passed all four notifications |
| PostgreSQL 18.7 | Upgrade | Passed native restore, old host recovery, scripts 19 and 20 twice, readiness and restart | Passed all four notifications |
| SQL Server 2022 | Fresh | Passed EF creation, seeding, owner setup, readiness and restart | Passed all four notifications |
| SQL Server 2022 | Upgrade | Passed native restore, old host recovery, scripts 19 and 20 twice, readiness and restart | Passed all four notifications |

- [x] The pre-19 application `33defe6cd` initialized both source databases. Separate native restores verified old-host access and the upgrade path. Owner sessions survived the upgrade. Each restarted site retained one owner, one post and eleven settings, served CSS and displayed the public comment and reply. Anonymous access to notification settings redirected. A test email, visitor comment and Webmention each reached the owner. The reply reached the visitor. Each successful round had four Published messages with one attempt each.
- [x] On both upgraded providers a temporary trigger rejected only the LiteBus insert. In each review mode an anonymous browser POST returned 200, exactly one matching comment persisted with correct approval, the queue was unchanged and the error was logged. Removed the triggers.
- [x] On both fresh providers invalid SMTP configuration kept the host ready, disabled test sends and left pending mail at zero attempts. An unavailable SMTP endpoint produced one failed attempt. Restoring SMTP delivered the message on attempt two. SMTP 550 and malformed JSON went to dead letter on attempt one. Repeated SMTP 450 went to dead letter on attempt three.
- [x] On both upgraded providers the test stopped the process during SMTP DATA before acceptance. Two restarted instances reclaimed the expired lease and delivered the interrupted message on attempt two. Six additional messages each published once. The sink received seven messages in each run. A crash after SMTP acceptance can still cause duplicates.
- [x] With SMTP disabled on both upgraded providers, default cleanup removed a 31-day-old publication. Seven-day retention also removed a 12-day-old publication. A two-day-old publication and 40-day-old pending, leased, retryable and dead-lettered rows survived both runs. Tests accelerated polling to one second and cleanup to two seconds. Fault tests used a two-second retry delay without jitter. Contention tests used a ten-second lease and two-second heartbeat. Application defaults are unchanged. All B6 temporary hosts, databases and files were removed.

### Maintenance and deployment

Compared with `0add69e3e`, counting C# lines including blanks, the Email project went from 32 files and 1445 lines to 18 files and 740 lines. Email tests went from 13 files and 2209 lines to nine files and 1566 lines. The B1 queue-specific baseline of 15 files and 778 lines is replaced by one 83-line typed contract and handler file. Four queue test files totaling 733 lines are replaced by one 305-line contract suite.

Shared files also changed. The four enqueue handlers lost 15 lines net, Email registration lost six, Web registration gained 37, and provider contexts and registration gained 24. Across all production C# and project files the Outbox batches added 232 lines and removed 929. Test files added 654 and removed 1176. These totals exclude the unrelated editor commit `284b0338d` and exclude SQL, JSON and documentation.

LiteBus 8.1.0 provides the queue, EF storage and in-process dispatch. Durable messaging and hosting test utilities stay in tests. No new deployed service is needed. Apply [scripts 19 and 20](../database/README.md#litebus-outbox-storage-19) in order on existing installations and follow the [configuration and recovery guidance](operations.md#upgrading-email-delivery). Comments survive failed enqueueing, but the notification can be lost. Monitor failures and review dead letters manually.

## Verification entry points

Run from the repository root. Use the affected suites for each batch and build Web for registration or cross-project changes. Inspect Email tests under Configuration, Notifications, Delivery and Outbox, plus Web controller, settings, hosting and shared store tests. Use Setup tests for initialization changes.

```powershell
dotnet build src/Moonglade.Web/Moonglade.Web.csproj
dotnet test --project src/Tests/Moonglade.Email.Tests/Moonglade.Email.Tests.csproj
dotnet test --project src/Tests/Moonglade.Web.Tests/Moonglade.Web.Tests.csproj
dotnet test --project src/Tests/Moonglade.Setup.Tests/Moonglade.Setup.Tests.csproj
```

Record database, browser and SMTP evidence separately from unit tests. Keep private development settings, credentials, message bodies and recipient addresses out of the tracker.
