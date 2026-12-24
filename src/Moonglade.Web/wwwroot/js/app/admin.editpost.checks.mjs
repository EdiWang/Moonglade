export function validPostSlug(slug) {
    return typeof slug === 'string' && /^[a-z0-9][a-z0-9-]{0,127}$/.test(slug);
}

export function hasPostBody({ editorContent, contentType }) {
    const body = contentType === 'html'
        ? editorContent.replace(/<\/?(?:p|br|div|span|strong|em|h[1-6]|ul|ol|li|blockquote|pre|code)\b[^>]*>|&nbsp;|&#160;|[\u200B\uFEFF]/gi, '')
        : editorContent;
    return !!body.trim();
}

// Keys map to localized labels on the panel. Keep the server authoritative for tag normalization.
export function publishIssues(post, tags, categories) {
    const errors = [];
    const suggestions = [];
    if (!post.title.trim() || post.title.length > 128) errors.push('title');
    if (!hasPostBody(post)) errors.push('body');
    if (!post.abstract.trim() || post.abstract.length > 1024) errors.push('abstract');
    if (!validPostSlug(post.slug)) errors.push('slug');
    if (post.author.length > 64) errors.push('author');
    if (!/^[a-z]{2}-[a-zA-Z]{2,4}$/.test(post.languageCode)) errors.push('language');
    if (tags.join(',').length > 128 || tags.some(tag =>
        !/^(?:[a-zA-Z0-9.+#\s-]{1,32}|[\u4e00-\u9fff]{1,32})$/.test(tag.trim()))) errors.push('tags');
    if (!categories.length) suggestions.push('categories');
    if (!tags.length) suggestions.push('noTags');
    return { errors, suggestions };
}
