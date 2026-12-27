# Moonglade Engineering Reference

Use this reference to locate the owning code and check task-specific contracts. See [AGENTS.md](../AGENTS.md) for repository rules and the [Operations Guide](operations.md) for operator-facing behavior.

## Layers and Project Responsibilities

| Project under `src/` | Responsibility |
| --- | --- |
| `Moonglade.Web` | Host composition, Razor Pages, HTTP endpoints, and assets |
| `Moonglade.Features` | Dashboard, post, page, category, tag, comment, asset, recycle bin and view-count commands and queries |
| `Moonglade.Data` | `BlogDbContext`, entities, shared mappings, read models, and import/export |
| `Moonglade.Data.PostgreSql`, `Moonglade.Data.SqlServer` | Provider registration and mappings |
| `Moonglade.Configuration`, `Moonglade.Setup` | Ordinary settings and writes, database creation, installation metadata, and initialization |
| `Moonglade.Auth` | Owner and collaborator accounts, avatars, local credentials, TOTP, and OIDC binding |
| `Moonglade.ActivityLog` | Event catalog, activity persistence, and safe detail validation |
| `Moonglade.BackgroundServices`, `Moonglade.Email` | Scheduled publishing, bounded background work, and SMTP outbox delivery |
| `Moonglade.ImageStorage`, `Moonglade.Theme`, `Moonglade.Widgets`, `Moonglade.Syndication` | Filesystem images, themes, widgets, and feeds |
| `Moonglade.Moderation`, `Moonglade.Webmention`, `Moonglade.IndexNow.Client` | Moderation and protocol integrations |
| `Moonglade.Utils`, `Moonglade.Web.Middleware` | Shared utilities and middleware |

### Web Entry Point

- Put reusable DI registrations in the owning project. Web composes them in `Extensions/ServiceCollectionExtensions.cs` and wires the pipeline and endpoints in `Extensions/WebApplicationExtensions.cs`.
- LiteBus commands mutate state, queries read it, and events notify subscribers. Keep handlers with their messages. Register new handler assemblies through a representative type in `AddMoongladeLiteBus`.

## EF Core

- Keep shared mappings in `Moonglade.Data.Configurations`. PostgreSQL uses snake_case and SQL Server uses PascalCase. Use async queries and `AsNoTracking()` for read-only work. Check constraints, indexes, cascades, and set-based writes on both providers.
- Persist `*Utc` as PostgreSQL `timestamp with time zone` and SQL Server `datetime2(7)`. Shared mappings materialize UTC and reject tracked local or unspecified timestamps. Store `PostViewDaily.ViewDateUtc` as `date`. Convert wall-clock input in Web with the supplied IANA zone and keep legacy Npgsql timestamp behavior disabled.
- Category IDs are database-generated integers starting at 100, including during seeding. Admin and editor payloads use integer category IDs, articles use GUIDs, and public category and feed URLs use slugs.
- Widgets store string-converted regions and nonnegative sort orders. `ListWidgetsQuery` orders by region, sort order, creation UTC, then ordinal canonical GUID string. Public sidebars select enabled widgets by region. [Widget schema upgrade](../database/README.md#widget-regionorder-upgrade-12)
- `WidgetCollectionGate` uses one process-local lock for reads and writes, including empty collections, with a clean context. Writes hold the gate through retries and commit. `SaveWidgetCollectionCommand` validates the complete input, normalizes region order, and returns detached snapshots from under the gate. A confirmed commit retry preserves its original change snapshots. Web advances the widget cache generation and dispatches per-widget activity after commit. [Widgets API](operations.md#widgets-api)

- Each provider registers its concrete context through `AddDbContextFactory`. The scoped `BlogDbContext` resolves to that same request instance. LiteBus EF Core storage creates separate contexts through the factory. Apply its official model after provider conventions and share the same store options with the lease queries. Use `public.litebus_outbox_messages` on PostgreSQL and `dbo.LitebusOutboxMessages` on SQL Server. LiteBus lease SQL requires its original snake_case column names on both providers. [Script 19](../database/README.md#litebus-outbox-storage-19) is required before switching to LiteBus delivery. [Script 20](../database/README.md#remove-legacy-email-outbox-20) removes the empty legacy queue. [Script 21](../database/README.md#litebus-outbox-key-21) aligns SQL Server tenant IDs with LiteBus 8.3 and verifies PostgreSQL text columns. Fresh installations create only the LiteBus Outbox.

### Migration Verification

Use the [database guide](../database/README.md) for script order and recovery. Follow the [upgrade skill](../.agents/skills/moonglade-db-upgrade/SKILL.md#verify-on-both-providers) for disposable databases, first-run and rerun checks, fresh initialization and cleanup. Run `Moonglade.Setup.Tests` for mapping or initialization changes. Report any unverified provider.

## Configuration

- Capture `IBlogConfig` once per operation or render and pass the immutable snapshot or relevant group through related calls. Razor shares it through `BlogSettingsFilter` and `ViewData.CaptureSettings`. Keep the in-process snapshot out of HTTP and durable email payloads.
- Ordinary groups implement `IBlogSettings<T>`, declare `DefaultValue`, and participate in the snapshot and `BlogConfig.Parse`. Keep groups and nested values immutable. Auth owns account, avatar, and OIDC data. Setup owns `SystemManifestSettings`.
- `UpdateConfigurationCommand` replaces a group. `PatchConfigurationCommand` applies allowed fields to the latest group. Both validate and save inside `ConfigurationWriteGate` before publishing the snapshot. Dispatch `ConfigurationChangedEvent` for persisted JSON changes without request cancellation. Unchanged JSON preserves its timestamp, and write failures surface to callers.
- Use shared validation at startup and on writes. Compare effective settings separately from persisted JSON for audit, including structural menu equality. `ConfigurationSaveResult` exposes approved scalar projections for Web. Keep editable and audited fields on separate allowlists.
- On load, fill absent fields from current defaults and preserve explicit valid values and valid partial JSON. Repair invalid ordinary groups after manifest validation. Reconstruct a missing manifest with unknown version and current UTC time when ordinary configuration exists. Invalid manifests and nonempty databases without recognized installation configuration fail startup.
- `StartUpInitializer` seeds only when every application table is empty. Seed data and settings share a retryable transaction with commit verification. Publish settings after persistence. Initialization failure prevents HTTP and business workers from starting. [Settings behavior](operations.md#saving-blog-settings)

## Activity History

- `ActivityEvents` owns stable event keys, groups, labels, and allowed details. Persist UTC times and detached actor and target snapshots. Keep string-based event filters and stored keys readable. Clear all is the only admin deletion action. Public comment submissions stay outside the activity log.
- Settings changes use approved scalar `Key`, `OldValue`, and `NewValue` entries. An effective no-op skips the event, and a restricted-only change stores an empty array. Configuration projects the details, ActivityLog validates them on reads and writes, and Web renders localized labels and plain-text values.
- Web snapshots the actor from the authenticated principal. Scheduled publication uses System. Collaborator management snapshots the target account without credentials or email. Preserve stored identities after account deletion.
- Record sign-in from the issued application ticket and sign-out after an explicit authenticated sign-out succeeds. Intermediate tickets, session refresh, and invalidation do not produce these events.
- Dispatch activity through `ActivityLogDispatcher` after the business operation. Audit failures preserve the business result, log payload-free diagnostics, and detach only the failed audit row.

## Blog Content

- Share the article Markdown path across public posts, previews, and full feeds. Preserve documented palette tokens and feed fallback colors. Add Bootstrap classes to Markdown pipe tables while preserving authored HTML tables. Keep comment Markdown on its own policy. [Post colors](writing.md#markdown-post-colors)
- `PostStatus` is `Draft` or `Published`. `POST /api/post/createoredit` sends the **current** `postStatus` (`Draft` for new posts) and an `action`: `Save` preserves status and schedule, `Publish` publishes a draft, and `Schedule` sets a future deadline on a draft using `scheduledPublishLocalTime` and `clientTimeZoneId`. Invalid times return 400, not immediate publication. `PostEntityHelper.Publish` handles manual and automatic publication. Automatic publication preserves `LastModifiedUtc`.
- Publication assigns a date and route on first publication only. Unpublish, recycle, restore and republish preserve both unless the author changes the slug. Clearing the slug on an unscheduled draft releases its route while keeping the original publication date. Check status and deletion, not the date or route, for public visibility. `PostEntityHelper.SaveWithRoutesAsync` reserves routes even on drafts and recycled posts until a slug change or permanent deletion. Conflicts receive an eight-character suffix within the 128-character slug limit. The editor reflects the saved slug unless the author changed it during the request.
- Web coordinates saves in `Commands/PostManagementCommands.cs`. Simple actions such as publish, unpublish, and recycle dispatch feature commands directly. Pass request cancellation through lookups and writes. After commit, cache invalidation, scheduler wake-up, activity, and notification handoff run independently of the request.
- In the post editor, allow one save at a time. Compare current edits with the submitted snapshot, excluding the server-assigned ID and modification time. Keep changes made during the request dirty.
- For editor saves, return HTTP 409 for missing posts and optimistic concurrency conflicts. Let the global exception handler handle unexpected write failures. Log postcommit notification failures and return the committed ID and timestamp. Bulk post edits retry only optimistic concurrency conflicts involving the selected posts or their targeted relationships.
- Admin post lists and public search cap navigation at 2,000 pages, count all matches, and break sort ties by post ID. The admin API rejects over-limit requests. Public search redirects to the last available page, or page 1 for an empty result.
- Scheduled publishing always runs and includes overdue, nondeleted drafts with a schedule. It uses the shared `TimeProvider` and rechecks at least every five minutes, even for distant deadlines. A capped wait triggers a new query, not early publication. Committed schedule changes wake the worker without canceling dispatched work, even if cache invalidation fails. Apply database upgrade 18 before startup.
- Scheduling and rescheduling require the same complete content as publication. At execution, the worker clears invalid due schedules, updates `LastModifiedUtc` and keeps those posts as drafts. It logs each cancellation with the post ID and validation reasons after commit. Only published posts count toward the result and publication events.
- Post writes use status, deletion, schedule and modification time for optimistic concurrency. Preserve the existing HTTP 409 responses for single-post conflicts. The scheduled batch reloads eligible rows and retries, and only the committing worker hands off results. `ScheduledPostsPublishedEvent` carries committed snapshots for independent System activity and publication notifications even if cache notification fails. Preserve the cache exception and keep Features independent of Web and ActivityLog.
- Editor saves of published content call `PostPublicationDispatcher` with the captured settings. Both Publish Now paths raise `PostPublishedEvent`; automatic publication uses the scheduled batch event instead. Capture first publication and previous modification time before mutation, but use the final route after collision resolution. Never infer first publication from equal timestamps or use an ambient HTTP request for the scheduler.
- Save independent pages and their stylesheets together. Reuse existing stylesheet IDs on edits, retain stylesheets for restoration, and remove them with permanent deletion. Preserve concurrency checks on the stylesheet reference, deletion flag, and update time. The public page route, sitemap, and `/content.css` share the published, nondeleted filter. Revalidate page CSS before cache reuse. Only authorized editing and preview requests may specify `EditorPageId` to load that page's draft CSS.
- Post counters use process-local locks keyed by post ID. Update total and UTC daily views in one save. HTTP view deduplication is also process-local.

## Comments and Moderation

- Apply host rate limiting and honeypot checks before `CreateCommentCommand`. The command must select only published, non-deleted posts with comments enabled before reading the title or saving a comment. Keep `formRenderedUtc` in the success response for older clients. Comment and reply commands and their notification events require the same settings snapshot captured by Web. Pass its keywords to `Moonglade.Moderation` and use one filter for both username and content.
- Share the comment Markdown policy across public views, admin views, and email. Preserve URL validation and encoding. Use `TrustedHtml` only for rendered comment or reply bodies.
- Commit explicit approval changes and their activity entries together. Use the generated activity ID to verify uncertain commits so a concurrent request's approval state cannot be mistaken for the current transaction's work.
- After the business write commits, enqueue one typed LiteBus event per recipient using `IOutbox`. Keep email outside the comment transaction and isolate enqueue failures. Capture content, recipient and sender display name at enqueue. The in-process delivery handlers use current host SMTP settings. Register the processor only when SMTP is available and keep native cleanup enabled independently. Keep the patched `System.Security.Cryptography.Pkcs` references in Email and SQL Server until their transitive dependencies resolve a patched version. [Email notifications](operations.md#email-notifications)

### Comment reply retries

- Serialize approval and reply creation by holding the approved parent row through the reply transaction on both providers. The reply endpoint's optional `replyId` identifies one exact submission for safe retries. Only the first successful write dispatches activity and eligible email after commit.
- [POST /api/comment/{commentId}/reply](../src/Moonglade.Web/Controllers/CommentController.cs) accepts a reply string and optional `replyId` query parameter. An empty GUID returns 400. The [handler](../src/Moonglade.Features/Comment/ReplyCommentCommand.cs) returns the saved reply for the same ID, parent and text. Reusing the ID for a different submission or adding a new reply to an unapproved comment returns 409. A missing parent returns 404.

## Authentication and Security

- The unified table reserves slot 1 for the owner and slots 2 and 3 for collaborators. Slots and normalized emails are unique. A disabled collaborator keeps their slot, and the owner can have a profile before local credentials. Use `OwnerAccountStore` for owner writes, `LocalAccountStore` for local credentials and collaborator lifecycle, and `IOwnerProfileReader` for credential-free public data. OIDC keeps the owner's stable ID. [Unified account upgrade](../database/README.md#unified-account-upgrade-13)
- `LocalAccountSetupGateMiddleware` keeps health, setup, and assets mapped with `MapStaticAssets().ShortCircuit()` reachable during pending setup. It caches confirmed completion for the process. Keep pending proofs in protected, expiring tickets without admin access. Sign-in and cookie validation continue to check account state and revision.
- Account writes use revision checks. Collaborator status and credential changes revoke prior sessions, pending tickets, and remembered devices. Owner password changes refresh the current session while retaining origin and TOTP. Owner email changes require current-password proof and revoke sessions. Owner TOTP reset ends local sessions without reopening setup.
- `LocalAccountSignIn` selects the next step after password proof. An eligible collaborator's temporary password only enters the forced-change flow. The restricted cookie lasts ten minutes and carries no content role. When TOTP is required, verify an existing authenticator before committing the password change, or enroll afterward if none exists. Setup rate limits use client IP, while sign-in and account proof flows use account/IP partitions.
- Remembered-device trust uses a separate cookie issued after successful login TOTP and explicit opt-in. Validate it after password proof against the account ID, revision, and enrolled TOTP. Keep its absolute 30-day lifetime and survival across normal sign-out. Restrict it to local sign-in and keep it independent of IP and User-Agent.
- Keep database-backed Data Protection keys and application names stable. App protection uses `Moonglade`. OIDC secret protection uses `Moonglade.OidcCredentials` and purpose `OidcClientSecret.v1`.
- OIDC binding uses authorization code flow with PKCE, protected confirmation, and proof tied to the session and configuration revision. Sign-in validates issuer and subject against the stored binding. Unbinding and deletion revoke OIDC sessions, while secret rotation retains their revision. Existing-provider saves and unbinding require enrolled TOTP, or the owner password when TOTP is absent. Initial configuration, binding without saved proof, and deletion require the owner password and applicable TOTP. [Account operations](operations.md#authentication)
- Admin Razor Pages default to `AdministratorPolicy`. Use `ContentManagementPolicy` or `CollaboratorSelfServicePolicy` explicitly where appropriate. Controllers use `BlogControllerBase` for owner operations and `ContentControllerBase` for shared content. Enforce permissions at the receiving endpoint and preserve antiforgery. Collaborator management requires owner proof and revision checks. Collaborator password changes act on the signed-in account. Permanent recycle-bin deletion and emptying are owner-only. [Account release checks](../src/Tests/README.md#owner-account-release-acceptance)
- Collaborators are trusted site-wide publishers. Preserve shared rendering and preview capabilities across roles, including HTML, embeds, page CSS, and author fields. Comment moderation includes visitor email and IP.

## Images, Themes, Feeds, and Protocols

- Use the singleton `FileSystemImageStorage` with isolated public and private roots. Validate content and sanitize SVG before either copy is saved. Persist `/image/{filename}` URLs and apply CDN settings at delivery or render time.
- `OwnerAvatarStore` keeps uploads and Gravatar preference separate from credentials, ordinary settings, and site icons. Concurrent writes preserve the other field. After upload commits, advance the avatar cache generation. The local route revalidates using the uploaded content ETag and serves the bundled fallback if needed.
- `Moonglade.Theme` and `StyleSheetEndpoints` own theme and CSS delivery. `Moonglade.Syndication` generates RSS, Atom, and OPML from captured settings and owner identity. Full feeds use the rendered body with CDN settings, and summary feeds use the abstract.
- Feed settings default to both types enabled, including for older partial JSON. Check the settings before cache lookup. Disabling subscriptions hides discovery links and returns 404 for feeds and OPML. Feed type gates global and category feeds. OPML also observes its own switch and prefers RSS when available.
- Verification files are database-backed root responses. Preserve safe ASCII basenames up to 128 characters and the 64 KB limit for `.txt`, `.html`, `.htm`, `.xml`, and `.json`. Keep them separate from application files and `wwwroot`.
- Use the public HTTP safety client for all Webmention fetching and delivery, with validated DNS results and without automatic redirects, cookies, proxies, or ambient credentials. For incoming requests, consume a fixed-window permit after source URL validation and before fetching. Partition by normalized source hostname and quota/window settings.
- Generate article links and metadata with lowercase `/post/` and the saved route. Accept legacy `/Post/` links in Webmention targets without changing the case of the configured site path or the original URL checked against the source.

## Caching and Side Effects

- Publish `PostChangedEvent` after committed post, category, and tag changes that affect article output. `PostCacheInvalidator` clears post and category feed partitions and advances post, feed, and sitemap generations. Page writes advance page and sitemap generations independently. Failed writes, empty writes, and view counters leave these generations alone.
- Keep generation-based keys so in-flight readers cannot refill current keys with stale data. Use the same captured settings and owner values in keys and factories. Query approved comments independently from the article cache. Check the sitemap switch before cache lookup.
- Configuration changes refresh feeds for General, SEO, Feed, and Image, sitemap for General and SEO, and theme CSS for Appearance. Profile changes refresh feeds, and theme creation or deletion advances its generation. Preserve custom CSS ETags.
- Reuse LiteBus events, `CannonService`, and the email outbox for side effects. Keep bounded queue overflow off the request path.

## Dashboard

- Both Dashboard routes use the administrator policy. Comment links use the existing inbox policy and can preselect Unpublished. Counts reflect the same built-in comment statuses as the inbox. Capture settings for each request. Read the earliest eligible scheduled time without triggering publication.
- Keep trend and ranking windows aligned on complete UTC days, with a separate current-day-inclusive calendar summary. Read daily counts with grouped 64-bit sums. Preserve the difference between an absent day and a stored zero. Compare two periods only when each contains records for every day.
- Aggregate the ranking totals for the three windows across currently published, nondeleted posts. Filter outdated posts before limiting that list, apply the publication-date and ID tie breakers and batch-fetch winning metadata. Historical views can contribute to the site trend even when an article is excluded from both lists.
- Keep the chart and rankings in the same period selection. The owner can change `?days=7`, `?days=28` or `?days=90` without another data request. Use the Dashboard query and HTTP tests for semantics and access, and Edge for labels, focus and layout. [Integrated acceptance](../src/Tests/README.md#dashboard-integrated-acceptance)

## Frontend and Localization

[Shared UI and assets](#shared-ui-and-assets) · [Localization](#localization) · [Post editor and Markdown](#post-editor-and-markdown) · [Published posts](#published-posts) · [Drafts](#drafts) · [Scheduled posts](#scheduled-posts) · [Recycle Bin and Undo](#recycle-bin-and-undo) · [Quick Open and saved views](#quick-open-and-saved-views) · [Comments and mentions](#comments-and-mentions) · [Widgets and menus](#widgets-and-menus) · [Settings and account](#settings-and-account) · [Activity logs and tags](#activity-logs-and-tags)

### Shared UI and assets

- Build on Razor, Bootstrap, Alpine.js, and modules under `wwwroot/js/app`. Prefer shared admin patterns. Keep secondary navigation links accessible, toolbars outside the main scroller, and the editor full-screen. Restore focus after offcanvas use and preserve page-size focus on refresh.
- Keep third-party assets under `wwwroot/lib` or `wwwroot/js/3rd`. Alpine.js uses the official `dist/module.esm.min.js` bundle under `wwwroot/lib/alpinejs`. Update its versioned filename and the import in `wwwroot/js/app/alpine-init.mjs` together. Update Bootstrap CSS, bundled script, and source maps together. Load Moonglade.Editor from its package static assets.

### Localization

- Use neutral English resource keys with `IStringLocalizer<Program>` and update all five `Program.*.resx` translations for changes. Use Hong Kong terminology for `zh-Hant` and France terminology for `fr-FR`. Preserve placeholders and pass translations as text or data attributes.

### Post editor and Markdown

- Load the category list before initializing the editor or restoring a local copy. If metadata is unavailable, show Retry instead of saving unresolved category IDs as an empty selection. An empty category list is valid.
- Nonempty post slugs must start with a lowercase ASCII letter or digit. Allow lowercase ASCII letters, digits and hyphens up to 128 characters, matching the public route.

- Editor 1.2.0 exposes heading positions and navigation for both engines. Keep positions transient. `admin.editpost.writing.mjs` owns hierarchy, fold state and browser preferences. Use rendered headings in preview-only mode. Temporary focus changes must preserve the saved view and pin preferences.

- The Markdown post editor opts into `markdownTools` in `Moonglade.Editor.StaticAssets`. Keep CodeMirror commands, selection handling and upload retry in that package. Web provides localized labels, languages, progress through `POST /image` and published links via `GET /api/post/quick-open?publishedOnly=true`. Filter before the result limit and use the UTC publication date for links.
- For local testing, pack the sibling editor and pass its package directory to restore on the command line only. Keep the normal PackageReference. Before release, restore the published version from NuGet.org with a clean package cache so the same-version local package cannot mask a missing release.

- For published posts, compare against the editor’s last acknowledged snapshot. Build the live link from its slug and the original UTC publication date. Require explicit confirmation for a new permalink and re-lock it after a successful write. Render source differences as text, including HTML. Review has no server revision store. Submit the reviewed snapshot with the existing versioned Save action and preserve the input on conflict.
- The editor publish panel keeps timing and feed choices separate from the save snapshot. Only a confirmed publish or schedule sends them to the editor save endpoint. Keep field checks aligned with server validation and leave final time zone and concurrency checks to the server.
- Reuse the draft calendar shortcuts, countdown, same-day filter and versioned schedule request. Cancel only a clean scheduled post after confirmation. Reload after HTTP 204 to obtain the new draft version before enabling auto save.
- Send the last read or acknowledged `LastModifiedUtc` with every editor update. Editor saves persist and return whole microseconds so exact schedule checks work immediately on both providers. The handler compares versions at microsecond precision and EF checks concurrency during the write. A conflict pauses saving. Keep the current input available and require explicit confirmation to discard it.
- Only new posts and unscheduled drafts participate in auto save and browser recovery. Scope local copies to the site, account, post and editing window. Expire them on editor startup after seven days. Save acknowledgements apply to the submitted snapshot, preserving later input.
- Ordinary draft saves require a title or body. Keep an omitted slug, abstract, title or body empty in storage. Localize untitled labels in the UI and limit body excerpts to the draft list. Use the stored schedule and status to enforce complete publication fields on all other writes, including quick publication and scheduling.
- Only new posts with an empty body can switch source format. Recheck the active editor after loading the other module. Preserve the original source when an editor normalizes HTML or line endings without a user edit. Updated posts keep their stored format. Treat an empty legacy marker as HTML and return HTTP 409 for mismatched formats.
- Keep pending publication choices separate from saved post fields. Retain the schedule and feed selection after validation or request failure, and discard pending choices on dismissal. Save shortcuts and update buttons require confirmation for scheduled and published posts. Show the saved schedule or immediate reader impact.
- Split and Preview keep the editor mounted. The live preview sends only the body and format with an anti-forgery token to `POST /admin/post/preview?handler=Live`. Keep the response read-only and uncached. Share `PostBodyRenderer` with the site and the passive markup filter with Website preview. Cancel superseded requests, ignore stale responses and render inside the scriptless frame.
- On return to Edit, cancel queued work, disconnect the observer, unload the frame document and release outline node references. Reopening must render even if the source has not changed. Restore the saved scroll ratio after inserting the new body, or use the source position in linked Split mode.
- The editor submits an independent anti-forgery protected form to `POST /admin/post/preview` in a new tab. Keep this operation read-only and independent of auto save. Render the current input without binding a post ID or loading a saved post. The response uses the inert site layout, no-store headers, a per-response script nonce and passive article markup. Keep the existing saved draft route `GET /admin/post/preview/{postId}` for list and quick-open links.
- `_TagInput.cshtml` and `admin.tag-input.mjs` share tag entry between the full editor (comma-separated names) and Quick Edit (name array). Suggestions are optional. The full editor also uses this control for existing categories only: preserve numeric IDs even when names repeat or contain commas. Commit pending input on manual save, not during draft auto-save or IME composition.
- Load the local Mermaid bundle only when the post or draft preview contains a Mermaid block. Exclude Mermaid blocks from highlight.js. Register code sample languages in both `post.highlight.mjs` and `admin.editor.module.mjs`.
- Both post editors reject invalid tags with HTTP 400. Match tags by normalized name and keep existing display names and links, including historical duplicates. For new links, prefer the lowest matching tag ID. Resolve all missing names in one query and use the first submitted spelling for newly created tags.

### Published posts

- Only the post list scrolls. Keep the toolbar, column headings and pagination visible, and restore the list's scroll position when returning from the editor.
- In Published posts, press `/` to search titles. Filter combines category, tag, abstract, local publication dates, Featured and Outdated. Local dates become an inclusive UTC start and exclusive UTC end for the API. Select a title to edit, the chevron to expand the abstract, or the external link to view the public post. The list remembers density and page size locally and restores filters and pagination from the URL.
- With the preview pane open, select a title to read its rendered content in a sandbox. Quick edit reads current published metadata from `GET /api/post/{id}/metadata` without downloading the article body. Filters, bulk actions and quick edit share the category list for the lifetime of the page. Quick edit submits only changed category IDs, tag names and Featured or Outdated flags to `PATCH /api/post/{id}/metadata`. Omitted fields are preserved. Empty arrays unlink all items of that kind. New tags are created with the post update. The change does not republish or change the public URL.
- Published post selection covers the current page and clears on reload. `POST /api/post/bulk` adds or removes existing category or tag links or moves posts to the recycle bin. Apply only the requested changes to current published posts, without requiring an editor version. Validate the whole selection before saving, publish one change event per committed batch, and log each changed post.

### Drafts

- `admin.draft.mjs` owns loading, refresh and navigation. Normalize the response once in `admin.draft.list.mjs`; the calendar uses a sorted subset of the same drafts. Use `edited` and `scheduled` for local display and the original UTC strings for version checks. Keep calendar filters and countdowns in `admin.draft.calendar.mjs`, writes in `admin.draft.actions.mjs` and shared menu items in `_DraftMenu`.
- `/admin/post/draft` includes scheduled drafts by default. `?filter=unscheduled` shows only ordinary drafts; `?filter=scheduled` opens the calendar partial. The old `/admin/post/scheduled` route redirects there. All views use `GET /api/post/drafts` and `POST /api/post/drafts/{id}/preview`; scheduling is a filter, not a separate list or preview kind. Preserve the selected view, filters and scroll position when returning from editing. Scheduled drafts require confirmation and never auto-save.
- Recycle an unscheduled draft with `PUT /api/post/drafts/{id}/recycle`. Send the original `expectedModifiedUtc` unchanged, including explicit null for an unedited draft. If the draft changed, was scheduled, published or removed, refresh the list on HTTP 409. Scheduled drafts use the versioned schedule operation instead.
- Drafts shows the most recently modified nondeleted draft across all accounts in Continue writing, falling back to creation time for unedited drafts. The browser remembers whether the card is collapsed. Search titles, slugs, abstracts, categories and tags with `/`. Time groups use local calendar days. Title sorting uses a single list. Pins are browser-local per account, independent of Featured, and obey search and the 90-day inactivity filter. List density is local to Drafts.
- Drafts requests word counts for visible entries in batches of up to 24 IDs. The server counts Han characters and kana individually and letter/number runs as words, excluding markup, scripts, styles and code. Counts are estimates and are not persisted. The split pane uses the same sandbox as Published, with a separate draft-only preview endpoint. Open in new tab uses the protected draft page.

### Scheduled posts

- Scheduled groups posts by local date with a separate group for posts awaiting publication. The visible page refreshes at the next deadline, every minute otherwise and every 15 seconds while publication is pending. Returning to the tab refreshes the schedule. Search, density, preview and pending time input survive background refreshes.
- The Scheduled calendar uses Monday-first local weeks. Search, category and tag narrow both the list and the calendar. Inclusive local date filters narrow only the list. Click the selected day again or choose All dates to clear the date range. The overview counts today as the first day of each rolling period. Preview temporarily replaces the calendar.
- Reschedule uses browser-local wall time and the editor's time zone validation. Hour shortcuts add elapsed hours to the original schedule. Tomorrow uses tomorrow's local date at the original clock time and Next week adds seven calendar days. Other posts on the same day are informational. Saving a new time updates LastModifiedUtc, wakes the scheduler and records a post update.
- Draft actions use `PUT /api/schedule/{id}/{operation}` for schedule, reschedule, publish, cancel and recycle. Only `schedule` accepts an unscheduled draft; other operations here require a scheduled draft. Send the original schedule and modification timestamps unchanged, including null values. Reject stale or ineligible posts with HTTP 409. The editor also checks modification time for schedule changes.

### Recycle Bin and Undo

- Recycle records DeletedAtUtc and the authenticated account ID for single, scheduled and bulk actions. Keep previous unknown deletions null. Resolve current account display names without exposing email. The bin groups by local deletion day, sorts unknown dates last and filters dates inclusively. Preview uses a protected, non-cacheable sandboxed document.
- Recycling cancels scheduling immediately. Posts have no Undo or deletion receipt header. Single and bulk restores always clear deletion metadata and return unscheduled drafts. `POST /api/post/{id}/restore` requires `deletedAtUtc` in the JSON body (null for legacy deletions). There are no restore modes.
- Recycle Bin selection follows filtered results and their visible order. Shift-click selects a range, and date checkboxes select a group. Changing filters or reloading resets selection. The UI submits up to 100 ID and deletion timestamp pairs per request to `POST /api/post/recyclebin/restore` or administrator-only `POST /api/post/recyclebin/destroy`. Skip missing, active and re-deleted entries. Report completed, skipped and unconfirmed counts. Log each changed post and invalidate caches once per committed batch.
- Permanent deletion and emptying are administrator-only. The post list supplies X-Recycle-Bin-Version for the optional version query on DELETE /api/post/recyclebin. The UI confirms the entire set, including filtered-out posts. A stale set or an item already restored returns HTTP 409. Pages have a separate recycle bin.

### Pages

- `/admin/page` filters active pages by title or URL and publication status. Sorting defaults to last update, falling back to creation time. Titles open the editor; unpublished pages use the protected preview instead of the public route.
- `POST /api/page/{id}/duplicate` creates an unpublished copy with an available `-copy`, `-copy-2`, ... slug and independent CSS, records a page creation and opens the copy for editing without losing list filters. It does not change navigation. Page slugs are unique across published, unpublished and recycled pages (upgrade 17). A conflicting address returns 409. Recycling reserves the slug until permanent deletion and preserves publication status, so restoring a previously published page returns it to public view.
- The Pages quick edit pane opens on Page Properties without loading the page body. It remembers its width and visibility per account. Its Navigation tab counts enabled same-origin links, including dropdown children, not dropdown parents. `PATCH /api/page/{id}/properties` accepts title, meta description and sidebar visibility. Keep HTML, CSS, slug and publication changes in the full editor. Both editors allow the last save to overwrite earlier edits without a client revision check. Neither can edit recycled pages. Keep deletion and recycle bin version checks separate.
- The editor splits code and local preview. Site preview posts the unsaved form to `/admin/page/preview?handler=Render` without persisting it and renders the public layout in a sandbox without script permission. Saving a live page updates it immediately; there is no separate draft version.
- Pages track deletion time and account ID from [upgrade 16](../database/README.md). The 12-second Undo and recycle bin use the exact deletion timestamp, including null for legacy deletions. Restoring as unpublished overrides the previous publication state. Permanent deletion and clearing remain owner-only and cannot be undone.

### Quick Open and saved views

- On Published, Drafts, Scheduled and Recycle Bin, Quick Open (`Ctrl+K`) searches titles and slugs across published, draft and scheduled posts. Enter opens the editor and Ctrl+Enter opens the public post or a protected preview. On Published, saved views store the search, filters and sort order in browser storage under the signed-in account ID. They start on page one and keep the current page size.

### Comments and mentions

- In Comments, scroll the results pane to append comments. Changing the status, search, or filters starts a new result set. Bulk selection applies to loaded comments, and newly loaded rows start unchecked.
- In Mentions, search and filter before grouping or paging. Group by target post ID or source hostname and drill into exact matches. Click a row or its details button to inspect a mention, the source title to visit the external website, or the domain to see its mentions. Checkbox and Shift selections apply to the current page only. Clear all affects every mention regardless of filters.

### Widgets and menus

- Keep widget edits in a local draft and save the complete collection explicitly. Preserve unchanged content JSON and the draft on failure, and confirm retries of uncertain saves. Preview shares Save validation via `WidgetCollectionRequest.Materialize` and renders the real sidebar with the submitted draft, bypassing the saved cache even for an empty draft. Keep preview inert, sandboxed, and protected by administrator authorization and antiforgery. Escape embedded custom CSS for the raw-text context. [Widget release checks](../src/Tests/README.md#widget-composer-release-acceptance)
- Keep menu changes in a page-local draft and submit the complete custom menu only on publication. The preview shows the fixed system entries and the draft's custom entries. Keep drafts on publication errors and retain keyboard reordering for top-level items. The public renderer sorts child links by title.

### Settings and account

- Settings and Account share the `.admin-settings-page` layout. Keep disclosures keyboard-operable and independent of saving. Coordinate sidebar and feed controls with their stored settings and rollback behavior. Gravatar saves independently, and the avatar editor submits the selected 300 × 300 JPEG. Preserve the `.blogadmin-avatar` refresh hook.

### Activity logs and tags

- Public tag pages, search options, and widget rankings include only tags linked to published, non-deleted posts and count only those posts. Only the authorized Tags controller requests `IncludeAll` for management lists and counts.
- Keep Activity Logs keyboard-accessible and render detail values as plain text. Ignore stale detail responses after selection changes. In Tags, show all linked posts, including drafts and recycled posts, and save staged unlinks together with the name.
