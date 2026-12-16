# Email delivery with LiteBus Outbox

Replace Moonglade's database queue and worker with LiteBus Outbox to reduce the code and tests Moonglade maintains. Keep email policy, message content and SMTP delivery in Moonglade.Email. This file is the current execution plan and handoff for any agent continuing the work.

## Current state

- **Next action** — Obtain owner acceptance of B1 before committing locally. B2 requires separate authorization.
- **Active work and blockers** — B1 complete with no open design decisions. One of six batches implemented, none accepted.
- **Runtime** — The existing email queue and worker remain active. No LiteBus Outbox processor is registered.

| Batch | Depends on | Work | Verification evidence | Owner acceptance | Local commit |
| --- | --- | --- | --- | --- | --- |
| B1 · Integration feasibility | Owner start | Complete | Web build clean, Email 111/111, Web 1003/1003, Setup 85/85. See B1 evidence below. | Pending | — |
| B2 · Database storage | B1 | Pending | Unrun | Pending | — |
| B3 · Email dispatcher | B2 | Pending | Unrun | Pending | — |
| B4 · Switch delivery | B3 | Pending | Unrun | Pending | — |
| B5 · Remove legacy infrastructure | B4 | Pending | Unrun | Pending | — |
| B6 · Integrated acceptance | B5 | Pending | Unrun | Pending | — |

## How to resume and maintain this file

1. Work from the repository root. Read [AGENTS.md](../AGENTS.md), check `git status --short` and recent local commits, then compare the table with the actual files. Preserve unrelated edits. Never infer acceptance from a passing test or infer permission to start from a completed dependency.
2. Confirm the authorized batch. Keep each batch buildable, runnable and independently reviewable. For material uncertainties, ask the owner in plain language, give a concrete example of the user-visible effect, explain the options and recommend one. Wait for the decision before proceeding with dependent work. Continue unrelated checks. Use clear English technical terms and avoid jargon.
3. Update the current state and the affected row **at every batch completion**, before handing off for acceptance. Record actual test counts, database and browser results where applicable, outstanding failures, skipped checks and the next action. If interrupted, record the exact resume point and any unresolved decision. Keep only current facts and concise evidence. Replace obsolete text and remove resolved questions. Omit conversations, discussion history and secrets.
4. Report the changes and verification to the owner. After explicit acceptance, include the updated tracker in the local batch commit. Record its short hash once available in the working copy for the next update. Keep the hash of the final commit discoverable by its subject via Git if needed. Wait for explicit authorization before starting the next batch. Do not push, deploy or change production data.
5. Follow the repository's skill instructions for each batch, especially database upgrades, settings and integrated acceptance. Update durable documentation with each behavior change. Check `git status --short` before finishing.

## Approved scope

- Use LiteBus 8.0.0 Outbox and its EF Core storage for PostgreSQL and SQL Server. Run inside the Web host. No external broker or separate worker service.
- **Use native LiteBus configuration exclusively for Outbox.** Remove `Email:OutboxWorker`, its binding, validator and examples when switching. No aliases, translation layer or duplicate options model. Keep SMTP configuration and blog notification preferences. Document the actual native settings, defaults and upgrade steps.
- **Enable native LiteBus cleanup.** Retain successful deliveries for **30 days by default**, configurable through the native retention option. Keep dead letters for manual handling indefinitely. Protect pending, leased and retryable messages regardless of age. Do not add a cleanup worker or dead-letter purge.
- The legacy Outbox is assumed empty at cutover. Breaking changes to the Outbox schema, message format and configuration are allowed. No data copy, replay, dual writes, compatibility reader or runtime switch. Preserve all unrelated data and all new LiteBus messages on upgrade reruns.
- Keep existing HTTP contracts, admin experience and post-commit notification timing. Do not move enqueue into the business transaction. A crash after saving a comment but before enqueue can still lose a notification. SMTP remains at least once after enqueue. Interruption after SMTP accepts a message can cause a duplicate.
- No new management UI, unrelated background jobs or general-purpose messaging abstraction.

## Integration decisions

- **Dispatcher.** Register a stateless singleton through `IOutboxDispatcherModule`. Inject the existing singleton MessageBuilder, IEmailDispatcher, EmailSettings and IBlogConfig. Read the current display name and construct fresh delivery settings and message objects per attempt. Never mutate shared settings or cache recipients or payloads.
- **Storage.** Reuse the BlogDbContext model. Implement `IOutboxDbContext`, configure the LiteBus entity after provider conventions, and use the same schema and table names for mapping and leasing. Register a factory for each concrete provider context and preserve one scoped BlogDbContext per request. The store creates an independent instance per operation. Use the existing fresh-install path.
- **Processing.** Set native `BatchSize=5`, `LeaseDuration=00:05:00`, `DispatcherConcurrency=1`, host `PollInterval=00:00:30` and `UseAdaptivePolling=false`. Set `Retry.MaxAttempts=3`, `InitialDelay=00:01:00`, `MaxDelay=01:00:00`, exponential backoff and `UseJitter=false` under Retry. Supply the permanent failure classifier in code. Keep the native lease heartbeat. These values preserve the email parameters without depending on LiteBus defaults.
- **Cleanup.** Call `EnableCleanup` and bind `OutboxCleanupHostOptions`. Set `Retention=30.00:00:00` explicitly because the library default is null. The default `Interval` is one hour. Only Published rows older than the cutoff qualify, using PublishedAt with CreatedAt as fallback. DeadLetteredAt does not trigger cleanup. Document the final configuration section paths in B4.
- **Pause.** Use `IOutboxProcessorControl` before the host starts processing and on notification setting changes. Pause waits for the current pass. In B4 verify a change during an active batch, invalid SMTP at startup and resumption after restoring the display name. Avoid waiting on a pause from inside the same dispatch pass.

## Code and behavior to preserve

Start with [Web registration](../src/Moonglade.Web/Extensions/ServiceCollectionExtensions.cs), [Email registration](../src/Moonglade.Email/ServiceCollectionExtensions.cs), [Email sources](../src/Moonglade.Email/), [database initialization](../src/Moonglade.Setup/StartUpInitializer.cs) and [email operations](operations.md#email-notifications). Check the concrete provider registrations under `src/Moonglade.Data.PostgreSql` and `src/Moonglade.Data.SqlServer`. Recheck package versions and the [LiteBus EF Core adapter](https://litebus.io/docs/integrations/outbox-ef-core-storage) against installed APIs.

- Existing entry points are CommentEvent, CommentReplyEvent, MentionEvent and TestEmailEvent. Preserve eligibility checks, owner lookup, missing-profile behavior, content encoding and template selection. Capture recipients and prepared content at enqueue. The event's settings snapshot can be excluded from JSON. Persist the validated EmailNotification data required for delivery, never the full settings snapshot.
- Keep Edi.TemplateEmail, MessageBuilder, SMTP delivery and EmailDeliveryFailureClassifier. Read the current sender display name for each attempt. With a blank name, pause before claiming and resume when saved. Disabled or invalid SMTP leaves the site online, blocks new mail and test sends, and keeps queued messages pending until valid startup configuration is applied.
- Send separately to each recipient. Full success completes the message. Partial success logs a warning and completes it so successful recipients do not receive a retry. Invalid payloads and all-permanent failures go to dead letter. If all recipients fail and any failure is transient, retry up to the limit. Treat unknown delivery errors as transient and respect cancellation.

## Batch specifications

### B1 · Integration feasibility

- [x] Baseline at `0add69e3e` and after references: Web build with zero warnings or errors, Email 111, Web 1003 and Setup 85 passed with no skips. .NET 10 target, SDK 11.0.101, EF Core and SQL Server 10.0.16, Npgsql EF 10.0.4. No provider version change.
- [x] B6 comparison baseline including blank lines: 15 production files, 778 lines (Email/Core `*Outbox*.cs` and `*EmailNotification*.cs`, Data/Entities and Data/Configurations `EmailOutbox*.cs`). Four test files, 733 lines (Email.Tests/Outbox and Configuration/`*Outbox*.cs`). Count replacement files and report changes in shared files separately.
- [x] Email directly references LiteBus.Outbox 8.0.0, previously transitive. Data references LiteBus.Outbox.Storage.EntityFrameworkCore 8.0.0. The Web assets graph gained only that adapter and LiteBus.Storage.EntityFrameworkCore 8.0.0.
- [x] Isolated .NET host with a copy of AddMoongladeLiteBus registration, SQLite EF storage and synthetic dispatcher. Paused startup left attempts at zero. Resume published a successful message and dead-lettered a permanent failure on attempt one. Transient failures scheduled 60 and 120 seconds, then dead-lettered on attempt three. The probe advanced due times and used a short poll interval. Native options binding and the one-hour retry cap passed.
- [x] Native cleanup deleted a 31-day-old publication and kept a 10-day-old publication created 60 days ago. A seven-day override removed both. Old dead letters and all three unfinished states survived both runs.
- [x] With scope validation enabled, the host resolves IOutboxDispatcher from the root provider at startup. A scoped dispatcher fails startup. A singleton resolved the real Moonglade email dependencies and ran the synthetic dispatch checks without calling SMTP.
- [x] Factory prototypes generated PostgreSQL and SQL Server create scripts offline with the blog and LiteBus tables. Factory instances differed from request instances. A second independent SQLite context skipped schema creation after blog initialization. Actual provider installation, upgrade and contention tests belong to B2. No SMTP, browser or production checks in B1.

### B2 · Database storage

- [ ] Implement the approved EF Core model, factory and provider registrations. Check raw lease SQL against actual schema names, tables, indexes, column types and UTC handling. Verify fresh creation and seeding. Leave the legacy table and worker operational. Keep the new consumer inactive.
- [ ] Follow [database upgrade rules](../database/README.md). Add paired manual, idempotent creation scripts using the next available matching number. Update the upgrade order. Administrators apply scripts before startup.
- [ ] On disposable PostgreSQL and SQL Server databases, verify clean installation, upgrade, a second script run preserving newly inserted messages, enqueue, exclusive concurrent claims, completion and expired lease recovery. Check unrelated data. Keep migration fixtures outside the repository and remove them afterward.

### B3 · Email dispatcher

- [ ] Extract delivery logic from EmailOutboxMessageProcessor into a stateless singleton email dispatcher implementing the LiteBus contract. Reuse validation, recipient parsing, template generation and SMTP classification. Delegate state changes, attempt counts, timing and leases to LiteBus.
- [ ] Test serialization and all four message types, invalid payloads without SMTP calls, partial and total failures, unknown failures, cancellation, sender refresh and retry exhaustion. Verify the actual processor interprets dispatcher results correctly. Keep the existing production path active until B4.

### B4 · Switch delivery

- [ ] Switch all four enqueue paths and activate one LiteBus processor in the same batch. Disable legacy worker registration. Enable native cleanup with the approved settings. Remove legacy configuration binding and validation, update appsettings examples and document the breaking configuration change in [operations](operations.md).
- [ ] Verify the real Web host, notification settings, comment and reply HTTP behavior, mention delivery and admin test mail. Confirm disabled notifications produce no messages, invalid SMTP does not prevent startup, a missing sender name consumes no attempts, and restoring the name resumes delivery. Restart with pending mail and confirm delivery through the new store only.
- [ ] Verify with a local SMTP sink and the admin browser at 1440 CSS pixels or wider. Run Email and Web tests. Report the cutover state before removing the old schema.

### B5 · Remove legacy infrastructure

- [ ] Remove DbEmailNotificationQueue, EmailOutboxWorker, EmailOutboxMessageProcessor, obsolete store and processor interfaces, claim/failure/message records, legacy options, EF entity, status, mapping and DbSet. Remove unused registrations, wrappers and test fixtures. Keep business and integration coverage.
- [ ] Add the next paired idempotent scripts to drop only the empty legacy Outbox structure. Update the upgrade order. Verify fresh databases contain only the new Outbox and both upgrade paths preserve new messages and unrelated data on reruns.
- [ ] Verify the build and affected tests. Measure the remaining code and confirm there is no parallel state machine, compatibility configuration or custom cleanup loop.

### B6 · Integrated acceptance

- [ ] Repeat clean installation and the complete upgrade sequence on both providers, including reruns. Verify all four mail paths with an isolated SMTP service. Never send acceptance mail to real recipients.
- [ ] Exercise temporary outage and recovery, permanent rejection, malformed payloads, exhausted attempts, invalid startup settings, shutdown during delivery, restart and competing processors. Verify lease recovery without promising exactly-once SMTP.
- [ ] Test native cleanup with the 30-day default and a configured override. Verify that only expired successful deliveries are removed. Older dead letters, pending, leased and retryable mail must survive both runs.
- [ ] Reconcile [engineering guidance](agent-reference.md), operations, database instructions and [test documentation](../src/Tests/README.md). Report measured changes in production and test code, files, dependencies and deployment requirements. Record remaining risks and unverified scenarios before final acceptance.

## Verification entry points

Run from the repository root. Use the affected suites for each batch and build Web for registration or cross-project changes. Inspect Email tests under Configuration, Notifications, Delivery and Outbox, plus Web controller, settings, hosting and shared store tests. Use Setup tests for initialization changes.

```powershell
dotnet build src/Moonglade.Web/Moonglade.Web.csproj
dotnet test --project src/Tests/Moonglade.Email.Tests/Moonglade.Email.Tests.csproj
dotnet test --project src/Tests/Moonglade.Web.Tests/Moonglade.Web.Tests.csproj
dotnet test --project src/Tests/Moonglade.Setup.Tests/Moonglade.Setup.Tests.csproj
```

Record database, browser and SMTP evidence separately from unit tests. Keep private development settings, credentials, message bodies and recipient addresses out of the tracker.
