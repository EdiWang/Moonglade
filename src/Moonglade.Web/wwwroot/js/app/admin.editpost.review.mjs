import { previewPostUrl } from './admin.editpost.properties.mjs?v=2';

// Match lines in increasing order. Limit repeated-line candidates so pasted/generated
// documents cannot cause quadratic work. Unmatched spans still include all source.
function matchingLines(before, after) {
    const positions = new Map();
    after.forEach((line, index) => {
        if (!positions.has(line)) positions.set(line, []);
        positions.get(line).push(index);
    });
    const tails = [];
    before.forEach((line, i) => {
        const matches = positions.get(line);
        if (!matches) return;
        const last = tails.at(-1);
        if (matches.length > 32) {
            let low = 0, high = matches.length;
            while (low < high) {
                const mid = (low + high) >>> 1;
                if (matches[mid] <= (last?.j ?? -1)) low = mid + 1;
                else high = mid;
            }
            if (low < matches.length) tails.push({ i, j: matches[low], previous: last });
            return;
        }
        for (let k = matches.length - 1; k >= 0; k--) {
            const j = matches[k];
            let low = 0, high = tails.length;
            while (low < high) {
                const mid = (low + high) >>> 1;
                if (tails[mid].j < j) low = mid + 1;
                else high = mid;
            }
            if (tails[low]?.j !== j) tails[low] = { i, j, previous: tails[low - 1] };
        }
    });
    const result = [];
    for (let node = tails.at(-1); node; node = node.previous) result.push(node);
    return result.reverse();
}

export function sourceDiff(original, current) {
    const before = original.split('\n');
    const after = current.split('\n');
    const matches = matchingLines(before, after);
    matches.push({ i: before.length, j: after.length });
    const groups = [];
    function add(kind, lines) {
        if (lines.length) groups.push({ kind, count: lines.length, text: lines.join('\n') });
    }
    let left = 0, right = 0, start = 0;
    for (const { i, j } of matches) {
        if (left === i && right === j && left < before.length) {
            left++;
            right++;
            continue;
        }
        const context = before.slice(start, left);
        if (context.length > 6) {
            add('context', context.slice(0, 2));
            add('fold', context.slice(2, -2));
            add('context', context.slice(-2));
        } else add('context', context);
        add('removed', before.slice(left, i));
        add('added', after.slice(right, j));
        start = i;
        left = i + 1;
        right = j + 1;
    }
    return groups;
}

const fields = ['title', 'abstract', 'selectedCatIds', 'tags', 'author', 'languageCode', 'keywords',
    'enableComment', 'featured', 'isOutdated', 'containsAiAssistedContent', 'feedIncluded'];

export function changedFields(saved, current, categories, labels) {
    function display(value) {
        if (Array.isArray(value)) return value.map(id => {
            const name = categories.find(item => item.id === id)?.displayName;
            return name ? name + ' (#' + id + ')' : '#' + id;
        }).join(' · ') || '—';
        if (typeof value === 'boolean') return value ? labels.yes : labels.no;
        return value || '—';
    }
    return fields.filter(key => JSON.stringify(saved[key]) !== JSON.stringify(current[key]))
        .map(key => ({ key, before: display(saved[key]), after: display(current[key]) }));
}

export function createReviewMixin() {
    let reviewed;
    return {
        changes: [],
        sourceChanges: [],
        linkChanged: false,
        linkConfirmed: false,
        updateError: '',

        publicUrl(base) {
            if (!this.publishedUtc || !this.lastSavedSnapshot || this.formData.postStatus !== 'Published') return '';
            const saved = JSON.parse(this.lastSavedSnapshot);
            return previewPostUrl(new URL(base, location.origin), saved.slug, this.publishedUtc);
        },

        reviewUpdate() {
            if (this.isSaving || this.conflict || this.pendingUploads || this.composingBody ||
                this.tagInput.composing || this.categoryInput.composing) return;
            this.syncEditorContent();
            this.tagInput.commit();
            this.categoryInput.commit();
            if (!this.validatePostForm(true, false)) return;
            const saved = JSON.parse(this.lastSavedSnapshot);
            const current = this.createPostRequestData();
            reviewed = this.createPostSnapshot(current);
            const panel = this.$refs.updatePanel;
            this.changes = changedFields(saved, current, this.categories, panel.dataset);
            this.sourceChanges = saved.editorContent === current.editorContent
                ? [] : sourceDiff(saved.editorContent, current.editorContent);
            this.linkChanged = saved.slug !== current.slug;
            this.linkConfirmed = false;
            this.updateError = '';
            if (!panel.open) panel.showModal();
            this.$refs.updateBody.scrollTop = 0;
        },

        clearReview() {
            reviewed = null;
            this.changes = [];
            this.sourceChanges = [];
            this.linkChanged = this.linkConfirmed = false;
            this.updateError = '';
        },

        hasChanges() {
            return this.linkChanged || this.changes.length > 0 || this.sourceChanges.length > 0;
        },

        async submitUpdate() {
            if (!reviewed || this.isSaving || this.conflict || !this.hasChanges() || (this.linkChanged && !this.linkConfirmed)) return;
            this.syncEditorContent();
            if (reviewed !== this.createPostSnapshot()) return this.reviewUpdate();
            this.updateError = '';
            await this.savePost('save');
        }
    };
}
