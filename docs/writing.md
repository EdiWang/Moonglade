# Writing Markdown posts

Choose Markdown in the post editor. Preview the post before publishing. See [Default post editor](operations.md#default-post-editor) to change the default for new posts.

Use the top bar to return to the list, save, preview or publish. **More actions** contains navigation and account links, plus **Unpublish** for published posts. Enter the abstract at the top of the right sidebar. The bottom bar shows the source format, an estimated word count, reading time and the auto-save switch for ordinary drafts.

The editor estimates reading time locally at 225 words per minute. It counts Han characters and kana individually and skips common code blocks. Complex formatting can produce a different estimate from the saved draft list.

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
