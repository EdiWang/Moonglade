import { renderCodeHighlighter, renderLaTeX } from './post.highlight.mjs';
import { renderMermaid } from './post.mermaid.mjs';
import { resizeImages } from './post.imageutils.mjs';

// Parse the encoded server render in an inert document. Only passive article markup
// enters the site layout, without event handlers, form controls, names or navigations.
const elements = new Set(('a abbr address article aside b bdi bdo blockquote br caption cite code col colgroup ' +
    'dd del details dfn div dl dt em figcaption figure footer h1 h2 h3 h4 h5 h6 header hr i img ins kbd ' +
    'li main mark ol p pre q rp rt ruby s samp section small span strong sub summary sup table tbody td ' +
    'tfoot th thead time tr u ul var wbr').split(' '));
const attributes = new Set(['alt', 'title', 'colspan', 'rowspan', 'scope', 'start', 'lang', 'dir', 'open']);
const colorProperties = ['color', 'background-color', '--post-markdown-dark-color', '--post-markdown-dark-background'];

function previewImage(src) {
    if (!src) return false;
    if (/^data:image\/(?:png|jpeg|gif|webp|avif);base64,/i.test(src)) return true;
    try {
        return ['https:', 'http:'].includes(new URL(src, document.baseURI).protocol);
    } catch {
        return false;
    }
}

function articleContent(html) {
    const template = document.createElement('template');
    template.innerHTML = html;
    for (const node of template.content.querySelectorAll('*')) {
        if (node.namespaceURI !== 'http://www.w3.org/1999/xhtml' || !elements.has(node.localName)) {
            node.remove();
            continue;
        }

        const classes = [...node.classList].filter(name => /^(?:language-|lang-|post-markdown-|table(?:-|$)|mermaid$)/.test(name));
        const colors = colorProperties.map(key => [key, node.style.getPropertyValue(key).trim()]);
        const src = node.getAttribute('src');
        const align = node.style.textAlign;
        for (const name of node.getAttributeNames()) {
            if (!attributes.has(name)) node.removeAttribute(name);
        }
        if (classes.length) node.classList.add(...classes);
        if (['left', 'right', 'center', 'justify'].includes(align)) node.style.textAlign = align;
        for (const [key, value] of colors) {
            if (/^(?:#[\da-f]{3,8}|rgba?\([\d., %]+\)|[a-z]+)$/i.test(value)) node.style.setProperty(key, value);
        }
        if (node.localName === 'img' && previewImage(src)) node.src = src;
    }
    return template.content;
}

const source = document.getElementById('post-preview-source');
source.replaceWith(articleContent(source.content.textContent));
resizeImages('.post-content img');
renderMermaid().catch(err => console.error(err));
renderCodeHighlighter();
renderLaTeX('pre.language-latex code');
