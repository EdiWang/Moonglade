# Post editor delivery plan and progress

## Resume here

**Current state** — B1 accepted and committed. B2 implemented and verified on `d2dce819d`, awaiting owner acceptance. B3–B13 pending.

**Next action** — Wait for B2 acceptance. Address any feedback and reverify. After acceptance, update this tracker and commit only B2 locally. Wait for the owner to start B3.

**Blockers** — None for B2. Resolve the B3 storage and validation decisions before implementation.

This is the current source of truth for the Moonglade **post** editor at `/admin/post/edit/{id?}`. Independent pages use a separate editor. Keep this file in English. Replace stale status, evidence and decisions in place. Keep only the current contract, remaining questions, current results and next action. Exclude conversation transcripts, rejected options, discussion history, credentials and article bodies.

### Working agreement

1. Start each session at the Moonglade repository root. Read [AGENTS.md](../AGENTS.md), this file and the relevant [engineering reference](agent-reference.md) sections. Check `git status --short`, current branch, HEAD, staged changes and the actual code, callers and tests. Preserve unrelated work. Never use Java or require its tooling.
2. Check the table against Git and the owner's latest instructions. Resume only the authorized batch. Each batch depends on the preceding batch's acceptance and local commit. Ask the owner when authorization or state is unclear.
3. During research and implementation, raise unresolved choices with a recommendation and tradeoffs. Wait for a decision before dependent work. Continue only independent work within the authorized batch. Never decide scope, behavior, architecture, ownership or public contracts on the owner's behalf.
4. Keep one reviewable local commit per batch. Include relevant tests, documentation and this tracker. Update this file on progress, blockers, verification, acceptance and completion. Run the applicable checks below and record actual results. Check `git status --short` before handoff.
5. After verification passes, present the uncommitted diff summary, reproducible acceptance steps, evidence and risks. **Stop for owner acceptance.** If changes are requested, update the batch, rerun affected checks and present it again. A passing test never implies acceptance.
6. Only after explicit owner acceptance, mark the batch accepted, review the exact staged paths and create the local batch commit. Verify it with Git. Record its short SHA in the working tracker and carry that bookkeeping into the next authorized commit. For the last batch use its unique commit subject as the in-file lookup and report the verified SHA at handoff. Avoid self-referencing hashes, silent amendments and extra commits.
7. Stop after each local commit. Wait for explicit authorization to start the next batch. No push, PR, deployment, production change, external service change or package publication is authorized. Planning alone does not authorize a commit.

## Progress

Use separate fields for implementation, verification, owner acceptance and commit. Replace each dash with actual evidence when available. A missing SHA can be reconciled by locating the batch commit containing this file and checking its diff.

| Batch | Deliverable | Work | Checks | Owner | Local commit | Evidence / blocker |
| --- | --- | --- | --- | --- | --- | --- |
| B1 | Schedule and update safety | Complete | Pass | Accepted | `827fb6cae` | [B1 checks](#b1-checks) |
| B2 | New installation defaults | Complete | Pass | Pending | — | [B2 checks](#b2-checks) |
| B3 | Incomplete server drafts | Pending | Unrun | Pending | — | — |
| B4 | Reliable draft autosave | Pending | Unrun | Pending | — | — |
| B5 | Writing workspace | Pending | Unrun | Pending | — | — |
| B6 | Read-only preview | Pending | Unrun | Pending | — | — |
| B7 | Markdown split view and outline | Pending | Unrun | Pending | — | — |
| B8 | Bidirectional conversion | Pending | Unrun | Pending | — | — |
| B9 | Publication review | Pending | Unrun | Pending | — | — |
| B10 | Core acceptance | Pending | Unrun | Pending | — | — |
| B11 | Revision storage and commands | Pending | Unrun | Pending | — | — |
| B12 | Revision workflow | Pending | Unrun | Pending | — | — |
| B13 | Revision isolation and final acceptance | Pending | Unrun | Pending | — | — |

### B1 checks

- Target `ca004d24d` plus B1 working tree changes to EditPost, the form, schedule and main editor modules, five localized resources, frontend tests and documentation. No server or schema changes.
- Pass — `dotnet test --project src/Tests/Moonglade.Web.Tests/Moonglade.Web.Tests.csproj` 970/970, `node --test src/Tests/Moonglade.Web.Tests/JavaScript/*.mjs` 153/153, Web Release publish outside the repo, five resource key checks and `git diff --check`.
- Pass — isolated Production host, fresh PostgreSQL 18, Edge 1440 × 900, English owner, Asia/Taipei. Missing abstract and simulated HTTP 409 preserved options. Cancel, close and Escape restored saved choices. A past time blocked submission. Local 09:00 persisted as 01:00 UTC with feed inclusion off.
- Pass — draft Ctrl+S saved directly. Scheduled Ctrl+S, Meta+S, update and update-and-preview required confirmation. Dismissal sent no request. Each confirmed action sent one write and preview opened the saved article. Immediate publication cleared scheduling. Published update warned about reader impact and stored the confirmed edit.
- Limits — Meta+S simulated on Windows. SQL Server runtime, upgrade and full locale browser coverage unrun for this frontend batch. Scheduled preview writes until B6. Temporary host and database stopped. Local policy blocked removal of the temporary publish directory.

### B2 checks

- Target `d2dce819d` plus the B2 working tree changes to configuration initialization, seed data, startup tests, operations guide and tracker. No upgrade scripts or changes to existing posts.
- Pass — `dotnet test --project` for Moonglade.Setup.Tests 85/85, Moonglade.Configuration.Tests 304/304 and Moonglade.Web.Tests 970/970. Includes missing, partial, invalid and explicit content settings across startup, persisted defaults and editor metadata. Web Release publish and `git diff --check` passed.
- Pass — fresh PostgreSQL 18, isolated Production host, Edge 1440 × 900, English owner. New posts opened in Markdown. Welcome rendered headings, lists, inline code, links with nofollow and a quotation. Changing to HTML immediately affected new posts while Welcome reopened in Markdown. HTML persisted across restart. Switching back immediately opened new posts in Markdown and preserved a saved HTML draft. Database checks confirmed both content types.
- Limits — legacy settings cases exercised in automated tests. Live SQL Server and previous-version upgrades remain for B10. Temporary host and database stopped. Local policy blocked recursive cleanup of the temporary publish directory.

### Evidence format

Keep one concise current result per batch, linked from the table if detailed. Include target HEAD and uncommitted scope or tested commit, commands and counts, provider and install path, browser viewport, culture, role, scenario outcomes, remaining risks and next action. Use Pass, Fail, Blocked, Unrun or N/A with reason. Preserve unresolved failures across handoffs. Record owner acceptance only when given. Keep the resume section synchronized.

## Product contract

- Prioritize Markdown. A new installation defaults to Markdown. Existing sites retain their configured default. Existing posts always reopen in their stored format. Keep HTML rich editing, the existing toolbar and image uploads.
- Default to centered single-column writing. Settings and outline open on demand. Allow personal layout memory. Markdown gets Write, Split and Preview with a navigable outline. HTML gets Write and single-page Preview. Viewing content never changes its format.
- Ordinary drafts autosave to the server by default, with an opt-out. Create a draft automatically only with a meaningful title or nonempty content. Allow incomplete drafts across devices. Never persist article content locally, including recovery copies, browser storage or offline caches. Keep unsynced edits in memory and warn before leaving. Closing the tab or a crash can lose unsynced work.
- Require title, meaningful content, abstract and valid slug for publication and scheduling. Preserve manual English slugs and existing URL rules. Offer explicit use of the opening paragraph as the abstract. Keep schedule choices through validation and correction.
- Until revisions ship, only ordinary drafts autosave. Updating a scheduled or published post requires an explicit action. Ctrl+S opens update confirmation for those states. Preview and conversion review must never publish, reschedule or silently replace a saved version.
- Support real conversion both ways. Prefer fidelity, preserve safe embedded HTML where needed, show differences before confirmation and block unsafe preservation.
- The second milestone is mandatory. Authors must be able to work on unpublished changes to a live post without changing what readers see until an explicit update.
- Deferred scope includes full version history, slash menus, draggable sections, a separate image manager and device simulation. Direct editing inside public themes is outside the approved batches.

## Milestone 1 — Core editor

### B1 — Schedule and update safety

Preserve selected time, scheduling mode and feed choice through validation failures. Give immediate publication, scheduling and updates distinct labels. Handle Ctrl+S and the existing platform equivalent consistently.

Cancel, close and Escape discard pending publication options. Validation and request failures retain them for retry. Both the update button and shortcut require confirmation. Show the saved schedule for scheduled posts and immediate reader impact for published posts. Until B6, label scheduled preview “Update and preview” and require the same confirmation. B6 replaces this transitional action with read-only preview.

**Verify** — Set a future date and change feed inclusion with an empty abstract. Submit, correct the abstract and reopen review. Confirm the same choices, time zone and resulting UTC schedule. Check cancellation, invalid times, draft save, scheduled update and published update. Canceling confirmation must leave storage unchanged. Test the client transitions and affected HTTP paths.

### B2 — New installation defaults

Seed Markdown only on a fresh installation, including the welcome post body and its explicit Markdown content type. Keep the site setting effective on future new posts. Preserve explicit defaults and the HTML fallback for existing sites with an omitted field or a missing or invalid content group. Leave untyped legacy posts and their handling unchanged. Follow the [settings skill](../.agents/skills/moonglade-blog-settings/SKILL.md).

**Verify** — Fresh site, existing explicit HTML and Markdown, partial legacy settings, restart and a settings change without restart. Open saved posts of each format under the opposite default. Check settings tests, metadata responses and rendered editor selection.

### B3 — Incomplete server drafts and publication rules

Separate draft validation from publishability across handlers, HTTP binding and the editor. Check draft lists, Dashboard, Quick Open, direct publication, scheduling, restore and route generation. Prevent bypass through other entry points. Confirm storage representation and any schema or contract changes before implementation.

**Verify** — Save and reopen title-only, body-only, Chinese-title and image-only drafts in a second session without requiring an abstract or slug. Check empty rich-text markup, draft listing and editing. Reject incomplete immediate and scheduled publication from the editor and direct endpoints without public side effects. Complete the fields and publish successfully. Exercise both providers.

### B4 — Reliable server autosave

Enable ordinary draft autosave by default and respect explicit opt-out. Keep manual save, visible saving, saved, unsynced, retry and conflict states. Preserve single-flight writes, edits made during a request, server-assigned identity, slug and concurrency values. Preserve pending tag/category input and IME composition. Agree on timing and retry policy before implementation.

**Verify** — No empty draft on open. Type continuously, pause, edit during a slow save, disable autosave, save manually, disconnect, reconnect and retry. Check duplicate creation after an uncertain response, HTTP 409 in two sessions, leaving with dirty edits and absence of locally persisted content. Scheduled and published items must never autosave.

### B5 — Writing workspace

Build a centered writing surface with top navigation, save state, view controls, settings and primary publication action. Move abstract and metadata into an on-demand panel. Preserve author, language, slug protection, tags, categories, keywords, comments, featured, outdated and AI disclosure controls. Support focus mode and personal layout memory. Confirm layout, preference scope and focus behavior with the owner before building.

**Verify** — At 1440 × 900 and 1920 × 1080 write a long post in both formats, insert code and images, edit all settings, reopen and verify values. Check keyboard access, focus restoration, caret and scroll retention, wide tables, long localized labels, theme contrast and first-use versus remembered layout.

### B6 — Preview without persistence

Render the current unsaved snapshot in both formats, including incomplete, scheduled and published posts. Reuse public rendering rules and isolate preview content from admin controls. Review authorization, antiforgery, caching and rendering boundaries before choosing the preview contract.

**Verify** — Disable autosave to isolate preview. Preview unsaved changes with no post ID and with an existing ID. Compare headings, links, colors, tables, images, code and Mermaid with public rendering. Check access denial, stale responses, preview failure and return to the same caret. Assert no preview-induced save, activity, publication, notifications or public cache changes.

### B7 — Markdown split view and outline

Add live split preview, synchronized scrolling and a collapsible heading outline with navigation and current section indication. Keep HTML single-page preview. Coordinate panel space and remembered layout with B5.

**Verify** — Use a long Markdown fixture with duplicate and nested headings, fenced code containing heading markers, tables, delayed images and diagrams. Navigate, edit headings and scroll both panes without feedback loops or stale output. Check keyboard operation and both viewport widths. Reopen HTML and verify the available views.

### B8 — Bidirectional conversion

Separate format conversion from view selection. Before implementation agree on converter ownership, dependencies, supported elements and fidelity criteria. Compare the original and proposed result, explain differences, preserve safe embedded HTML when needed and block unsafe conversions. Keep the original intact on cancellation, failure or stale review. Coordinate confirmation with autosave and explicit updates.

**Verify** — Test HTML to Markdown and Markdown to HTML with nested lists, links, images and alt text, tables, code languages, colors, Mermaid, custom markup and unsupported structures. Compare rendered semantics and stored source across confirmation, cancellation, failure, save and reopen. Never persist the proposed format before consent.

### B9 — Publication review

Provide a review surface with actionable blocking errors, optional guidance, explicit first-paragraph abstract selection, editable slug and publication summary. Show immediate versus scheduled intent, local time and zone, feed/sitemap selection and the actual final action. Reuse B1 and B3 protections.

**Verify** — Review a Chinese-title draft, supply a manual slug, revise the title, use or replace the suggested abstract, fix missing fields and confirm the chosen schedule survives. Test publish now, schedule, reschedule, cancel, update and duplicate clicks. Verify final URL, timestamp, status, feed behavior and server-adjusted slug.

### B10 — Core acceptance

Run the integrated matrix below for B1–B9. Update durable writing, engineering and acceptance documentation. Demonstrate Markdown authoring end to end and HTML regression coverage. Record remaining limitations, including server-only recovery and explicit live updates. Require owner acceptance of this milestone before proceeding.

## Milestone 2 — Unpublished revisions of live posts

### B11 — Revision storage and commands

**Decision gate** — Before implementation obtain approval for storage, revision ownership and visibility, collaborator permissions, simultaneous edits, autosave, metadata and media scope, concurrency with Quick Edit, deletion, unpublish, restore and scheduling. Agree on API contracts, migration and recovery. Keep full history out of scope.

Support saving, retrieving, discarding and explicitly applying an unpublished revision. Preserve public identity, URL and original publication date under existing rules. Keep readers on the committed live version. Apply changes atomically and run appropriate postcommit effects only after success.

**Verify** — On both providers exercise permissions, stale writes, conflicting live changes, discard, retry, restart and atomic update. Check routes, live content, caches, feeds, search, audit and notification behavior before and after commit. Verify required upgrades and restoration.

### B12 — Revision workflow

Expose live and unpublished state clearly. Support resuming, editing, previewing, discarding and publishing an update. Apply the approved B11 rules to shortcuts, confirmation and conflict handling. Keep scheduled behavior distinct.

**Verify** — Edit in one authorized session, resume in another, check a public session throughout, cancel and confirm discard, then publish an update. Exercise both formats, concurrent modification, denied access and interrupted requests. Verify the displayed state matches committed data.

### B13 — Isolation and final acceptance

Repeat the integrated matrix for the final revision. Compare direct public URLs, lists, search, category and tag views, feeds, sitemap and warmed caches before revision, after save, after discard and after explicit publication. Verify original publication date, URL stability, notification behavior and absence of draft leakage. Complete durable documentation and record owner acceptance and commit state.

## Implementation map and verification

- Start with [EditPost](../src/Moonglade.Web/Pages/Admin/EditPost.cshtml), its scoped CSS and [admin.editpost.mjs](../src/Moonglade.Web/wwwroot/js/app/admin.editpost.mjs) plus the editor, form, slug and schedule modules. The Web project consumes Moonglade.Editor.StaticAssets. Confirm any sibling repository work or package changes separately.
- Trace [PostController](../src/Moonglade.Web/Controllers/PostController.cs), [PostEditModel](../src/Moonglade.Features/Post/PostEditModel.cs), Web save orchestration, feature commands including direct PublishPostCommand, PostEntityHelper and shared preview rendering. Preserve HTTP 409 handling, UTC scheduling, authorization, stable URLs and postcommit isolation.
- For each batch run affected projects with `dotnet test --project <project.csproj>` and relevant frontend tests per [test instructions](../src/Tests/README.md#run-tests). Build Web for cross-module or startup changes. Verify presentation in a browser at 1440 CSS pixels or wider. Keep visual and translation assertions out of C# tests. Maintain all five localized resources when text changes.
- For persisted upgrades follow the [database instructions](../database/README.md) and [upgrade skill](../.agents/skills/moonglade-db-upgrade/SKILL.md). Check current script numbering. Include paired idempotent PostgreSQL and SQL Server scripts when required. Verify fresh seeding, upgrade, repeat application, preservation and recovery in disposable databases.
- At B10 and B13 follow [integrated acceptance](../src/Tests/README.md#integrated-acceptance) and the [release skill](../.agents/skills/moonglade-release-acceptance/SKILL.md). Run the full .NET and Node suites, build and publish Web in Release outside the repo, exclude private development settings and use isolated Production hosts, loopback HTTPS, synthetic accounts, separate image roots and local outbound sinks. Clean up only resources created for the run.
- Record four rows per milestone, one each for PostgreSQL fresh, PostgreSQL upgrade, SQL Server fresh and SQL Server upgrade. Include tested revision, prior version where applicable, migration and recovery results, browser journeys, restart checks and any blocked coverage. Missing required evidence keeps the milestone open.
