import { renderCodeHighlighter, renderLaTeX } from './post.highlight.mjs';
import { renderMermaid } from './post.mermaid.mjs';
import { resizeImages } from './post.imageutils.mjs';
import { articleContent } from './post.preview-content.mjs';

const source = document.getElementById('post-preview-source');
source.replaceWith(articleContent(source.content.textContent));
resizeImages('.post-content img');
renderMermaid().catch(err => console.error(err));
renderCodeHighlighter();
renderLaTeX('pre.language-latex code');
