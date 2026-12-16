const prefix = 'moonglade.postEditor.recovery.v1:';
const lifetime = 7 * 86400000;

// Each open editor owns its own copy. Saving one tab must not clear another tab's changes.
export function recoveryStore(storage, account, site, tab) {
    if (!account) throw new Error('Missing account');
    const scope = prefix + JSON.stringify([site, account]) + ':';
    const keyFor = id => scope + (id || 'new') + ':';
    let ownKey;
    let restored;

    function removeIfUnchanged(copy) {
        if (copy && storage.getItem(copy.key) === copy.raw) storage.removeItem(copy.key);
    }

    return {
        find(id, now = Date.now()) {
            let newest;
            for (let i = storage.length - 1; i >= 0; i--) {
                const key = storage.key(i);
                if (!key?.startsWith(scope)) continue;
                const raw = storage.getItem(key);
                let value;
                try { value = JSON.parse(raw); } catch { continue; }
                if (!Number.isFinite(value?.time) || now - value.time >= lifetime) {
                    removeIfUnchanged({ key, raw });
                    continue;
                }
                if (!key.startsWith(keyFor(id)) || value.time <= (newest?.time ?? 0)) continue;
                const body = value.body;
                if (!body || !['markdown', 'html'].includes(body.contentType) ||
                    !['title', 'editorContent', 'pendingTag', 'pendingCategory', 'tags'].every(field => typeof body[field] === 'string') ||
                    !Array.isArray(body.selectedCatIds) || !body.selectedCatIds.every(Number.isInteger) ||
                    (body.version != null && typeof body.version !== 'string')) continue;
                newest = { ...value, key, raw };
            }
            restored = newest;
            return newest;
        },
        write(id, body, now = Date.now()) {
            const key = keyFor(id) + tab;
            storage.setItem(key, JSON.stringify({ time: now, body }));
            if (ownKey && ownKey !== key) storage.removeItem(ownKey);
            ownKey = key;
            removeIfUnchanged(restored);
            restored = null;
        },
        clear() {
            if (ownKey) storage.removeItem(ownKey);
            removeIfUnchanged(restored);
            ownKey = restored = null;
        },
        skip() { restored = null; }
    };
}
