import bicep from '../3rd/highlight.bicep.js'
import kusto from '../3rd/highlight.kusto.js'

export function renderCodeHighlighter(root = document) {
    const pres = root.querySelectorAll('pre');
    pres.forEach(pre => {
        if (pre.classList.contains('mermaid')) {
            return;
        }

        // Find <pre> that doesn't have a <code> inside it.
        if (!pre.querySelector('code')) {
            const code = document.createElement('code');
            while (pre.firstChild) {
                code.appendChild(pre.firstChild);
            }
            pre.appendChild(code);
        }

        // For code that can't be automatically detected, fall back to use XML
        if (pre.classList.contains('language-markup')) {
            pre.querySelector('code').classList.add('lang-xml');
        }
    });

    hljs.registerLanguage('bicep', bicep);
    hljs.registerLanguage('kusto', kusto);

    const codeBlocks = root.querySelectorAll('pre code');
    codeBlocks.forEach(block => {
        if (block.classList.contains('language-mermaid') || block.classList.contains('lang-mermaid')) {
            return;
        }

        hljs.highlightElement(block);
    });
}

export function renderLaTeX(selector, root = document) {
    const codeBlocks = root.querySelectorAll(selector);
    codeBlocks.forEach(block => {
        const latex = block.textContent.trim();
        const container = document.createElement('div');
        try {
            katex.render(latex, container, { output: 'mathml' });
            block.parentNode.replaceWith(container);
        } catch (error) {
            console.error(error);
        }
    });
}
