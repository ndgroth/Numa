(() => {
    const prefix = "numa.draft.";
    function restore(key) {
        try {
            const drafts = JSON.parse(sessionStorage.getItem(prefix + key));
            return Array.isArray(drafts) ? drafts.filter(d => d && typeof d.target === "string" &&
                (d.mode === null || typeof d.mode === "string") && typeof d.text === "string" &&
                d.target.length < 200 && (d.mode?.length ?? 0) < 200 && d.text.length <= 600).slice(-12) : [];
        } catch { return []; }
    }
    function forget(key) {
        try { sessionStorage.removeItem(prefix + key); } catch {}
    }
    window.numaReaderTools = {
        restore, forget,
        confirmBranches: () => document.documentElement.dataset.confirm !== "false"
    };
    // Keep monitoring available while a scene request is in flight. A browser
    // may reserve this shortcut, so the same command lives in the book menu.
    document.addEventListener("keydown", event => {
        if (!event.ctrlKey || !event.shiftKey || event.altKey || event.metaKey ||
            event.key.toLowerCase() !== "a" || event.defaultPrevented || event.isComposing || event.repeat ||
            document.querySelector("dialog[open], :popover-open:not(#book-menu)")) return;
        const trigger = document.querySelector("[data-ai-activity-trigger]:enabled, [data-ai-activity-demo]:enabled");
        if (!trigger) return;
        event.preventDefault();
        trigger.click();
    }, true);
    // Native dialogs restore a still-present control. The book menu may
    // have folded away, or the selected passage may have finished opening.
    document.addEventListener("close", event => {
        if (event.target.id !== "ai-activity") return;
        requestAnimationFrame(() => {
            if (document.activeElement !== document.body || document.querySelector("dialog[open], :popover-open")) return;
            const opener = document.querySelector("[data-book-menu], [data-ai-activity-demo], [data-ai-activity-trigger]");
            opener?.focus({ preventScroll: true });
        });
    }, true);
    document.addEventListener("input", event => {
        const input = event.target;
        if (!input.matches?.("#custom-action[data-draft]")) return;
        const {draft, target = "", mode = null} = input.dataset;
        const drafts = restore(draft).filter(d => d.target !== target || d.mode !== mode);
        if (input.value.trim()) drafts.push({target, mode, text:input.value.slice(0,600)});
        if (!drafts.length) return forget(draft);
        try { sessionStorage.setItem(prefix + draft, JSON.stringify(drafts.slice(-12))); } catch {}
    });

    document.addEventListener("keydown", event => {
        if (event.defaultPrevented || event.isComposing || event.repeat || !/^[1-9]$/.test(event.key) ||
            event.ctrlKey || event.altKey || event.metaKey || event.shiftKey ||
            event.composedPath().some(el => el.isContentEditable || el.matches?.(
                "input,textarea,select,[role=textbox],.masthead,dialog,[popover]")) ||
            document.querySelector("dialog[open], :popover-open, .navigation-toggle[aria-expanded=true], numa-reading-status[data-preparing]") ||
            window.getSelection()?.isCollapsed === false) return;
        for (const button of document.querySelectorAll('.scene-decisions [data-choice-key="' + event.key + '"]:enabled')) {
            const rect = button.getBoundingClientRect();
            const y = rect.top + rect.height/2;
            if (rect.height && y > 0 && y < innerHeight &&
                button.contains(document.elementFromPoint(rect.left + rect.width/2, y))) {
                event.preventDefault();
                button.click();
                return;
            }
        }
    });
})();
