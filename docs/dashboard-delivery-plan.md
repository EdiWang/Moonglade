# Dashboard delivery plan and progress

## Current state

**B2 is accepted on `master`.** Commit the reviewed B2 scope locally using the subject below and verify it before starting the authorized B3 batch.

The owner Dashboard at `/admin` and `/admin/dashboard` should help the writer resume a draft, manage comments and scheduled posts, understand readership and find published articles worth maintaining. Keep the established Moonglade admin design. Global search and Ctrl+K belong to a separate project. They are outside all five batches.

| Batch and local commit scope | Depends on | Work | Verification and evidence | Owner acceptance | Local commit |
| --- | --- | --- | --- | --- | --- |
| B1 · Baseline and writing workspace | Owner start | Complete | Web build clean, Features 155/155, Web 929/929, frontend 106/106. See B1 evidence below. | Accepted | `f08f6bf98` |
| B2 · Unpublished comments and scheduled posts | B1 | Complete | Web build clean, Features 157/157, Web 929/929, frontend 109/109. See B2 evidence below. | Accepted | `Add Dashboard comment and schedule reminders (B2)` |
| B3 · Reading trends and calendar summary | B2 | Not started | Not run | Pending | None |
| B4 · Popular and outdated posts | B3 | Not started | Not run | Pending | None |
| B5 · Integrated verification and documentation | B4 | Not started | Not run | Pending | None |

### B2 evidence

- **Scope.** Dashboard query, PageModel, Razor, scoped styles, Dashboard and Comments modules, five translations, Features and Web tests, inbox tests, new `src/Tests/Moonglade.Web.Tests/JavaScript/DashboardTests.mjs`, [operator guidance](operations.md#owner-dashboard) and this tracker. No change to schema, permissions, configuration, dependencies, API, moderation or scheduled publication.
- **Verification.** Web build passed with zero warnings or errors. All suites in the B2 row passed without skips. Tests cover approved, never-approved and withdrawn comments with replies, metric switches, status URLs, drafts and selection, schedule ordering, ties, overdue, deleted and undated items, countdown expiry and direct access. The HTTP matrix covers the filtered Comments link for owners, collaborators, readers and anonymous clients. Dashboard stays owner-only.
- **Edge.** Playwright used compiled Razor pages and synthetic owner claims on an isolated loopback host. A keyboard-activated Dashboard link showed 5 unpublished comments out of 15. The first and only list request selected Unpublished. Reload retained Unpublished and then Approved (10). The ordinary and invalid-status entries showed all 15. Checked empty search results and navigation to scheduled posts. Post, schedule, comment, approval, view, request and activity totals were unchanged.
- **Display.** Checked both routes across 1440 × 680, 1440 × 820 and 1920 × 950, both themes, English and all five translations. Covered long titles, each reminder alone, both, neither, disabled and third-party comments, disabled scheduling with pending work, overdue items and local date rollover in Taipei versus Los Angeles. A controlled browser clock reached the due message without a page reload or network request. No Dashboard overflow, gradient, missing reminder icon or console error observed.
- **Provider scope.** SQL Server LocalDB ran the queries. SQLite integration tests passed. Npgsql translated the queries offline, including the scheduled projection. No live PostgreSQL server or Docker engine was available. Actual PostgreSQL execution remains outstanding for B5. The preview did not use the owner's private database, sign-in or publishing worker. The B2 host and LocalDB instance `MgB2f08f` are stopped. Eight synthetic databases and the harness remain in `%TEMP%\MgB2f08f` outside the repository. Do not remove fixtures without approval.
- **Walkthrough.** Open `/admin` with unpublished comments and a scheduled post. Follow **Unpublished comments**, compare the count, switch to **Approved**, refresh, then use the ordinary Comments entry to check **All**. Check local time and **Manage schedule**. Verify an idle Dashboard has no reminder panel. No moderation or publication is needed.

### B1 evidence

- **Scope.** Dashboard query, PageModel, Razor, scoped CSS, date formatting module, five translations, Features query tests, new `src/Tests/Moonglade.Web.Tests/Pages/Admin/DashboardTests.cs`, [operator guidance](operations.md#owner-dashboard) and this tracker. No database, configuration, permission, dependency or shared shell changes.
- **Baseline and tests.** Clean Web build before and after, with zero warnings and errors. Baseline Features 150, Web 925 and frontend 106 passed. All B1 suites in the table passed without skips. Coverage includes ordering and limits, ties, recycled posts, missing counters, approved parent comments, metric switches, UTC public routes under a path base, unavailable routes and the existing direct access matrix.
- **Browser.** Playwright drove Edge against an isolated loopback host with compiled Razor pages, synthetic owner claims and SQL Server LocalDB fixtures. Checked both Dashboard routes and Posts. At 1440 × 820 the first draft action moved from y=569 to approximately y=200. Also checked 1440 × 680 and 1920 × 950, light and dark modes, English and all five translations across the scenarios. No horizontal overflow, gradient, missing icon, blank page, error overlay or Dashboard console error observed. Scenarios included 0, 1 and 4 drafts, 6 published posts, empty content, long titles, missing counters, disabled metrics and third-party comments. Dashboard-only reads left sampled view, request and activity totals unchanged.
- **Database scope.** SQL Server LocalDB executed the queries. SQLite integration tests passed. Npgsql generated the queries offline with metrics enabled and disabled. No running PostgreSQL server or Docker engine was available. Actual PostgreSQL execution remains outstanding for B5. The isolated browser run did not exercise the owner's private development database or sign-in.
- **Local fixtures.** The preview host and LocalDB instance `MgB1cc69` are stopped. Retain its four synthetic databases and `%TEMP%\MgB1cc69` outside the repository. Cleanup is deferred by the owner.
- **Walkthrough.** Open `/admin` and `/admin/dashboard`. Verify New Post and Resume draft without scrolling. Open All Drafts and All Posts. Check that a published title opens the right article in a separate tab and Edit loads its title in the editor. Check cumulative views, approved comment counts, the UTC summary and compact management links. No save is required.

### Resuming and updating this file

1. Read this file, [AGENTS.md](../AGENTS.md) and the relevant [engineering reference](agent-reference.md) sections. Run `git status --short`, `git branch --show-current` and `git log -1 --oneline` from the repository root. Reconcile this table with the working tree, commits and current owner instructions. Preserve unrelated edits. Ask if the intended checkout or approval is unclear.
2. Work on **one explicitly started batch**. A dependency must be accepted and committed first. Before deciding a material product, data, design, architecture, ownership or contract question, give the owner a recommendation and alternatives and wait for a decision. Continue only independent work. Replace the relevant requirement with the confirmed decision.
3. Update the current state, next action and affected row when starting, blocked, ready for review, accepted and completed. Keep only current requirements, results and outstanding blockers. Replace stale entries in place. Never append a conversation, decision history or session log. Record enough sanitized evidence to resume without chat access.
4. Before review, record changed scope, tested revision plus any uncommitted changes, test totals, browser and provider coverage, documentation impact, failures and unverified checks. Recheck Git status and the diff. Give the owner a short walkthrough and wait. Passing tests do not grant acceptance. Recheck affected tests after corrections and request acceptance of the resulting changes.
5. **Only after explicit owner acceptance**, record acceptance and the intended unique batch commit subject in this file. Include the tracker with the reviewed changes in one focused local commit. Verify the resulting commit and clean scope, report its short SHA and stop. Resolve the subject with `git log --oneline -- docs/dashboard-delivery-plan.md` on resume. The next authorized edit can replace the subject with its SHA. Do not amend a commit to insert its own hash.
6. Wait for a fresh owner instruction before each subsequent batch. No push, pull request, deployment, remote service change, production data change or destructive operation is authorized by this plan.

## Shared acceptance criteria

- **Visual language.** Use solid colors only. No gradients on panels, backgrounds, actions, chart fills or interaction states. Keep the existing header, sidebar, fonts, Bootstrap Icons, site accent and light/dark theme behavior. Reuse `.admin-toolbar`, `.admin-panel`, `.admin-list-item`, admin buttons, spacing, dividers and focus styles. Keep the toolbar outside the main scrolling region. Scope new styles to the Dashboard. Avoid nested metric tiles, unrelated color codes and empty panels sized to match their neighbors.
- **Interaction.** Make actions recognizable before hover. Support keyboard navigation, visible focus, long titles, localized numbers and dates, and accessible equivalents for pointer-only detail. Keep the page useful with zero or sparse content. Render user text safely. Preserve the public post route, publication date and application base path.
- **Access.** Preserve owner-only access to both Dashboard routes and their data. Keep collaborators on their existing landing page and preserve their content-management access. Verify direct requests as anonymous, collaborator and owner where relevant. Dashboard reads and filters must not publish, edit, moderate, increment views or trigger activity, cache invalidation or notifications.
- **Ownership.** Keep HTTP, authorization and view data in Web, query rules in Features and provider specifics in the provider projects. Use existing Razor, Bootstrap, Alpine.js and local modules. Reuse captured settings, UTC timestamps, async read-only projections and cancellation. Avoid per-row queries. No schema, configuration, tracking, public API, role or dependency change is planned. Seek approval before expanding these boundaries.
- **Localization.** Deliver neutral English resource keys and all five `Program.*.resx` translations with each UI batch. Check English, de-DE, fr-FR, ja-JP, zh-Hans and zh-Hant. Follow the repository's terminology and placeholder conventions. Verify wording and layout in a browser.

## Batch specifications

The target layout puts writing first, management cues alongside it, reading trends beside article rankings, then recently published posts and a compact inventory. Each batch must leave a usable page without placeholders for future work. Apply the shared criteria and the verification procedure below to every batch.

### B1 · Baseline and writing workspace

**Before editing application files**, capture the branch, revision, working tree, baseline build and affected test results. Inspect both Dashboard routes and the Posts page in Edge. Record the current actions, first-screen layout and baseline issues. Establish reusable synthetic scenarios for empty content, one and many drafts, long titles, published, scheduled and recycled posts, missing counters, and approved and unpublished comments. Keep temporary fixtures outside the repository.

- Make New Post prominent in the existing toolbar. Show up to three nondeleted drafts by most recent edit, falling back to creation time. Offer direct editing and access to all drafts. Emphasize resuming a single draft. With no drafts, prioritize creation and recent posts. With no content, provide a clear first-post action.
- List up to five nondeleted published posts by descending publication time. Open the public article in a new tab from its title and keep Edit separate. Preserve valid routes and avoid broken links for unavailable articles. Use concise browser-local timestamps. Break equal sort keys consistently.
- Label cumulative views and approved built-in comment counts clearly. Use `PostView.ViewCount` and approved top-level comments for each article. Exclude replies and unpublished comments. These figures are independent of the trend selector. Omit unavailable comment metrics when comments are disabled or third-party. When counting is disabled, show a short disabled state and avoid misleading live metrics or comparisons.
- Replace the large inventory tiles with compact links for published posts, drafts, schedules, categories and tags. Retain yesterday, this week, this month and this year as secondary reading information.

**Verify and demonstrate.** Run Features, Web and the Web build, plus frontend tests for module changes. Exercise 0, 1 and 4 drafts and 6 published articles, including date ties and exclusions. Confirm the limits, ordering, view and comment totals, valid public URLs and edit destinations. Compare the supported desktop layouts with the baseline. New Post and the most recent draft action must be visible without scrolling in the normal populated case. Check the empty and disabled states.

### B2 · Unpublished comments and scheduled posts

- Place reminders to the right of writing, above the reading summary. Hide each empty reminder and retain the B1 layout when both are empty. Show the unfiltered built-in inbox's **Unpublished** count only when positive. This includes comments awaiting approval and previously approved comments that were withdrawn. Hide this module when comments are off or third-party. Do not expose commenter details or add moderation actions.
- Link directly to the Unpublished filter on the existing Comments page. Use `/admin/comments?status=unpublished`. Synchronize the current status with the URL on changes so refresh preserves the selection. The normal entry must still show All. Reuse the inbox status logic and first request. Preserve search, filtering, pagination, selection, unsent replies and existing API behavior.
- Show the next eligible scheduled article, its local publication time and time remaining, with access to schedule management. Use nondeleted scheduled posts with a timestamp, including overdue items. Keep an explicit warning when pending items exist but automatic publication is disabled. Show the local time without a countdown in that state. When an active countdown expires, indicate that the scheduled time has arrived without assuming publication, polling or refreshing. Do not change publication, retries or worker behavior.

**Verify and demonstrate.** Run Features, Web, frontend tests and the Web build. Test approved, never-approved and withdrawn comments, zero results, disabled and third-party comments, both entry paths and refresh. Verify the Dashboard count against the unfiltered inbox. Check empty, multiple, overdue, undated and deleted schedules, local date rollover and scheduler disabled with queued work. Confirm existing collaborator access to Comments without Dashboard access.

### B3 · Reading trends and calendar summary

- Show a daily view chart with **7, 28 and 90 complete UTC days**, default 28. For UTC date `D` and length `N`, use `[D − N, D)` and compare with `[D − 2N, D − N)`. Label UTC dates, period totals and absolute changes. Make daily values available by keyboard and pointer. Keep the same interval available to B4.
- Aggregate all stored `PostViewDaily.ViewCount` records in range, including historical views of articles no longer public. Use wide sums. These are recorded views. Do not infer unique visitors, engagement or uninterrupted collection. Preserve missing dates on the time axis, distinguish explicit zeros from missing records and suppress unsupported change claims. Do not invent daily data from cumulative counters.
- Keep the four secondary UTC summaries independent of the selector. Yesterday covers one complete day. This week starts Monday. This week, month and year include today's recorded views. Exclude future dates. For disabled counting, present the disabled state and suppress trend comparisons.

**Verify and demonstrate.** Run Features, Web, frontend tests and the Web build. Check all three windows, sparse and empty ranges, zero baselines, large totals, leap day, month and year boundaries, date labels in different browser time zones and repeated range switches. For `D = 2026-01-05` and 7 days, use Dec 29–Jan 4 against Dec 22–28. With daily counts of 2 and 1 respectively, expect 14 against 7 and a change of +7. A Jan 5 view affects the current calendar summaries only. Remove the comparison records and confirm that no change is claimed.

### B4 · Popular and outdated posts

- Use B3's selected complete UTC period for two independent top-five rankings. Rank current nondeleted published articles by recorded views. Apply the existing `IsOutdated` flag **before** limiting the outdated list. Age alone does not qualify. An article may qualify for both lists. Preserve deterministic ordering on ties.
- Show the article, selected-period views and access to view and edit it. Update both rankings with the trend period. Clearly distinguish period counts from B1's cumulative values. Do not surface private or deleted titles from historical counters or imply the lists add up to the site total. Avoid filling empty rankings with invented popularity.

**Verify and demonstrate.** Run Features, Web, frontend tests and the Web build. Use six published articles with 60, 50, 40, 30, 20 and 10 views respectively. Mark only the last article outdated. It must be absent from the popular five and first in the outdated list. Add a recycled article with 100 historical views. The site total should rise from 210 to 310 without changing either list. Also cover drafts, scheduled articles, ties, more than five outdated articles, no matches and disabled counting. Switch periods with different leaders and verify that no stale rows remain.

### B5 · Integrated verification and documentation

Deliver the final acceptance evidence and current documentation. Run the full solution, frontend suite and separate Web build. Exercise the implemented flows against disposable PostgreSQL and SQL Server databases with equivalent synthetic data. Compare counts, date boundaries, ranking membership and query behavior. Verify actual database translation and a representative larger data set. Record any gaps explicitly. An in-memory pass alone cannot establish provider compatibility.

In Edge, verify both routes, authorization, keyboard focus, public and edit destinations, comment deep links, schedules, trend controls, rankings, disabled and empty states, long translated titles and a short viewport. Cover 1440 and 1920 CSS pixels, light and dark modes, a nondefault site accent, English and all five translations. Confirm solid colors throughout. Check that opening the Dashboard leaves stored counters and content unchanged. Test public page navigation separately because public reads can increment counters.

Reconcile [operations](operations.md), the engineering reference and [test guidance](../src/Tests/README.md) with shipped behavior. Record final results, remaining risks, cleanup and documentation impact here. Present B5 for separate owner acceptance and a focused local documentation commit. Stop after verification of that commit.

## Implementation map

All paths below are relative to `src/`. Inspect current callers and tests again before editing.

| Area | Starting points and constraints |
| --- | --- |
| Dashboard | [Query](../src/Moonglade.Features/Dashboard/GetDashboardStatsQuery.cs), [PageModel](../src/Moonglade.Web/Pages/Admin/Dashboard.cshtml.cs), [Razor](../src/Moonglade.Web/Pages/Admin/Dashboard.cshtml), [scoped styles](../src/Moonglade.Web/Pages/Admin/Dashboard.cshtml.css), [module](../src/Moonglade.Web/wwwroot/js/app/admin.dashboard.mjs), [page tests](../src/Tests/Moonglade.Web.Tests/Pages/Admin/DashboardTests.cs). The page uses captured settings to request cumulative metrics independently of calendar summaries. |
| Admin conventions | `Moonglade.Web/Pages/Shared/_LayoutAdmin.cshtml`, `_AsideAdmin.cshtml`, `wwwroot/css/admin.css`, `Pages/Admin/Post.cshtml` and `Extensions/ServiceCollectionExtensions.cs`. Reuse existing link generation and theme tokens. |
| Comments and schedules | [Status counts](../src/Moonglade.Features/Comment/CountCommentStatusesQuery.cs), [inbox module](../src/Moonglade.Web/wwwroot/js/app/admin.comments.mjs), [schedule query](../src/Moonglade.Features/Post/GetNextScheduledPostQuery.cs) and [scheduled page](../src/Moonglade.Web/Pages/Admin/Scheduled.cshtml). Comments reads the status from the URL before loading and defaults to All. Dashboard uses the inbox counts and its own title/time projection. Keep the worker’s time-only query unchanged. |
| Reading data | [Counter writer](../src/Moonglade.Features/Post/AddViewCountCommand.cs), [daily mapping](../src/Moonglade.Data/Configurations/PostViewDailyConfiguration.cs) and [post entity](../src/Moonglade.Data/Entities/PostEntity.cs). Daily data is keyed by post ID and UTC date. There is no daily collection coverage flag. |
| Tests | [Dashboard query tests](../src/Tests/Moonglade.Features.Tests/Dashboard/DashboardQueryTests.cs), [comment queries](../src/Tests/Moonglade.Features.Tests/Comment/ListCommentsQueryTests.cs), [access tests](../src/Tests/Moonglade.Web.Tests/Controllers/CollaboratorAccessHttpTests.cs), [inbox behavior](../src/Tests/Moonglade.Web.Tests/JavaScript/CommentInboxTests.mjs). Test rules and HTTP behavior in their owning projects. Keep layout, asset text and translated wording out of C# tests. |

## Verification procedure

Use the [local setup](../README.md#build--run) and [test commands](../src/Tests/README.md#run-tests) from the repository root. Recheck any running development server before using it. The default Dashboard URL is `https://localhost:10210/admin`. Keep private overrides, credentials, personal data and real comment or draft content out of fixtures, logs and evidence.

```powershell
dotnet build src/Moonglade.Web/Moonglade.Web.csproj
dotnet test --project src/Tests/Moonglade.Features.Tests/Moonglade.Features.Tests.csproj
dotnet test --project src/Tests/Moonglade.Web.Tests/Moonglade.Web.Tests.csproj
node --test src\Tests\Moonglade.Web.Tests\JavaScript\*.mjs
dotnet test --solution src/Moonglade.slnx
```

Run the applicable commands for each batch and any additional affected project. Use `TestContext.Current.CancellationToken` in async xUnit tests. Exercise changed relational queries on both providers during their batch when available. Use isolated hosts and disposable synthetic data for state changes. Do not modify a real blog to create test scenarios. Follow repository authorization and cleanup rules. Record unavailable checks as outstanding and ask before changing acceptance scope.

For each review, distinguish baseline failures from regressions, summarize the verified scenarios and give the owner reproducible steps. Update durable documentation with the batch that changes a workflow or contract. State when none was needed. Keep this file self-contained without relying on screenshots, local prototypes or previous conversations.
