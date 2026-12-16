# Email delivery with LiteBus Outbox

Replace Moonglade's database queue and worker with LiteBus Outbox to reduce the code and tests Moonglade maintains. Keep email policy, message content and SMTP delivery in Moonglade.Email. This file is the current execution plan and handoff for any agent continuing the work.

## Current state

- **Next action** — Wait for owner authorization to start B1. No implementation, dependency changes, database changes or runtime verification have started.
- **Active work and blockers** — None. Confirm the storage design with the owner during B1.
- **Runtime** — The existing email queue and worker remain active. No LiteBus Outbox processor is registered.

| Batch | Depends on | Work | Verification evidence | Owner acceptance | Local commit |
| --- | --- | --- | --- | --- | --- |
| B1 · Integration feasibility | Owner start | Pending | Unrun | Pending | — |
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
- **Enable native LiteBus cleanup.** Retain successfully delivered messages and dead letters for **30 days by default**. Allow administrators to change the retention period through native LiteBus configuration. Protect pending, leased and retryable messages regardless of age. Do not implement a separate cleanup worker.
- The legacy Outbox is assumed empty at cutover. Breaking changes to the Outbox schema, message format and configuration are allowed. No data copy, replay, dual writes, compatibility reader or runtime switch. Preserve all unrelated data and all new LiteBus messages on upgrade reruns.
- Keep existing HTTP contracts, admin experience and post-commit notification timing. Do not move enqueue into the business transaction. A crash after saving a comment but before enqueue can still lose a notification. SMTP remains at least once after enqueue. Interruption after SMTP accepts a message can cause a duplicate.
- No new management UI, unrelated background jobs or general-purpose messaging abstraction.

## Decisions requiring owner input during B1

- **Storage context.** Verify how a dedicated Outbox context and the existing BlogDbContext would each work with the provider registrations, context factory and fresh installation. A new blog must get both blog and queue tables even if one context creates tables first. Present the simpler verified option and the trade-offs for approval.
- **Behavior differences.** Compare effective native retry, polling, lease and pause behavior with the baseline. If defaults change delivery materially, explain the impact with an example and get a decision. A paused sender must not exhaust attempts while nobody can send mail.

## Code and behavior to preserve

Start with [Web registration](../src/Moonglade.Web/Extensions/ServiceCollectionExtensions.cs), [Email registration](../src/Moonglade.Email/ServiceCollectionExtensions.cs), [Email sources](../src/Moonglade.Email/), [database initialization](../src/Moonglade.Setup/StartUpInitializer.cs) and [email operations](operations.md#email-notifications). Check the concrete provider registrations under `src/Moonglade.Data.PostgreSql` and `src/Moonglade.Data.SqlServer`. Recheck package versions and the [LiteBus EF Core adapter](https://litebus.io/docs/integrations/outbox-ef-core-storage) against installed APIs.

- Existing entry points are CommentEvent, CommentReplyEvent, MentionEvent and TestEmailEvent. Preserve eligibility checks, owner lookup, missing-profile behavior, content encoding and template selection. Capture recipients and prepared content at enqueue. The event's settings snapshot can be excluded from JSON. Persist the validated EmailNotification data required for delivery, never the full settings snapshot.
- Keep Edi.TemplateEmail, MessageBuilder, SMTP delivery and EmailDeliveryFailureClassifier. Read the current sender display name for each attempt. With a blank name, pause before claiming and resume when saved. Disabled or invalid SMTP leaves the site online, blocks new mail and test sends, and keeps queued messages pending until valid startup configuration is applied.
- Send separately to each recipient. Full success completes the message. Partial success logs a warning and completes it so successful recipients do not receive a retry. Invalid payloads and all-permanent failures go to dead letter. If all recipients fail and any failure is transient, retry up to the limit. Treat unknown delivery errors as transient and respect cancellation.
- Legacy defaults for comparison only are five messages per batch, a 30-second poll interval, a 300-second lease, three total attempts and exponential retry delays starting at 60 seconds capped at one hour.

## Batch specifications

### B1 · Integration feasibility

- [ ] Capture baseline build, tests, dependency versions and line/file counts for legacy production and test code. Include the store, processor, worker, options, contracts and EF mappings. Use the same scope for the B6 comparison.
- [ ] Add compatible `LiteBus.Outbox` and `LiteBus.Outbox.Storage.EntityFrameworkCore` references in the owning projects. Verify registration through AddMoongladeLiteBus, scoped dependencies, custom IOutboxDispatcher, permanent failure classification, retry, pause/resume and native cleanup in isolation. Keep experimental code out of the commit.
- [ ] Verify that native cleanup can apply the configurable 30-day default to both successful messages and dead letters. Identify the configuration keys and the timestamp used to calculate age for each state. If the installed version cannot implement this policy, explain the impact and ask the owner before changing it.
- [ ] Resolve the B1 decisions and record approved settings and architecture here. Verify the Web build and affected tests. Keep production delivery unchanged. If integration would duplicate the worker or add substantial maintenance, report the evidence and ask the owner how to proceed.

### B2 · Database storage

- [ ] Implement the approved EF Core model, factory and provider registrations. Check raw lease SQL against actual schema names, tables, indexes, column types and UTC handling. Verify fresh creation and seeding. Leave the legacy table and worker operational. Keep the new consumer inactive.
- [ ] Follow [database upgrade rules](../database/README.md). Add paired manual, idempotent creation scripts using the next available matching number. Update the upgrade order. Administrators apply scripts before startup.
- [ ] On disposable PostgreSQL and SQL Server databases, verify clean installation, upgrade, a second script run preserving newly inserted messages, enqueue, exclusive concurrent claims, completion and expired lease recovery. Check unrelated data. Keep migration fixtures outside the repository and remove them afterward.

### B3 · Email dispatcher

- [ ] Extract delivery logic from EmailOutboxMessageProcessor into a scoped email dispatcher implementing the LiteBus contract. Reuse validation, recipient parsing, template generation and SMTP classification. Delegate state changes, attempt counts, timing and leases to LiteBus.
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
- [ ] Test native cleanup with the 30-day default and a configured override. For both successful messages and dead letters, verify that cleanup removes records older than the effective retention period and keeps newer ones. Verify that pending, leased and retryable mail survives both runs regardless of age.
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
