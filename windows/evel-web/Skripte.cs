namespace EvelWeb;

/// <summary>Die Skripte, mit denen eine Seite beobachtet und gelesen wird. Wortgleich mit der Mac-Fassung (WebPageReader.swift).</summary>
static class Skripte
{
    /// <summary>Beobachtet die Seite von Anfang an, in einer eigenen Umgebung.</summary>
    public const string Beobachte =
    """
    globalThis.evelWeb = {text: '', changed: 0, mutated: performance.now(), isDirty: true, open: 0, asked: 0, timers: 0};
    document.addEventListener('evelweb-start', () => { evelWeb.open++; evelWeb.asked = performance.now() });
    document.addEventListener('evelweb-ende', () => { evelWeb.open-- });
    document.addEventListener('evelweb-timer', () => { evelWeb.timers++ });
    document.addEventListener('evelweb-timer-ende', () => { evelWeb.timers-- });
    new MutationObserver(() => { evelWeb.mutated = performance.now(); evelWeb.isDirty = true })
        .observe(document, {subtree: true, childList: true, characterData: true, attributes: true});
    """;

    /// <summary>Meldet jede Abfrage der Seite und jeden Zeitgeber von einer halben bis 15 Sekunden, solange sie laufen. Muss dafür in der Umgebung der Seite stehen;
    /// fälscht sie die Meldungen, ändert das nur die Wartezeit.</summary>
    public const string Melde =
    """
    (() => {
        const tell = name => document.dispatchEvent(new Event(name));
        const {fetch} = window, {send} = XMLHttpRequest.prototype;
        window.fetch = function (...values) { tell('evelweb-start'); return fetch.apply(this, values).finally(() => tell('evelweb-ende')) };
        XMLHttpRequest.prototype.send = function (...values) {
            tell('evelweb-start');
            this.addEventListener('loadend', () => tell('evelweb-ende'), {once: true});
            return send.apply(this, values);
        };
        const {setTimeout, clearTimeout} = window, timers = new Set();
        const stop = id => { if (timers.delete(id)) tell('evelweb-timer-ende') };
        window.setTimeout = function (act, ms, ...values) {
            if (typeof act !== 'function' || !(ms >= 500 && ms <= 15000)) return setTimeout.call(this, act, ms, ...values);
            const id = setTimeout.call(this, function () { try { act.apply(this, values) } finally { stop(id) } }, ms);
            timers.add(id);
            tell('evelweb-timer');
            return id;
        };
        window.clearTimeout = function (id) { stop(id); return clearTimeout.call(this, id) };
    })();
    """;

    /// <summary>Millisekunden, seit sich der sichtbare Text zuletzt änderte oder die Seite zuletzt Daten oder Skripte bekam, die Länge des Textes und wie viel noch aussteht.</summary>
    public const string Ruhe =
    """
    const state = globalThis.evelWeb;
    if (!state) return [0, 0, 0];
    if (state.isDirty) {
        state.isDirty = false;
        const text = document.body ? document.body.innerText.trim() : '';
        if (text !== state.text) { state.text = text; state.changed = state.mutated; }
    }
    const loaded = performance.getEntriesByType('resource').filter(e => ['script', 'fetch', 'xmlhttprequest'].includes(e.initiatorType))
        .reduce((last, e) => Math.max(last, e.responseEnd), 0);
    const pending = Math.max(state.open, 0) + state.timers;
    // Eine Abfrage, die lange offen bleibt, wartet auf Neuigkeiten und nicht auf den Text der Seite.
    if (state.open > 0 && performance.now() - state.asked < 2000) return [0, state.text.length, pending];
    // Ohne Skripte ändert sich nichts mehr.
    if (!document.scripts.length && document.readyState === 'complete') return [1e6, state.text.length, 0];
    return [performance.now() - Math.max(state.changed, loaded), state.text.length, pending];
    """;

    /// <summary>Der Text als Markdown und wie lang er ohne Menüs und Beiwerk ist. Erwartet `withLinks`.</summary>
    public const string Lies =
    """
    if (!document.body) return ['', 0];
    const length = e => e.innerText.trim().length;
    // Der Hauptteil, wenn die Seite ihn kennzeichnet und er einen nennenswerten Teil des Textes enthält.
    const marked = [...document.querySelectorAll('main,[role=main],article')].sort((a, b) => length(b) - length(a))[0];
    const root = marked && length(marked) > 200 && length(marked) > length(document.body) * 0.3 ? marked : document.body;
    const skipped = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'TEMPLATE', 'SVG', 'CANVAS', 'IFRAME', 'OBJECT', 'EMBED', 'VIDEO', 'AUDIO', 'NAV', 'INPUT', 'SELECT', 'TEXTAREA', 'DIALOG']);
    if (root === document.body) { skipped.add('FOOTER'); skipped.add('ASIDE'); }
    // Cookie-Hinweise, Werbung und Teilen-Leisten, aber nie etwas, das einen großen Teil der Seite ausmacht.
    const clutter = /(^|[-_ ])(cookies?|consent|gdpr|advert|advertisement|ads|share|sharing|social|breadcrumbs?|newsletter|skip-?link)([-_ ]|$)/i;
    const total = length(root);
    const isClutter = e => (clutter.test(`${e.id} ${typeof e.className === 'string' ? e.className : ''}`) || e.getAttribute('role') === 'navigation')
        && e.innerText !== undefined && length(e) < total * 0.3;
    let filtering = true;
    const line = t => t.replace(/\s+/g, ' ').trim();
    const children = e => e.tagName === 'SLOT' && e.assignedNodes().length ? e.assignedNodes() : (e.shadowRoot || e).childNodes;
    const walk = node => {
        if (node.nodeType === 3) return node.data.replace(/\s+/g, ' ');
        if (node.nodeType !== 1) return '';
        const tag = node.tagName.toUpperCase();
        if (skipped.has(tag)) return '';
        const style = getComputedStyle(node);
        if (style.display === 'none' || style.visibility === 'hidden') return '';
        if (filtering && node !== root && isClutter(node)) return '';
        if (tag === 'BR') return '\n';
        if (tag === 'HR') return '\n\n---\n\n';
        if (tag === 'IMG') return line(node.alt || '') ? ` [Bild: ${line(node.alt)}] ` : '';
        if (tag === 'PRE') return '\n\n```\n' + node.innerText.trim() + '\n```\n\n';
        if (tag === 'TABLE' && !node.querySelector('table') && node.rows.length > 1) {
            const rows = [...node.rows].map(r => [...r.cells].map(c => line(walk(c)).replace(/\|/g, '/'))).filter(r => r.some(c => c));
            if (!rows.length) return '';
            const width = Math.max(...rows.map(r => r.length));
            const lines = rows.map(r => '| ' + [...r, ...Array(width - r.length).fill('')].join(' | ') + ' |');
            lines.splice(1, 0, '|' + ' --- |'.repeat(width));
            return '\n\n' + lines.join('\n') + '\n\n';
        }
        const inner = [...children(node)].map(walk).join('');
        if (/^H[1-6]$/.test(tag)) return line(inner) ? `\n\n${'#'.repeat(+tag[1])} ${line(inner)}\n\n` : '';
        if (tag === 'LI') return line(inner) ? '\n- ' + inner.trim().replace(/\s*\n\s*/g, '\n  ') : '';
        if (tag === 'A' && withLinks && /^https?:/.test(node.href) && line(inner) && !inner.includes('\n')) return ` [${line(inner)}](${node.href}) `;
        return /^(inline|contents|ruby)/.test(style.display) ? inner : '\n\n' + inner + '\n\n';
    };
    const tidy = t => t.replace(/[\uE000-\uF8FF]/g, '').replace(/\n- [ \t]*(?=\n|$)/g, '').replace(/[ \t]+\n/g, '\n').replace(/\n[ \t]+(?!-)(?=\S)/g, m => m.length > 3 ? m : '\n').replace(/[ \t]{2,}/g, ' ').replace(/ ([.,;:!?)])/g, '$1').replace(/\n{3,}/g, '\n\n').trim();
    // Mehr als eine Million Zeichen wird nie gebraucht und soll nicht erst übertragen werden.
    const text = tidy(walk(root).slice(0, 1e6));
    if (text.length > 200 || total <= 200) return [text, text.length];
    // Der Filter hat fast alles entfernt: noch einmal ohne ihn, über die ganze Seite.
    filtering = false;
    skipped.delete('NAV'); skipped.delete('ASIDE'); skipped.delete('FOOTER');
    return [tidy(walk(document.body).slice(0, 1e6)), text.length];
    """;
}
