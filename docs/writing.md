# Writing Markdown posts

For a new post with an empty body, open **More actions** and choose **Switch to Markdown** or **Switch to HTML**. The bottom bar shows the current format and why it is locked. Once the post is saved, clearing the body does not unlock the format. Preview the post before publishing. See [Default post editor](operations.md#default-post-editor) to change the default for new posts.

Use the top bar to return to the list, save, preview or publish. **More actions** contains navigation and account links, plus **Unpublish** for published posts. The bottom bar shows the source format, an estimated word count, reading time and the auto-save switch for ordinary drafts.

Save an ordinary draft with just a title or body. The slug can be empty, but if supplied it must contain only lowercase letters, digits and hyphens. Preview also saves the draft. **Untitled post** and the short body excerpt in the draft list are display aids only.

Publishing, scheduling and updating a published or scheduled post require a title, body, valid slug and abstract. Clearing the slug after unpublishing releases the old address and can break external links. Supply a valid slug before publishing again.

The editor estimates reading time locally at 225 words per minute. It counts Han characters and kana individually and skips common code blocks. Complex formatting can produce a different estimate from the saved draft list.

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
