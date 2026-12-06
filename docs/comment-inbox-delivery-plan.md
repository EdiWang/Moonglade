# Comment Inbox Delivery Plan

## Current status

The two-pane Comment Inbox for `/admin/comments` is approved for staged delivery. Work is on `codex/comment-inbox`. **B0 through B2 are accepted. B3 verification passed and awaits owner acceptance.** B4 is the next batch. The application baseline is `2f67c69df`, with the approved plan present at `84e1dab06`. Recheck the active branch, revision, and working tree before resuming.

## Product requirements

| ID | Requirement and expected behavior |
| --- | --- |
| CI-01 | Keep `/admin/comments` and the admin shell. Replace the full-width cards and inline reply forms with a left list and a right detail pane. The list shows author, a readable excerpt, article context, time, and approval state. The detail pane keeps the full comment, article link when public, chronological reply history, moderation actions, and editor together. Keep email and IP in a disclosure within the detail pane. Keep the existing access for the owner and active content collaborators. |
| CI-02 | Start without a status filter in **All**. Provide **All**, **Unpublished**, and **Approved** views with counts. Status is derived from `IsApproved`. A new comment awaiting review and an approved comment later withdrawn both appear in **Unpublished**. Counts represent all matches across pages for the applied search and non-status filters. Use explicit approval labels and actions. **Unpublish** removes the comment and existing replies from the public article while keeping them in admin history. |
| CI-03 | Provide one case-insensitive substring search over comment author, original comment body, and article title. Any of the three fields may match. Combine the result with the chosen status, exact article ID, and existing advanced filters for username, email, comment content, and date range. Preserve their existing matching and date-boundary behavior, creation-time sorting in either direction, and pagination controls. Show active filters and give the user a way to clear them. The article picker distinguishes same-title posts and filters by ID. |
| CI-04 | Selecting a comment loads its details without leaving the page. Show the first result on initial load when there is one. A public article opens separately so the administrator can return to the list and draft. Show the title with a clear unavailable state for an article that has no public route. Restore useful selection and keyboard focus after list refreshes and mutations. A late list or detail response must never replace a newer result. |
| CI-05 | Keep separate **Approve**, **Unpublish**, **Reply**, and **Delete** actions where applicable. Offer a dedicated multi-select mode. Selections and select-all are limited to the current result page and cleared when its scope changes or multi-select is exited. Batch deletion is the only bulk mutation. Confirmation shows the number of comments, the current-page scope for bulk selection, and that their existing replies are also permanently deleted. Separate the current detail selection from checked delete targets. |
| CI-06 | A comment must be approved before it can receive a reply. Approval and reply are separate actions. Show why the editor is unavailable on an unpublished comment. Enforce the same rule on the server for requests made directly to the existing reply endpoint, including stale clients. Refused replies create no reply, activity event, or notification. An accepted reply preserves the current Markdown, activity, and conditional email-outbox behavior. When the reply may trigger an email, indicate that before sending. A successful save confirms the reply was saved. Email delivery is tracked separately from reply success. |
| CI-07 | Store unsent reply drafts by comment ID in page memory. Preserve them while selecting other comments, changing filters, or paging within the same open page. Warn before reload or page exit while unsent changes exist. Confirmed departure discards the in-memory drafts. Successful reply submission clears only that comment's draft. Preserve drafts on failure or withdrawal and prevent submission while the comment is unapproved. Deleting a comment clears its draft after confirmed deletion. |
| CI-08 | Keep the existing Comments settings page, comment submission and automatic moderation rules, public article and comment URLs, activity categories, and notification configuration. The redesign applies to the built-in Comments management page. The first release uses the existing database model, public routes, and account policies. |

### Example journey

In **All**, search for `Deployment` and narrow to the exact *Deploy a site* article. The left pane shows an unpublished question and two unwanted comments. Open the question and view the article and prior administrative replies. Approve the question, write a reply, switch rows, and return to the draft. Send the reply and verify it on the article. Then enable multi-select, select the two unwanted comments on the current page, review the two-comment confirmation, and delete them. Switching or searching for another page before confirmation clears the old selection. The question and its reply remain visible.

## Implementation boundaries

- **Page and ownership.** Keep Razor Pages, Bootstrap, Alpine.js, and the existing admin assets. Web owns binding, authorization, HTTP outcomes, render data, and dispatch of post-commit effects. `Moonglade.Features/Comment` owns comment operations and rules. Keep both database providers supported. Do not introduce Java, a JDK, or a JRE requirement.
- **Read contract.** Extend `GET /api/comment/list` with optional inbox inputs and additive metadata. Keep legacy requests and their existing fields working without opt-in. Reuse the list response or a request to the same list endpoint to populate the detail pane. Article selection can reuse the admin post search/list capability where it covers the required posts. Keep result rows and counts consistent, add a stable tie-breaker to inbox paging, and test literal wildcard characters and case handling against both providers. Keep advanced filters' existing behavior. Use stored UTC timestamps and the existing browser date-boundary rules. Keep contact information and free-form filter values out of browser address-bar state and avoid recording them in diagnostics or evidence.
- **Approval contract.** `PUT /api/comment/{commentId}/approval/toggle` accepts the optional `isApproved=true` or `isApproved=false` query argument. Requests without it continue toggling. Both return the comment GUID on success. An explicit request for a missing comment returns 404. The inbox always supplies a target. Repeating the same explicit operation with the comment already in that state has no additional effect or activity event. Reconcile the pane from confirmed server state. If a result is ambiguous, refresh before presenting an outcome. Preserve existing approval event keys.
- **Reply contract.** Keep `POST /api/comment/{commentId}/reply` and its successful response. Return a distinct conflict outcome for an existing unapproved comment through the existing HTTP conventions. Map a missing comment to not found and keep replies forbidden while comments are disabled. Enforce approval as part of the reply write so a withdrawal serialized before the reply prevents the save. The supported providers must enforce the same rule against concurrent writes. Publish activity and enqueue eligible email only after the reply commits. Keep pending submit controls disabled and reconcile an unknown outcome before offering a retry that could create duplicates.
- **Rendering and access.** Keep the shared Markdown policy for comment and reply bodies. Render excerpts and other user-authored metadata as text. Protect admin reads and writes through the current content-management policy and antiforgery rules. Use the localization convention and the five resource cultures. Verify focus, keyboard behavior, and layout in the browser at the supported desktop sizes.
- **Change boundaries.** Changes to schema, roles, public URLs, moderation policy beyond the approved reply rule, reply recovery semantics, production data, or external services require an explicit owner decision. If a schema change becomes necessary, stop the affected work for a decision and update the plan. Approved schema changes require paired, idempotent upgrade scripts and disposable rehearsal on both providers.

### Inbox list contract for B2

Continue to use `GET /api/comment/list`. Send `inbox=true` for the unfiltered inbox. A nonblank `search`, a `postId`, or an `isApproved` value also opts in. Use the existing `pageIndex`, `pageSize`, `sortDescending`, `username`, `email`, `commentContent`, `startTimeUtc`, and `endTimeUtc` arguments. Inbox page sizes are 1–100. Send `isApproved=true` for **Approved**, `false` for **Unpublished**, and omit it for **All**. `postId` matches the article GUID. `search` matches a literal, case-insensitive substring in any of the author, stored comment body, or article title. Trim outer whitespace and combine the search with the other filters.

`totalItemCount` and `pageCount` apply to the selected status. `statusCounts.all`, `.approved`, and `.unpublished` apply to all matches across pages with the other filters, independent of the selected status. Rows are ordered by creation time with comment ID as the inbox tie-breaker. An inbox row adds `postId` and, for a public article with a route, `postUrl`. It keeps `postTitle`, sanitized comment and reply HTML, and the existing detail fields. A withdrawn or unpublished article retains its title and ID and has no `postUrl`. Requests without inbox inputs retain their original response shape.

The article picker uses `GET /api/comment/list?articleLookup=true` with optional `articleSearch`, `pageIndex`, and `pageSize`. This mode returns a paged list of articles with comments, including articles unavailable to the public. Search accepts a case-insensitive literal substring of the title or slug. The result contains `id`, `title`, `slug`, and `isPublic` for each article. The UI shows the slug and ID so matching titles can be distinguished.

## Batch sequence

Batches run in order on an implementation branch. B1 through B4 are reviewable branch increments. The inbox becomes a release candidate only after B5. Keep the existing page usable during the data-only batch. B2 retains the existing essential controls during the layout transition. Every batch has its own commit and owner acceptance gate.

| Batch | Deliverable | Tests and acceptance criteria | Commit subject |
| --- | --- | --- | --- |
| **B0 · Baseline** | Verify the execution revision, branch and worktree. Trace the existing management, public rendering, activity, reply and notification paths. Establish isolated fixtures and a verification baseline before edits. | Run existing Features, Web and Node suites and build Web. Record baseline browser observations and any pre-existing failures separately. Identify test-only providers, source schema/revision for upgrade, and the local mail sink for B5. Owner can see the fixtures, known gaps, and what will change. Application logic stays unchanged in this batch. | `Record comment inbox baseline` |
| **B1 · List and filters** | Extend the existing admin list query and response for status counts, quick search, exact article, and linked article metadata. Keep legacy behavior. | Features and Web tests cover combined filters, case-insensitive OR matching, literal wildcard input, status counts across pages, duplicate article titles, stable paging, date boundaries, legacy requests, and admin policy. Exercise new filter queries against disposable PostgreSQL and SQL Server. Build Web. Owner can verify the query results on a known fixture. | `Extend comment listing for the inbox` |
| **B2 · Inbox layout** | Switch `/admin/comments` to the two-pane layout, using B1. Integrate status navigation, filters, selection, details, article context and existing actions. Localize new UI. | Run Node and Web tests, build Web, and check the actual page at 1440 and 1920 CSS pixels. Verify default All, long and empty content, loading and retry, rapid selection, focus and keyboard, light/dark themes, translated labels, public article navigation, and existing controls from the new layout. Owner can review both the reading and browsing flows. | `Build the comment inbox layout` |
| **B3 · Moderation and selection** | Add explicit target-state approval to the existing write route and move the bulk delete flow to dedicated current-page multi-select. Reconcile the active view after writes and protect against unintended selections. | Features, Web and Node tests cover legacy toggle, explicit state and repeat, authorization and antiforgery, activity, a failed or stale operation, page/filter changes, public visibility, reply cascade, and deletion on the final row of a page. Browser-verify single and bulk confirmation, cancel and error paths, and focus after removal. Owner confirms the delete scope is visible before submission. | `Make inbox approval and deletion explicit` |
| **B4 · Replies and drafts** | Enforce prior approval in the reply write and explain it in the pane. Add per-comment draft lifecycle, departure warning, and notification feedback. | Features, Web and Node tests cover direct requests before approval, approval then reply, withdrawal races on both providers, disabled comments, failed writes, draft isolation and cleanup, and post-commit effects with notifications on/off and email present/absent. Use a local sink to verify expected enqueue/delivery. Browser-verify actual unload warning, stale approval, unchanged draft on failure, and public article visibility. Owner completes the approve-then-reply journey. | `Require approval before inbox replies` |
| **B5 · Integrated acceptance** | Rehearse the final release artifact against fresh and existing databases for both providers. Document the owner-facing workflow under Comments in the operations guide and update the tracker. | Run the full .NET and Node suites, build and publish Release, and execute the matrix below on the published artifact. Recheck the whole journey, public routes, roles, audit, and mail. Owner accepts the final evidence and remaining limitations. Deployment is a separate authorization. | `Document and verify comment inbox acceptance` |

### Verification commands

Run from the repository root with a .NET SDK that supports the `net10.0` target. The root `global.json` selects Microsoft.Testing.Platform. Use the [test guide](../src/Tests/README.md#run-tests) for project or solution commands and [Build & Run](../README.md#build--run) for the regular local host.

```powershell
dotnet test --project src/Tests/Moonglade.Features.Tests/Moonglade.Features.Tests.csproj
dotnet test --project src/Tests/Moonglade.Web.Tests/Moonglade.Web.Tests.csproj
node --test src\Tests\Moonglade.Web.Tests\JavaScript\*.mjs
dotnet build src/Moonglade.Web/Moonglade.Web.csproj -c Release
dotnet test --solution src/Moonglade.slnx
$commentInboxPublishDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("moonglade-comment-inbox-" + [guid]::NewGuid().ToString("N"))
dotnet publish src/Moonglade.Web/Moonglade.Web.csproj -c Release --output $commentInboxPublishDirectory
```

Use `TestContext.Current.CancellationToken` in async xUnit tests. Keep presentation and translated wording checks in the browser. For release acceptance, exercise the published artifact in isolated Production-mode hosts with synthetic identities, isolated media roots, loopback HTTPS, test-only connection strings, and a local mail sink. Verify that the publish output excludes the private development override. Reuse the [Moonglade release acceptance workflow](../.agents/skills/moonglade-release-acceptance/SKILL.md). Select a supported previous application revision at B0 and verify recoverable backups before upgrade checks. Apply the repository's documented prerequisite scripts if the selected starting schema requires them. The agreed inbox scope adds no schema script. Preserve the previous-version fixture and verify existing comments, approval states, and replies after app upgrade and restart.

### Integrated acceptance matrix

| Environment | Fresh installation | Representative application upgrade |
| --- | --- | --- |
| PostgreSQL | Unrun | Unrun |
| SQL Server | Unrun | Unrun |

Each cell requires healthy startup and restart, the example journey, public visibility checks, owner and collaborator access, anonymous denial for admin surfaces, expected activity entries and email behavior, and preservation of unrelated content. Upgrade entries also require existing-data and restore evidence. Browser coverage should include current light/dark themes, default English and all five resource cultures, 1440 and 1920 CSS pixels, keyboard controls, long Markdown and reply histories, empty and error states, and unsent drafts. Use synthetic names and content, approved and unpublished comments, replies predating the new approval rule, two posts with the same title, a withdrawn article, and enough results to page. Record the actual coverage per environment. An unrun or blocked required check leaves integrated acceptance open.

### B0 baseline evidence

The clean execution starting point was `84e1dab06`. Only the plan differs from application revision `2f67c69df`. B0 ran on Windows x64 with SDK `11.0.100`, ASP.NET Core runtime `10.0.15`, and Node `26.14.0`.

| Check | Result |
| --- | --- |
| Features tests | 151 passed, 0 failed, 0 skipped. |
| Web tests | 914 passed, 0 failed, 0 skipped. |
| Web Node tests | 92 passed, 0 failed, 0 skipped. |
| Web Release build and baseline publish | Build passed with 0 warnings and 0 errors. Release publish passed. The private development override was absent. |
| Existing Comments page in Edge | Read-only at 1912 × 867 CSS pixels in English and light theme. The host showed 790 comments and a five-row page, with three complete rows above the fold. Two of the five rows included an expanded reply. Approvals used icon styling with no action labels. Article titles had no public link. The filter panel exposed author, email, content, date range, and creation-time sort. It was closed after inspection. No comment actions were submitted. |
| PostgreSQL 18 and SQL Server 2022 Developer | Each disposable database initialized from the published baseline's Production-mode host. Loopback HTTPS `/health/ready` returned 200 for both. Native queries verified the synthetic fixture counts on both providers. |
| Local SMTP sink | Mailpit captured one synthetic SMTP probe on loopback. Product reply enqueue and delivery were outside the B0 smoke check. |

The smoke fixture used the seeded article and three synthetic comments. One was approved, one unpublished comment shared the approved comment's UTC creation timestamp, and one unpublished comment had a historical reply. One synthetic visitor had an email address. These states are reproducible without copying personal data. Extend B1 and B5 fixtures with duplicate-title posts, a withdrawn article, search terms in each of the three fields, literal wildcard characters, and multiple pages. Use independent database, host-port and image roots per test environment. B0 used `postgres:18-alpine`, `mcr.microsoft.com/mssql/server:2022-latest`, and `axllent/mailpit:latest` in local disposable containers. The hosts, test containers, databases, certificate, and scratch files were removed after the check.

Use repository release tag `v16.11.1` (`2c07a3d57`) as the previous application for B5's representative upgrade. It is an ancestor of the baseline. Its provider data projects and database scripts match the B0 source, including scripts 12 and 13. Create the representative fixture from that release on both providers, take and prove a restorable backup, and confirm actual schema before applying any prerequisites. B0 tested readiness and fixture storage only. The B5 install, upgrade, restore, release browser and product notification checks remain unrun.

The baseline application still uses the current boolean approval toggle and allows replies before approval. Replies are only presented publicly when their parent comment is approved. Reply activity and eligible email dispatch follow persistence. Deletion removes the comment and its replies, and the existing list keeps checkbox selections when paging. These behaviors identify the B3 and B4 regression boundaries. There were no failing baseline checks.

### B1 verification evidence

| Check | Result |
| --- | --- |
| Features and Web test projects | Features 153 passed and Web 915 passed, with zero failures or skips. The HTTP tests exercise content-management access, unchanged legacy response fields, optional filters, unavailable article URLs, and invalid inbox paging. Web tests also verify public links under an application path base. |
| Web Release build | Passed with 0 warnings and 0 errors. |
| Disposable PostgreSQL 18 and SQL Server 2022 Developer | The real feature handlers passed the same fixture on both providers. SQL Server used the case-sensitive `Latin1_General_100_CS_AS` collation. The fixture checked literal `%`, `_`, brackets, and backslash, case-insensitive author/body/title matches, exact article identity, inclusive UTC dates, status counts, stable pagination, historical reply projection, and public article metadata. |

On both providers the synthetic wildcard search returned three comments, one from each searchable field. The exact filter on an article with a duplicate title returned two approved and one unpublished comment across its status views. The two approved comments shared a timestamp and appeared on distinct one-item pages. The withdrawn article still resolved by its ID and had no public route. The provider probes ran outside the repository on loopback and the disposable fixtures were removed. This batch changes no Razor views or browser assets. B2 covers the page integration and browser presentation.

### B2 verification evidence

| Check | Result |
| --- | --- |
| Automated tests and build | Features 154 passed, Web 915 passed, and Node 95 passed. Web Release build and publish passed without warnings or errors. Tests cover the protected article lookup, duplicate titles, articles without comments, stale list requests, applied filter isolation, and chronological reply timestamps. |
| Browser presentation | Playwright drove Edge at 1440 × 900 CSS pixels in light mode and 1920 × 1080 in dark mode. The published Release host used loopback HTTPS, a disposable PostgreSQL 18 database, a synthetic owner, and seven synthetic comments. The page was populated and console checks passed except for the intentionally injected 503. Verified the English page and localized search labels in all five resource cultures. Captured light and dark screenshots with synthetic data. |
| Real-data layout follow-up | Verified the CSS correction on the owner's local Edge session without changing comment data. At 1920 CSS pixels the list's scroll width dropped from 579 to 570 pixels, matching its client width. All five status labels and timestamps aligned inside their rows, and the detail content filled the full 1109-pixel pane instead of stopping 181 pixels short. At 1440 × 700, the list and detail had zero horizontal overflow and both retained vertical scrolling. Restored the original viewport and selected comment. |
| Accent color follow-up | Verified computed styles in the owner's local Edge session. The selected row used the active site accent for its edge and a tint for its background. The visitor disclosure label and marker shared an accent-derived color with the keyboard focus outline. Web Release build passed with zero warnings and errors. |
| Reading and filtering | Verified default All with first-result selection, keyboard navigation, focus after changes, article links opening separately, chronological replies, visitor disclosure, exact filtering of the withdrawn article among two with the same title, pagination, page-size focus, and long or empty comments. The newer search stayed selected after an older response arrived. The error state recovered on Retry after the injected 503. |
| Existing moderation controls | Verified approval, withdrawal, reply, cancellation, single deletion and batch deletion through the real endpoints against synthetic comments. Returning focus on cancel and reopening the dialog worked. |
| Article picker on SQL Server 2022 Developer | The real handler passed a separate disposable provider probe with a case-sensitive collation, matching same-title articles with comments, slug search, and withdrawn metadata. |

B2 retained the existing write behavior during the page transition. B4 owns the approve-before-reply server rule and per-comment draft lifecycle. B5 owns the full release, upgrade, notification and recovery matrix.

### B3 verification evidence

| Check | Result |
| --- | --- |
| Automated tests and build | Features 155 passed, Web 916 passed, and Node 98 passed. Web Release build and publish passed with zero warnings and errors. Covered legacy toggle and response, explicit no-op and missing outcomes, antiforgery and authorization, activity records, page-scoped selection, lost responses, and last-page fallback. |
| PostgreSQL 18 and SQL Server 2022 Developer | Real feature handlers passed on both disposable providers. Four concurrent requests for the same target produced one transition and three no-ops for approval and for withdrawal. Verified public comment and reply visibility, preservation of the reply after withdrawal, and selective reply deletion. |
| Browser behavior | Playwright drove Edge at 1440 × 900 CSS pixels against the published Release host on loopback HTTPS, with a disposable PostgreSQL database, a synthetic owner, and six synthetic comments. Verified default unchecked mode, independent detail selection, mixed and full page selection, clearing on scope changes, the confirmation count and permanent reply deletion warning, cancellation and focus, failed and lost response reconciliation, single and bulk deletion, and fallback after deleting the final row of the last page. Verified the Traditional Chinese selection count on the rendered page. Console checks passed apart from the intentionally failed requests. |

The browser fixture ended with three comments, one preserved historical reply, two approval events, and two deletion events. The temporary hosts, databases, and probes were isolated from the user's development environment. B4 will add the reply approval rule and draft behavior.

## Progress tracker

| Batch | Current state | Implementation or evidence commit | Verification and owner acceptance |
| --- | --- | --- | --- |
| B0 | Accepted | `4c03a6425` | Automated checks, Edge baseline, both disposable provider smokes, and local SMTP probe passed. See B0 baseline evidence above. |
| B1 | Accepted | `1998a9c99` | Features, Web, Release build, and query probes on both providers passed. See B1 verification evidence above. |
| B2 | Accepted | `0170e925d`, `64fba2cdd`, and `Use site accent in the comment inbox` | Automated checks and both provider query paths passed. Layout and accent follow-ups were verified in Edge with real comments. |
| B3 | Awaiting owner acceptance | `Make inbox approval and deletion explicit` | Automated checks, both real providers, and isolated Edge checks passed. See B3 verification evidence above. |
| B4 | Planned | — | Unrun |
| B5 | Planned | — | Unrun |

1. In a fresh chat, read this file and [AGENTS.md](../AGENTS.md). Check `git status --short`, the branch, and the relevant commits. Resume the first authorized batch that is not accepted. Ask the owner with a recommendation if a material UX, scope, API, architecture, or data question has no current answer here. Continue independent work where authorized.
2. Implement the batch, run its tests, and record outcomes and limitations. Inspect the diff and working tree before committing. Commit the batch separately once its checks pass. Record the actual SHA, test commands and outcomes, provider/fixture, relevant browser environments, and sanitized evidence pointers in this tracker. A documentation follow-up can record the SHA once the implementation commit exists.
3. Mark the batch **Awaiting owner acceptance** and show the owner the evidence and any outstanding items. After explicit acceptance, update the row to **Accepted** before starting the next batch. If a required check cannot run or fails, record the specific blocker and keep the acceptance gate open.
4. Update this one file when work or acceptance changes the current state. Replace outdated entries and update the relevant requirements to match approved decisions. Keep one current line per batch and the latest verification for each matrix cell. Use Git for historical versions. Keep credentials, real visitor data, and raw private logs out of the repository and acceptance records.

## Source map

- Page and interaction start at [Comments.cshtml](../src/Moonglade.Web/Pages/Admin/Comments.cshtml) and [admin.comments.mjs](../src/Moonglade.Web/wwwroot/js/app/admin.comments.mjs). Review [Mentions](../src/Moonglade.Web/Pages/Admin/Mention.cshtml) and [Activity Logs](../src/Moonglade.Web/wwwroot/js/app/admin.activitylogs.mjs) for existing selection and stale-response patterns.
- HTTP and authorization start at [CommentController](../src/Moonglade.Web/Controllers/CommentController.cs) and [controller base policies](../src/Moonglade.Web/Controllers/BlogControllerBase.cs). Read [admin post search](../src/Moonglade.Web/Controllers/PostController.cs) for article selection and [article URL conventions](agent-reference.md#blog-content) for public links.
- Feature and data touchpoints are the [comment feature handlers](../src/Moonglade.Features/Comment), [comment filter model](../src/Moonglade.Data/DTO/CommentFilter.cs), [comment entity](../src/Moonglade.Data/Entities/CommentEntity.cs), and [activity event catalog](../src/Moonglade.ActivityLog/ActivityEvents.cs). The [approved comment query](../src/Moonglade.Features/Comment/GetApprovedCommentsQuery.cs) governs public visibility.
- Start regression coverage with [comment feature tests](../src/Tests/Moonglade.Features.Tests/Comment), [HTTP controller tests](../src/Tests/Moonglade.Web.Tests/Controllers/CommentControllerTests.cs), and [Web JavaScript tests](../src/Tests/Moonglade.Web.Tests/JavaScript). Follow the [engineering reference](agent-reference.md#comments-and-moderation), [operations guide](operations.md#comments), and [database upgrade guide](../database/README.md) for their applicable contracts.
