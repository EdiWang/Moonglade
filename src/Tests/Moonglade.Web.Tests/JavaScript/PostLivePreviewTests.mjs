import assert from 'node:assert/strict';
import test from 'node:test';
import { createLivePreview, previewQueue, scrollRatio } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.live.mjs';

test('leaving split releases the rendered document and reopening requests a new preview', () => {
    const frame = {
        addEventListener() {},
        hasAttribute() { return this.srcdoc !== undefined; },
        removeAttribute(name) { delete this[name]; }
    };
    const editor = {
        ...createLivePreview(),
        $refs: {
            liveFrame: frame, livePane: {}, liveDocument: { innerHTML: '<article></article>' },
            sourcePane: { addEventListener() {}, querySelector() {}, scrollHeight: 500, clientHeight: 100, scrollTop: 200 }
        },
        formData: { contentType: 'markdown' },
        syncEditorContent() {}, $watch() {}, $nextTick(callback) { callback(); }
    };
    editor.setupLivePreview();
    editor.setView('split');
    assert.ok(frame.srcdoc);
    editor.setView('edit');
    assert.equal(frame.srcdoc, undefined);
    assert.equal(editor.sourceScroll().scrollTop, 200);
    editor.setView('split');
    assert.ok(frame.srcdoc);
    editor.destroy();
});

test('live preview coalesces typing and rejects older responses even if abort is ignored', async t => {
    t.mock.timers.enable({ apis: ['setTimeout'] });
    const requests = [];
    const displayed = [];
    const queue = previewQueue((source, format, signal) =>
        new Promise(resolve => requests.push({ source, format, signal, resolve })),
        html => displayed.push(html), assert.fail);

    queue.schedule('first', 'markdown');
    t.mock.timers.tick(350);
    queue.schedule('second', 'markdown');
    t.mock.timers.tick(399);
    assert.equal(requests.length, 0);
    t.mock.timers.tick(1);
    assert.equal(requests[0].source, 'second');
    queue.schedule('<p>third</p>', 'html');
    assert.equal(requests[0].signal.aborted, true);
    t.mock.timers.tick(400);
    assert.equal(requests[1].format, 'html');
    requests[1].resolve('latest');
    await Promise.resolve();
    requests[0].resolve('obsolete');
    await Promise.resolve();
    assert.deepEqual(displayed, ['latest']);
});

test('a failed refresh preserves the last render, retry is immediate and empty content clears it', async t => {
    t.mock.timers.enable({ apis: ['setTimeout'] });
    let html = 'old', failures = 0, calls = 0;
    const queue = previewQueue(async source => {
        if (++calls === 1) throw new Error('offline');
        return source;
    }, value => html = value, () => failures++);
    queue.schedule('new', 'html');
    t.mock.timers.tick(400);
    await Promise.resolve();
    assert.equal(failures, 1);
    assert.equal(html, 'old');
    queue.schedule('new', 'html', true);
    t.mock.timers.tick(0);
    await Promise.resolve();
    assert.equal(html, 'new');
    queue.schedule('   ', 'html');
    assert.equal(html, '');
    queue.schedule('hidden', 'html');
    queue.cancel();
    t.mock.timers.tick(1000);
    assert.equal(calls, 2);
});

test('linked scrolling uses relative progress and clamps overscroll on short documents', () => {
    assert.equal(scrollRatio({ scrollHeight: 500, clientHeight: 100, scrollTop: 300 }), .75);
    assert.equal(scrollRatio({ scrollHeight: 500, clientHeight: 500, scrollTop: 0 }), 0);
    assert.equal(scrollRatio({ scrollHeight: 400, clientHeight: 100, scrollTop: 310 }), 1);
    assert.equal(scrollRatio({ scrollHeight: 400, clientHeight: 100, scrollTop: -10 }), 0);
});
