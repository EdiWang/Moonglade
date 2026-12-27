import assert from 'node:assert/strict';
import test from 'node:test';
import { changedFields, createReviewMixin, sourceDiff } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.review.mjs';

test('diff preserves both sources including empty lines, HTML, and moved or repeated sections', () => {
    for (const [before, after] of [
        ['one\ntwo\nthree', 'one\nnew\nthree\n'],
        ['<p>One</p>', '<p>Two &amp; three</p>'],
        ['a\nb\nc\na', 'c\nb\na\nb'],
        ['\n\n', ''], ['', 'text\n\n'],
        ['a\n'.repeat(1000), 'intro\na\n'.repeat(2) + 'a\n'.repeat(999)],
        ['\r\n# Before\r\n', '\n# After\n']
    ]) {
        const groups = sourceDiff(before, after);
        const rebuild = omit => groups.filter(group => group.kind !== omit).map(group => group.text).join('\n');
        assert.equal(rebuild('added'), before);
        assert.equal(rebuild('removed'), after);
    }
});

test('long context is folded without hiding a changed line', () => {
    const unchanged = Array.from({ length: 3000 }, (_, i) => 'Line ' + i).join('\n');
    const groups = sourceDiff('old\n' + unchanged, 'new\n' + unchanged);
    assert.deepEqual(groups.map(g => [g.kind, g.count]), [
        ['removed', 1], ['added', 1], ['context', 2], ['fold', 2996], ['context', 2]
    ]);
});

test('field comparison identifies same-name categories and distinguishes false from empty', () => {
    const categories = [1, 2].map(id => ({ id, displayName: 'A, B' }));
    const saved = { selectedCatIds: [1], title: 'Title', enableComment: false, abstract: '', slug: 'old' };
    const current = { ...saved, selectedCatIds: [2], enableComment: true, abstract: 'Summary', slug: 'new' };
    assert.deepEqual(changedFields(saved, current, categories, { yes: 'Yes', no: 'No' }), [
        { key: 'abstract', before: '—', after: 'Summary' },
        { key: 'selectedCatIds', before: 'A, B (#1)', after: 'A, B (#2)' },
        { key: 'enableComment', before: 'No', after: 'Yes' }
    ]);
});

function reviewEditor() {
    const saved = { title: 'Original', editorContent: 'Body', slug: 'original', postStatus: 'Published' };
    return {
        ...createReviewMixin(),
        formData: { ...saved },
        lastSavedSnapshot: JSON.stringify(saved),
        tagInput: { commit() {} }, categoryInput: { commit() {} },
        syncEditorContent() {}, validatePostForm: () => true,
        createPostRequestData() { return this.formData; },
        createPostSnapshot(data = this.formData) { return JSON.stringify(data); },
        $refs: { updatePanel: { dataset: {}, showModal() { this.open = true; } }, updateBody: {} },
        writes: [],
        savePost(action) { this.writes.push(action); }
    };
}

test('review requires an explicit decision for each permalink and rejects unreviewed edits', async () => {
    const editor = reviewEditor();
    editor.reviewUpdate();
    await editor.submitUpdate();
    assert.equal(editor.hasChanges(), false);
    editor.formData.slug = 'first';
    editor.reviewUpdate();
    await editor.submitUpdate();
    assert.deepEqual(editor.writes, []);
    editor.linkConfirmed = true;
    editor.formData.slug = 'second';
    await editor.submitUpdate();
    assert.equal(editor.linkConfirmed, false);
    assert.deepEqual(editor.writes, []);
    editor.linkConfirmed = true;
    await editor.submitUpdate();
    assert.deepEqual(editor.writes, ['save']);
    editor.clearReview();
    assert.equal(editor.hasChanges(), false);
});

test('conflict blocks submission and successful snapshots become the new comparison baseline', async () => {
    const editor = reviewEditor();
    editor.formData.title = 'Next';
    editor.reviewUpdate();
    editor.conflict = true;
    await editor.submitUpdate();
    assert.deepEqual(editor.writes, []);
    editor.conflict = false;
    editor.lastSavedSnapshot = editor.createPostSnapshot();
    editor.formData.title = 'Third';
    editor.reviewUpdate();
    assert.deepEqual(editor.changes, [{ key: 'title', before: 'Next', after: 'Third' }]);
});
