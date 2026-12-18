(() => {
    const highlightName = "numa-personal";
    let key = "", marks = [], requested = "", pending = null, selected = null, observed = null;
    const supports = !!(window.Highlight && CSS.highlights);
    const root = () => document.querySelector("[data-paginate]");
    const output = () => root()?.querySelector("[data-page-text]");
    const tools = () => document.querySelector("[data-personal-selection]");
    const onPage = () => root()?.dataset.pageKey === key;

    // Mirror the paginator's Unicode word offsets. Speaker labels, portraits
    // and dialogue metadata are outside the prose and never counted.
    function* paragraphs() {
        // A spread wraps its paragraphs in two leaves. Their word offsets are
        // still relative to the passage, including both sides of the spread.
        for (const row of output()?.querySelectorAll("[data-word-start]") ?? []) {
            const node = row.querySelector(".dialogue-words") ?? row;
            const start = Number(row.dataset.wordStart);
            if (!Number.isSafeInteger(start)) continue;
            const words = Array.from(node.textContent.matchAll(/\P{White_Space}+/gu));
            if (words.length) yield { node, start, words };
        }
    }

    // A linked word may split one paragraph across many text nodes. Convert
    // character offsets back into a DOM range without touching those nodes.
    function rangeFor(node, from, to) {
        const walker = document.createTreeWalker(node, NodeFilter.SHOW_TEXT);
        let offset = 0, range;
        for (let part = walker.nextNode(); part; part = walker.nextNode()) {
            const end = offset + part.length;
            if (!range && from < end) {
                range = new Range();
                range.setStart(part, from - offset);
            }
            if (range && to <= end) {
                range.setEnd(part, to - offset);
                return range;
            }
            offset = end;
        }
    }

    function paint() {
        if (!supports) return;
        CSS.highlights.delete(highlightName);
        if (!onPage() || !marks.length) return;
        const highlight = new Highlight();
        for (const { node, start, words } of paragraphs()) {
            for (const mark of marks) {
                if (mark.start >= start + words.length || mark.end <= start) continue;
                const first = words[Math.max(0, mark.start - start)];
                const last = words[Math.min(words.length, mark.end - start) - 1];
                const range = rangeFor(node, first.index, last.index + last[0].length);
                if (range) highlight.add(range);
            }
        }
        if (highlight.size) CSS.highlights.set(highlightName, highlight);
    }

    function selection() {
        const selection = document.getSelection();
        if (!onPage() || !selection?.rangeCount || selection.isCollapsed ||
            !output()?.contains(selection.anchorNode) || !output().contains(selection.focusNode)) return null;
        const range = selection.getRangeAt(0);
        let first = null, end = null;
        for (const { node, start, words } of paragraphs()) {
            if (!range.intersectsNode(node)) continue;
            const offset = (part, at, fallback) => {
                if (!node.contains(part)) return fallback;
                const before = new Range();
                before.selectNodeContents(node);
                before.setEnd(part, at);
                return before.toString().length;
            };
            const from = offset(range.startContainer, range.startOffset, 0);
            const to = offset(range.endContainer, range.endOffset, node.textContent.length);
            for (let i = 0; i < words.length; i++) {
                const word = words[i];
                if (word.index >= to) break;
                if (word.index + word[0].length <= from) continue;
                first ??= start + i;
                end = start + i + 1;
            }
        }
        return first === null ? null : { first, end };
    }

    const observer = new MutationObserver(paint);
    function refresh() {
        const visible = output();
        if (visible !== observed) {
            observer.disconnect();
            if (visible) observer.observe(visible, { childList: true, subtree: true });
            observed = visible;
        }
        pending = null;
        selected = selection();
        if (tools()) tools().hidden = !selected;
        paint();
    }
    document.addEventListener("numa-reader-page", refresh);
    document.addEventListener("selectionchange", () => {
        if (!tools() || !onPage()) return;
        selected = selection();
        if (!pending) tools().hidden = !selected;
    });
    document.addEventListener("pointerdown", event => {
        if (!onPage()) return;
        const opener = event.target.closest("[data-personal-trigger],[data-personal-open]");
        pending = opener && selected ? selected : null;
    }, true);
    document.addEventListener("click", event => {
        const opener = event.target.closest("[data-personal-open]");
        if (!opener || !onPage()) return;
        requested = opener.dataset.personalOpen;
        document.querySelector("[data-personal-trigger]")?.click();
    });

    window.numaNotes = {
        bind(pageKey, highlights) {
            key = pageKey;
            marks = highlights;
            refresh();
        },
        context(pageKey) {
            if (root()?.dataset.pageKey !== pageKey) return null;
            if (key !== pageKey) window.numaNotes.bind(pageKey, []);
            const page = root();
            const range = pending ?? selected;
            const result = {
                start: Number(page.dataset.soundStart ?? 0),
                end: Number(page.dataset.soundEnd ?? 0),
                seen: window.numaPages.seenThrough(pageKey),
                first: range?.first ?? -1, last: range?.end ?? -1,
                requested, supports,
                canJump: page.closest(".reading-room")?.dataset.panel === "Read",
                arrived: !page.hasAttribute("data-before-arrival")
            };
            requested = "";
            selected = pending = null;
            if (tools()) tools().hidden = true;
            return result;
        },
        seek(pageKey, word) {
            if (!onPage() || key !== pageKey || word >= window.numaPages.seenThrough(key)) return;
            if (window.numaPages.seekToWord(root(), word)) output()?.focus();
        },
        detach(pageKey) {
            if (key !== pageKey) return;
            observer.disconnect();
            observed = pending = selected = null;
            key = requested = "";
            marks = [];
            if (supports) CSS.highlights.delete(highlightName);
        }
    };
})();
