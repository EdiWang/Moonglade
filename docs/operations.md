# Moonglade Operations Guide

See the [README](../README.md) for deployment, local development, and first-run setup.

## First Run

Passwords must contain at least 8 printable ASCII characters, including an English letter and a digit. Uppercase/lowercase combinations and symbols are optional; all printable ASCII symbols are accepted. Spaces and other whitespace are not allowed. Account setup, password changes, and authenticator resets use the same rule.

Pending setup redirects page requests to the setup page and returns HTTP 503 for business APIs, feeds, and protocol endpoints. Setup assets and health endpoints remain available. Moonglade caches confirmed setup, so stop it before restoring or replacing the database.

## Scheduled Publishing

Apply [database upgrade 18](../database/README.md) before starting the new version on an existing installation. Review **Scheduled** first: overdue posts can publish immediately on startup. Cancel or change any schedule that should not run.

In **Posts → Drafts**, use **All**, **Unscheduled** or **Scheduled** to switch views. The counts show how many drafts are in each view. **Scheduled** shows the publication calendar, countdown and upcoming posts. Old Scheduled bookmarks and **Manage schedule** on the dashboard open this view.

Use a draft's actions menu to schedule it or publish it now. Saving a scheduled draft updates what will go live without changing the deadline. Use **Reschedule** to change the deadline or **Cancel schedule** to keep the draft private. A new or changed schedule must be in the future.

**Unpublish** takes a post offline without releasing its address. Republishing uses the original publication date and URL unless you change the slug. Moving a post to the Recycle Bin cancels its schedule. There is no temporary Undo for posts. Restore always returns a private, unscheduled draft; publish it explicitly to bring it back online. Permanent deletion releases the address. These rules do not change standalone pages.

## Owner Dashboard

The Dashboard is available to the owner at `/admin` and `/admin/dashboard`. Collaborators can continue to manage content through their permitted pages, including Comments and Scheduled Posts.

Use **New Post** to start writing. To open one of the three most recently edited drafts, select its title or **Resume draft**. **All Drafts** opens the full list. Under **Recently published**, select a title to open the public article in a new tab or **Edit** to open the editor. The list shows up to five posts. Post times use the browser's local time zone.

**Unpublished comments** opens the built-in inbox filtered to comments awaiting approval and comments withdrawn after approval. This reminder appears only when built-in comments are enabled and the count is positive.

**Next scheduled post** shows the earliest scheduled time in your browser's time zone, including times already reached. Check **Manage schedule** for current status. The countdown stops at the scheduled time and does not confirm publication or refresh the page.

**Reading trend** compares the last 7, 28 or 90 complete UTC days with the preceding period of equal length. The default is 28 days. Selecting a period updates the URL, so you can reload or bookmark it. Point at a day or focus the chart and use the arrow keys, Home or End to inspect its date and count.

Recorded views include historical counts for posts that are no longer public. A hollow circle marks a day without a record. A short line marks a recorded zero. When either period has gaps, the Dashboard shows the number of days with records for each period and omits the difference. A dash in a total means there were no records for that interval.

**Popular posts** and **Outdated posts** use the same complete UTC days as the chart. Each list shows up to five currently published posts with positive recorded views in that period. The outdated list ranks only posts marked **Outdated**. A post can appear on both lists. Ties favor the most recently published post, then the lower post ID. When a period has no eligible posts, the list shows an empty-state message. The site total includes more than these lists and may include historical views of posts no longer public. Select a title to read the article in a new tab or use the pencil button to edit it.

**Calendar totals** stay fixed when you switch periods. Yesterday is a complete UTC day. The week starts on Monday. This week, month and year include today's recorded views through the time the Dashboard loaded.

Under **Recently published**, **Total views** is the cumulative count for each post. A dash means there is no stored counter. Turning off view counting hides the chart, rankings and view metrics. **Approved comments** counts approved top-level comments and excludes replies. This column appears only when built-in comments are enabled.

## Saving Blog Settings

Switches and selections save immediately except for color schemes. Use **Save** for edits in **Change** dialogs. In script editors, **Clear** empties the editor and **Save** applies it.

On **Appearance**, select a color scheme to preview it with localized sample posts. **Home** and **Article** use saved custom CSS when enabled. The contrast indicator compares the accent color with white text and does not evaluate CSS overrides. **New color** accepts a six-digit hex value with or without `#`. **Save and preview** adds the color to your library without activating it.

**Apply color scheme** changes the blog and admin colors. **Discard preview** returns to the active scheme. **Undo** restores the previous scheme while this page remains open and that scheme still exists. Switch to another scheme before deleting an active custom color. Custom CSS saves independently of color selection.

On **Menus**, edit the custom items in a page-local draft. Drag a top-level item by its grip to reorder it, or focus the grip and press Up or Down. Dropdown links are listed by title. Turning off **Show custom items** hides them in the preview and keeps their configuration in the draft. The desktop and mobile previews also show the built-in Categories, Tags, and Archive entries.

Select **Publish changes** to apply the entire draft to visitors. **Discard changes** restores the last confirmed publication. Removal and **Clear custom menu** affect the draft until it is published. If another tab has published a different menu, the editor keeps your draft and lets you discard it to load the latest publication. Check the public navigation if a publication could not be confirmed. The page keeps the draft so you can review or retry it.

| Setting | When it takes effect |
| --- | --- |
| Rendering, theme, and feed options | On subsequent requests, subject to external cache lifetimes. |
| Sitemap switch | On subsequent requests. The disabled sitemap returns HTTP 404. |
| Watermark and original-image retention | On future uploads. |
| Notification switches | On future enqueue decisions. Queued email retains its recipient and content. |
| Notification sender display name | On new notifications only. Queued messages keep their saved name. |

Runtime settings and caches are local to the application process. See [Deployment](../README.md#deployment).

## Default Post Editor

New installations start with Markdown and include a Markdown welcome post. Choose Markdown or HTML under **Settings > Content > Default editor**. The selection applies to new posts immediately. Existing posts retain their content type. Upgrades preserve the configured editor. Existing sites still fall back to HTML when the editor setting is missing or the content settings need repair. See [Writing Markdown posts](writing.md) for formatting examples.

## Authentication

The owner and up to two collaborators use the same email and password sign-in. TOTP is required by default. Set `Authentication:Totp:Required` to `false` to disable TOTP during local sign-in, including for accounts with an enrolled authenticator. Sign-in and authenticator screens use the desktop layout. `Authentication:LocalAccountRateLimit` defaults to 10 attempts per minute, per client IP during setup and per account/IP during sign-in, TOTP verification, collaborator password changes and collaborator management.

Use **Remember this device** only on trusted devices. The browser's protected HTTPS cookie skips TOTP for 30 days and survives sign-out. Sign-in still requires the password. Changing the password or email, resetting the authenticator, or clearing the cookie ends device trust.

The owner manages collaborators under **Account Settings → Collaborators**. Creation and changes require fresh owner password and applicable TOTP proof. Give the collaborator their temporary password securely. It has no time-based expiry and must be changed before they can manage content. Account and credential changes revoke the affected collaborator's prior sessions and remembered devices. A disabled account still occupies a slot. Deleting it frees the slot and preserves its activity history. Collaborators can change their own password from the account menu. The owner handles lost passwords, lost authenticators and email changes.

Collaborators can manage all posts, pages, categories, tags and built-in comments, including scheduling, restoring recycled content, uploading article images and viewing commenter email addresses and IPs. The owner manages settings, menus, widgets, site assets, activity history, exports and account administration. Permanent deletion and emptying of post and page recycle bins are owner-only.

Treat collaborators as trusted publishers. They can use the existing HTML, embeds and per-page CSS. Content served on the blog origin can interact with a viewer's signed-in session. Give accounts only to people you trust with that publishing capability.

In the owner's **Account Settings**, email changes and authenticator resets require the current password. Email changes revoke sessions and retain TOTP. An authenticator reset ends local sessions so the owner can re-enroll. A password change refreshes the current session.

Data Protection stores keys in `DataProtectionKeys` (`data_protection_keys` on PostgreSQL). The stable `Moonglade` application name lets cookies, antiforgery tokens, and temporary proofs work across container replacements using the same database. Sign in again after the first upgrade from container-local keys.

Under **Account Settings → Third-party sign-in**, configure one public HTTPS OpenID Connect provider, register the site's `/signin-oidc` callback, and confirm the owner binding. Choose a provider that honors `prompt=login` for reauthentication on each sign-in. A bound identity can sign in as the owner. Unbinding the account or deleting the provider revokes its Moonglade sessions. Unbinding retains the provider configuration for binding another identity.

When saving changes to an existing provider or unbinding its account, enter your authenticator code in the verification dialog. If you haven't enrolled an authenticator, enter your current password.

Preserve the key table when backing up or restoring the database. It also holds the keys needed to decrypt the OIDC client secret under `Moonglade.OidcCredentials`. If the OIDC key is lost, save the client secret again in Account Settings. Restrict database and backup access and use encryption at rest to protect the stored keys.

## Activity Log Export

In **Activity Logs**, apply the event and date filters, then select **Export CSV**. The download includes all matching records across all pages, newest first. With no filters applied, it includes the entire history.

The UTF-8 CSV uses English headers and activity descriptions, ISO 8601 UTC timestamps, and one row per event. The `Details` column contains JSON, including any recorded setting changes. Treat the file as private because it can include account IDs, IP addresses and user agents.

## Comments

Configure review, keyword moderation, and Markdown links at `/admin/settings/comment`. Links appear as Markdown text by default on public and admin pages and in new emails. Enabled links use URL validation and `rel="nofollow ugc noopener noreferrer"`.

Open `/admin/comments` for **All**. Choosing **Unpublished** or **Approved** updates the URL so the status survives refresh. For example, `/admin/comments?status=unpublished` opens **Unpublished** directly. Search by author, comment text, or article title. Use **Filter** to select an exact article or narrow the results by visitor, content, or date.

Select a comment and approve it before sending a reply. Approval and unpublishing save an activity entry with the state change. Unpublishing hides the comment and its replies from the public article while keeping their history in the inbox. Drafts stay with their comments while you browse the inbox. The browser warns before discarding them when you leave or reload. If the inbox cannot confirm a save, **Retry reply** checks the same submission even after the comment is unpublished. The inbox indicates when a reply may notify the visitor. A saved reply is independent of email delivery.

Open **Multi-select** to delete several comments from the current results page. Check the selection count and the confirmation before deleting. Deletion permanently removes the selected comments and their replies.

| Host option | Default behavior |
| --- | --- |
| `CommentRateLimit` | Allows five submissions per client IP and post in a ten-minute fixed window. |
| `CommentSubmissionGuard` | Rejects submissions with a filled honeypot field. |

Each section has an `Enabled` switch. Comments can be submitted as soon as the form loads or after leaving it open.

## Page Cache Durations

Set the root-level host options `PostCacheMinutes`, `PagesCacheMinutes`, and `WidgetCacheMinutes` in the application configuration. The shipped settings use 20 minutes for posts and standalone pages and 30 minutes for sidebar widgets and the hot-tag block. All three settings must be positive whole minutes. A missing or invalid value prevents the web host from starting.

## Image Storage

Configure two writable, durable, absolute filesystem roots that do not overlap.

| Option | Purpose |
| --- | --- |
| `ImageStorage:FileSystemPath` | Public processed images served at `/image/{filename}`. Compose mounts `/app/images`. |
| `ImageStorage:OriginalFileSystemPath` | Private originals when retention is enabled. Compose mounts `/app/images-origin`. |

Empty paths use `moonglade/images` and `moonglade/images-origin` under the user profile. Deploy with explicit persistent paths. Moonglade validates upload content and sanitizes SVGs.

With CDN delivery enabled, posts and feeds use CDN URLs and `/image/{filename}` redirects to the CDN. Expose only the public root, preserve filenames and media types, and publish only complete files. The owner avatar is served from account storage at `/avatar`. [Cloudflare R2 mount example](cloudflare-r2-image-storage.md)

## Security HTTP Headers

Moonglade emits `X-Content-Type-Options: nosniff`. Set `EnableCSP` to `true` and supply `CSPValue` to add a Content Security Policy.

With OIDC and a CSP `form-action` directive, allow the provider's authorization endpoint origin alongside `'self'` so the browser can follow the redirect during account binding.

## Email Notifications

Configure SMTP in `Email` and restart. At `/admin/settings/notification`, set the sender display name, enable notifications, and send a test email. A blank display name blocks all new notifications, including test sends. Pending messages retain the original recipient and sender display name.

| Option | Purpose |
| --- | --- |
| `Enabled` | Enables email capability by default. Set to `false` to disable it explicitly. |
| `SmtpServer`, `SmtpPort` | SMTP endpoint. Port 465 uses implicit TLS. On other ports, `EnableSsl=true` requires STARTTLS and `false` uses STARTTLS when offered and otherwise allows an unencrypted connection. |
| `SmtpUserName`, `SmtpPassword` | SMTP credentials. Supply the password through deployment secrets, for example `Email__SmtpPassword`. |
| `SmtpSenderAddress` | Bare email address used in the sender headers and SMTP envelope. Blank values use `SmtpUserName`. |

Disabled or invalid SMTP configuration leaves the site online and pending mail in the database outbox. New notifications and test sends are unavailable until valid configuration is applied and the app restarts. A successful test request confirms that the message was queued. Check the inbox to confirm delivery.

### Upgrading email delivery

Stop all instances and back up the existing database. Apply [script 19](../database/README.md#litebus-outbox-storage-19), [script 20](../database/README.md#remove-legacy-email-outbox-20) and [script 21](../database/README.md#litebus-outbox-key-21) in order as applicable before starting the new Web host. Script 20 removes the empty legacy queue and stops if it contains any rows. No old messages are imported. Remove `Email:OutboxWorker` and any corresponding environment variables. Configure the LiteBus options below and restart the host.

| Setting | Default | Purpose |
| --- | --- | --- |
| `LiteBus:Outbox:Host:PollInterval` | `00:00:30` | Polling interval. LiteBus can adapt polling when idle. |
| `LiteBus:Outbox:Processor:Retry:MaxAttempts` | `3` | Total attempts per message, including the first. Permanent errors go directly to dead letter. |
| `LiteBus:Outbox:Processor:Retry:InitialDelay` | `00:01:00` | Initial retry delay. Exponential backoff and jitter affect the actual wait. |
| `LiteBus:Outbox:Cleanup:Retention` | `30.00:00:00` | Keep successful deliveries for 30 days. For seven days set `LiteBus__Outbox__Cleanup__Retention=7.00:00:00`. |
| `LiteBus:Outbox:Cleanup:Interval` | `01:00:00` | How often LiteBus checks for expired successful deliveries. |

LiteBus keeps pending, leased, retryable and dead-lettered messages. Review dead letters manually. Restrict database access because message bodies and addresses remain stored.

Comments are saved before notifications are queued. If enqueueing fails, the comment keeps its normal review status and the application logs the comment ID. The notification can be lost. Once queued, delivery is at least once. An interruption after SMTP acceptance can cause a duplicate.

## Widget Placement

In `/admin/widgets`, add a widget by type or select one in **Sidebar structure** to edit its content. To reorder widgets or move them between regions, drag the handle beside a widget in **Sidebar structure**. The regions are Before Profile, After Profile (API: `BeforeTags`), Before Categories, and After Categories. Built-in anchors reflect existing settings and remain read-only. Edits, removals, and type changes stay in a page draft until Save changes replaces the complete collection. Undo restores staged widget removals; Discard changes restores the loaded baseline. Titles allow 128 characters and each widget content allows 2000 characters.

**Hot Tags** shows up to 1–20 tags ranked by post count. New widgets default to 10. The default title `Tags` follows the visitor's language; custom titles appear as entered. Clear **Show on blog** to hide the widget without losing its count or placement.

The isolated, noninteractive preview uses the actual public sidebar templates, current theme and saved custom CSS. It follows draft changes without saving. Invalid fields or preview failures retain the last successful preview with an out-of-date notice; use Refresh preview to retry. Preview immediately reflects saved custom CSS; public tabs retain the existing one-hour stylesheet cache and may need a fresh asset cache for comparison. Link List respects each link's opening switch; legacy links without a stored switch retain their new-tab default.

## Widgets API

Administrator-only `GET /api/widgets` returns an uncached complete `{ "widgets": [...] }` collection, including disabled widgets in canonical sidebar order. Antiforgery-protected `PUT /api/widgets` atomically replaces that collection and returns the canonical saved envelope. The application serializes collection reads and saves in its process. `POST /api/widgets/preview` accepts the same editable envelope and returns uncached HTML without saving widgets, settings or activity. Other APIs are unchanged; the old widget list/detail and individual create/update/delete routes are retired.

Every entry must explicitly include all seven editable fields:

```json
{
    "widgets": [
        {
            "id": "10000000-0000-0000-0000-000000000001",
            "title": "Links",
            "widgetType": "LinkList",
            "region": "AfterCategories",
            "sortOrder": 0,
            "isEnabled": true,
            "contentCode": "[]"
        }
    ]
}
```

IDs must be unique nonempty GUIDs and stay stable across retries. Types are `LinkList`, `ImageLink`, `ButtonLink` and `HotTags`; `contentCode` is the corresponding JSON string, limited to 2000 characters per widget. Empty link lists are valid; images require an image URL, button lists contain one to three buttons and hot tags require an integer count from 1 to 20 (for example `{"count":10}`). Titles are required, trimmed and limited to 128 characters. Missing/null/incomplete envelopes, invalid values or malformed type content return HTTP 400 with field errors such as `Widgets[index].ContentCode[item].Name`, before mutation. There is no widget/link count cap beyond existing host request limits.

Regions are `BeforeProfile`, `BeforeTags`, `BeforeCategories` and `AfterCategories`; submitted `sortOrder` is an integer from 0 through 2147483647. Within each region, submitted array position breaks order ties; saved orders become contiguous from zero. `displayOrder` is retired. An explicit empty array deletes every widget. Omitted IDs are deleted, absent IDs are created/restored and matching IDs are updated. The later successful whole-page save replaces earlier additions and deletions. Surviving IDs retain creation UTC; new/restored IDs receive current server UTC. Responses also include server-owned `contentType` and `createdTimeUtc`, which clients cannot overwrite.

An uncertain save retains the draft and requires explicit whole-page overwrite confirmation before retry. A successful save returns the saved collection and advances the public widget cache generation on that instance. Previous entries expire on their existing schedule. Activity dispatch failures preserve successful persistence. Follow the [database upgrade and recovery guide](../database/README.md#widget-regionorder-upgrade-12) when installing the matching schema and application.

## Protocols & Standards

| Endpoint | Purpose |
| --- | --- |
| `/rss`, `/atom`, `/opml` | Feeds and subscriptions |
| `/opensearch` | OpenSearch discovery |
| `/webmention` | Webmention reception |
| `/sitemap.xml`, `/robots.txt` | Crawler discovery and directives |

Moonglade no longer serves a FOAF profile or emits the `keywords` HTML meta tag. Existing installations can keep the old settings JSON. The application ignores `enableFoaf` and `metaKeyword`.

Site search matches post titles, abstracts, tags and categories. Post editing and exports no longer include a separate keywords field. The [post keywords upgrade](../database/README.md#remove-post-keywords-22) discards historical search aliases. Article structured data still uses public tags.

Incoming and outgoing Webmentions require public HTTP or HTTPS addresses. To receive Webmentions, set **SEO → Canonical URL prefix** to the site's public HTTP(S) base URL, including any application path (for example, `https://example.org/blog/`). Do not include credentials, a query, or a fragment. A missing or invalid prefix causes `/webmention` to reject submissions with HTTP 400. The receiver never falls back to the request host. It accepts only targets under that prefix with the same scheme, hostname, and effective port, pointing to a published, non-deleted post.

Incoming Webmentions use the `Webmention:SourceRateLimit` fixed window, which defaults to 10 submissions per source hostname every 10 minutes. The limiter uses separate windows for different quota and duration settings. An exhausted quota returns HTTP 429.

Site verification files are served at the URL root. Set **Canonical URL prefix** in SEO settings to the public HTTP or HTTPS base URL, including any base path. Publication notifications prefer this URL. If it is empty, manual saves and Publish Now use the request origin. Automatic publication has no request origin, so it logs a warning and skips notifications without affecting publication or activity history.

Editor publication, edits to published articles, Publish Now and automatic publication queue outgoing Webmentions when enabled. With `IndexNow:ApiKey` configured, first publication submits immediately. Republication and published edits submit only when more than `IndexNow:MinimalIntervalMinutes` have elapsed since the previous modification, or when there is no previous modification time. Saving or scheduling a draft does not notify either service. Delivery is best effort through the in-memory queue.

## Health Checks

- `GET /health` checks application liveness. Compose uses this endpoint for the web container.
- `GET /health/ready` checks readiness, including database connectivity.
