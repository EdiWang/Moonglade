# Writing Markdown posts

For a new post with an empty body, open **More actions** and choose **Switch to Markdown** or **Switch to HTML**. The bottom bar shows the current format and why it is locked. Once the post is saved, clearing the body does not unlock the format. Preview the post before publishing. See [Default post editor](operations.md#default-post-editor) to change the default for new posts.

Use the top bar to return to the list, save, preview or publish. **More actions** contains navigation and account links, plus **Unpublish** for published posts. The bottom bar shows the source format, an estimated word count, reading time and the auto-save switch for ordinary drafts.

Save an ordinary draft with just a title or body. The slug can be empty, but if supplied it must contain only lowercase letters, digits and hyphens. **Untitled post** and the short body excerpt in the draft list are display aids only.

Publishing, scheduling and updating a published or scheduled post require a title, body, valid slug and abstract. Clearing the slug after unpublishing releases the old address and can break external links. Supply a valid slug before publishing again.

The editor estimates reading time locally at 225 words per minute. It counts Han characters and kana individually and skips common code blocks. Complex formatting can produce a different estimate from the saved draft list.

## Publish or schedule

Choose **Publish** to review all required changes. Select an issue to jump to its field. Categories and tags are optional. **Website preview** opens a snapshot in a new tab. Closing the panel with **Close** or Escape keeps your choices while this editor stays open. **Cancel** discards pending choices without changing the saved schedule.

Choose **Publish Now** or **Schedule Publish** and review **Include in feed and sitemap** before confirming. For a schedule, check the local date, UTC offset, time remaining and other posts that day. Shortcuts use the existing future schedule or the current time as their starting point. Choose another time if a clock change skips or repeats your selection. If a request fails, review the error and retry with your choices intact.

To change a scheduled post, choose **Publish** and then **Reschedule** or **Publish Now**. Both submit the current editor content. To remove a schedule, first save any changes with **Update**, then choose **Publish**, **Cancel schedule** and confirm. The editor reloads the ordinary draft.

## Update a published post

Select **Published** to open the live article. **Website preview** shows your current edits in a separate tab. Readers continue to see the saved version until you confirm an update.

Choose **Update** or press Ctrl+S (Command+S on macOS) to compare the current input with the last version loaded or saved in this editor. The panel lists changed fields and shows removed (−) and added (+) lines of Markdown or HTML source. Expand the unchanged lines for more context. **Cancel** returns to editing. **Discard changes** asks before loading the latest server version, including changes made by another editor.

Changing the title never rewrites a published post’s slug. To change the permalink, unlock the slug in **Post settings**, edit it and confirm the old and proposed addresses in the update panel. Existing links can break. The server can append a suffix if the proposed address is taken. **Confirm update** preserves the original publication time and makes the changes visible immediately. If another writer saved first, the editor pauses saving and keeps your input available to copy or save as a new draft.

## Outline and focus mode

Choose **Outline** to navigate Markdown or rich HTML headings. The outline ignores code samples. The arrows fold branches in the outline only. A warning marks a skipped level, treating the post title as H1. Select a heading to move to that section. In Preview the outline follows the rendered body. In Split it opens temporarily over the editor and closes after a jump.

**Focus mode** centers the writing surface and hides both panels and formatting toolbars. Save, update confirmations, conflict controls and save status remain available. Press Esc or choose **Exit focus mode** to restore the previous view and panels. Close any open dialog or search panel first.

**Writing preferences** controls the text width, font size and line height. Markdown also supports line numbers and wrapping. Automatic width uses the available space in the normal view and up to 960 pixels in focus mode. Split uses the divider for width. The browser remembers these preferences and the normal outline switch locally. They do not change the published article.

## Markdown tools

Use **H** for headings 1 through 6. The list and quote buttons act on whole lines. Select text and press Ctrl+B, Ctrl+I or Ctrl+K for bold, italic or a link. On macOS use Command instead of Ctrl. The toolbar also inserts strikethrough, inline code, fenced blocks with a language, a table, a divider and a Mermaid diagram.

Choose **Published post** to search titles and slugs. The link uses the selected text or the post title and points to the site-relative article path. Changing the linked post's address later can break the link.

Use **Image**, paste a screenshot or drop image files into the editor. Uploads start immediately. Each batch shows progress, and **Retry** sends only failed files. Images use the filename as alternative text. Put the caret inside an inserted image and choose **Image** to edit the description, or edit the Markdown directly. Uploading stores files independently of saving the draft.

## Preview before saving

Choose **Edit** to write, **Split** to see the rendered body beside the source, or **Preview** to read the body at full width. All three views share the title. In Split, the preview updates about 400 ms after you stop typing. If an update fails, choose **Retry** to refresh it without losing your edits.

Returning to **Edit** releases the rendered preview. Reopening it renders the current text again and restores the relative reading position. In **Split** with **Sync scrolling** enabled, the preview follows the editor position.

Drag the divider or focus it and press the left or right arrow key. **Sync scrolling** links the panes by percentage in both directions. Turn it off to read a different section while writing. The browser remembers your view, divider position and sync preference. Split temporarily hides a pinned settings panel. Open settings as an overlay while writing, then leave Split to restore the pinned panel.

Choose **Website preview** to open a snapshot of the editor in a new tab. You can preview a new post, a draft, a scheduled post or unpublished changes to a live article. The title, slug and abstract can be empty. The snapshot includes the current body and selected tags and categories.

Preview has no save or publish step. Auto save continues independently for eligible drafts. Later edits and saves leave the open snapshot unchanged. Choose **Website preview** again to see the latest edits. The URL alone cannot reopen or share the snapshot.

The preview uses the site theme and renders Markdown, HTML, images, tables, code highlighting and Mermaid diagrams. It omits active embeds, custom scripts, comments and view tracking. Navigation and forms are inactive, and some custom HTML styles may look different.

## Auto save and recovery

New posts and ordinary drafts save automatically after four seconds of inactivity or 30 seconds of continued editing. Auto save starts enabled and remembers your choice in this browser. Press Ctrl+S or Cmd+S to save immediately. If a save is running, the shortcut queues changes made since it began. The bottom bar shows pending changes, progress, the last successful save time and failures.

While offline, continue editing in the same tab. When the connection returns, auto save resumes for eligible drafts. An existing draft retries transient auto-save failures after 5, 10 and 20 seconds. If the first save is unconfirmed, check the draft list before retrying to avoid creating a duplicate.

This browser keeps unsaved changes to new posts and ordinary drafts for up to seven days, even with auto save disabled. Reopen the same draft or the new post editor with the same account and browser profile to restore a local copy. A successful save clears the saved changes. **Later** keeps the copy and **Discard local copy** removes it. Copies are stored locally in plain text and survive sign-out. Anyone with access to the browser profile may be able to read them. Published posts and scheduled drafts require manual updates and have no local recovery.

If the article changed elsewhere, saving pauses. **Copy content** copies the source, **Save as new draft** preserves your edits in a separate draft, and **Load latest version** discards your edits after confirmation.

## Post settings

Select **Post settings** to open a temporary panel over the editor. **Pin panel** reserves space alongside the text and remembers the choice in this browser. Closing a pinned panel hides it for this session. Unpin it to start with the panel closed next time. Press Escape in the panel to return to writing.

- **Post details** contains the abstract, categories and tags.
- **Permalink and search** previews the URL using the original publication date, the scheduled date or today's date in UTC. The final URL may change if publication occurs on another day or the slug is already taken.
- **Author and language** and **Post options** contain the byline, language, comment and display settings. The outdated flag appears for previously published posts and posts already marked outdated.
- **Technical details** shows the read-only source format and, after saving, the post ID and timestamps in local time.

## Markdown post formatting

Use `~~outdated text~~` for strikethrough. Comments display the tildes literally.

## Markdown post colors

Apply a color to a phrase or link without writing HTML. For example, paste these lines into a Markdown post.

```markdown
::Important text::{.post-red}

[Read the guide](https://example.com){.post-blue}

::Updated today::{.post-highlight}

::Check the deadline::{.post-highlight-red}
```

| Purpose | Classes |
| --- | --- |
| Text and links | `.post-red`, `.post-orange`, `.post-gold`, `.post-green`, `.post-blue` |
| Secondary text | `.post-muted` |
| Background | `.post-highlight`, `.post-highlight-red` |

Moonglade renders these colors in posts, post previews and full feeds. Comments and standard Markdown readers do not support the color syntax. Include the meaning in the words so the message remains clear without color.
