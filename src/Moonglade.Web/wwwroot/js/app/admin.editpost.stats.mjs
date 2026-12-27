// Local estimate for unsaved text. Never render user markup or load embedded resources.
export function estimateWordCount(content, contentType) {
    if (!content) return 0;
    let text = content;
    if (contentType === 'markdown') {
        let fence = '';
        text = text.split(/\r?\n/).map(line => {
            const marker = /^ {0,3}(`{3,}|~{3,})/.exec(line)?.[1];
            if (fence) {
                if (marker?.startsWith(fence) && line.trim() === marker) fence = '';
                return '';
            }
            if (marker) fence = marker;
            return marker || /^(?: {4}|\t)/.test(line) ? '' : line;
        }).join('\n')
            .replace(/(`+)[^`\n]+\1/g, ' ')
            .replace(/(!?)\[([^\]\n]*)\]\([^\n)]*\)/g, (_, image, label) => image ? '' : label);
    }

    text = text.replace(/<!--[^]*?-->|<(pre|code|script|style|template)\b[^>]*>[^]*?<\/\1\s*>/gi, ' ')
        .replace(/<\/?(?:span|a|strong|em|b|i|u|s|mark)\b[^>]*>/gi, '')
        .replace(/<\/?[a-z][^>]*>|&(?:#\d+|#x[\da-f]+|\w+);/gi, ' ');

    // Match the draft list's treatment of Han and kana as individual units.
    let count = 0;
    let inWord = false;
    for (const char of text) {
        if (/[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}]/u.test(char)) {
            count++;
            inWord = false;
        } else if (/[\p{L}\p{N}]/u.test(char)) {
            if (!inWord) count++;
            inWord = true;
        } else if (!/[\p{Mn}'’]/u.test(char)) {
            inWord = false;
        }
    }
    return count;
}
