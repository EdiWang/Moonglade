const mermaidCodeBlockSelector = [
    '.post-content pre code.language-mermaid',
    '.post-content pre code.lang-mermaid'
].join(',');

function getMermaidTheme() {
    return document.documentElement.getAttribute('data-bs-theme') === 'dark'
        ? 'dark'
        : 'default';
}

let loading;
let nextDiagram = 0;

export async function renderMermaid(root = document) {
    const codeBlocks = root.querySelectorAll(mermaidCodeBlockSelector);
    if (!codeBlocks.length) {
        return;
    }

    loading ??= new Promise((resolve, reject) => {
        const script = document.createElement('script');
        script.src = new URL('../3rd/mermaid.min.js', import.meta.url);
        script.addEventListener('load', resolve, { once: true });
        script.addEventListener('error', () => reject(new Error('Failed to load Mermaid.')), { once: true });
        document.head.appendChild(script);
    }).catch(err => {
        loading = undefined;
        throw err;
    });
    await loading;
    if (!root.isConnected) return;

    const mermaid = globalThis.mermaid;
    try {
        mermaid.initialize({
            startOnLoad: false,
            securityLevel: 'strict',
            suppressErrorRendering: root !== document,
            theme: getMermaidTheme()
        });
    } catch (err) {
        console.error(err);
        return;
    }

    const nodes = [];
    codeBlocks.forEach((block) => {
        const pre = block.closest('pre');
        if (!pre) {
            return;
        }

        pre.classList.add('mermaid');
        pre.classList.remove('language-mermaid', 'lang-mermaid');
        pre.textContent = block.textContent.trim();
        nodes.push(pre);
    });

    if (root !== document) {
        // Mermaid measures SVG nodes in the host document. Only transfer the
        // result to the scriptless frame if this render is still displayed.
        for (const node of nodes) {
            if (!node.isConnected) return;
            try {
                const { svg } = await mermaid.render("live-diagram-" + ++nextDiagram, node.textContent);
                if (node.isConnected) node.innerHTML = svg;
            } catch {
                // Incomplete diagrams remain readable as source while typing.
            }
        }
        return;
    }

    try {
        await mermaid.run({ nodes });
    } catch (err) {
        console.error(err);
    }
}
