// The server owns shared pages, votes and readiness. These screens only divide
// one rendered page into columns and never send a page turn to another reader.
class SharedPage extends HTMLElement {
    connectedCallback() {
        queueMicrotask(() => {
            if (!this.isConnected || this.listeners) return;
            this.article = this.querySelector(".pair-text");
            this.nav = this.querySelector(".pair-screens");
            this.back = this.querySelector("[data-screen-back]");
            this.forward = this.querySelector("[data-screen-next]");
            this.turn = this.querySelector(".pair-turn");
            this.room = this.closest(".pair-reading");
            this.tools = this.room.querySelector(".pair-tools > .book-actions");
            this.listeners = new AbortController();
            const options = { signal: this.listeners.signal };
            const schedule = () => {
                cancelAnimationFrame(this.frame);
                this.frame = requestAnimationFrame(() => this.layout());
            };
            this.resize = new ResizeObserver(schedule);
            for (const element of [this.room.querySelector(".reader-heading"), this.room.querySelector(".pair-progress"),
                this.turn, this.tools, document.querySelector(".masthead")]) {
                if (element) this.resize.observe(element);
            }
            this.mode = new MutationObserver(schedule);
            this.mode.observe(document.documentElement, { attributes: true, attributeFilter: ["data-tv", "style"] });
            window.addEventListener("resize", schedule, options);
            this.back.addEventListener("click", () => this.move(-1), options);
            this.forward.addEventListener("click", () => this.move(1), options);
            this.layout();
            // A new keyed page can arrive from the partner's vote. Keep an
            // active conversation draft and any open dialog undisturbed.
            if (!document.activeElement.closest(".pair-tools :is(input,textarea,select)") &&
                !document.querySelector("dialog[open], :popover-open")) this.readFromTop();
        });
    }

    disconnectedCallback() {
        cancelAnimationFrame(this.frame);
        this.listeners?.abort();
        this.listeners = null;
        this.resize?.disconnect();
        this.mode?.disconnect();
    }

    readFromTop() {
        this.article.focus({ preventScroll: true });
        window.scrollTo({ top: 0, behavior: "instant" });
    }

    layout() {
        const paged = document.documentElement.hasAttribute("data-tv") || this.room.classList.contains("shared-screen");
        this.toggleAttribute("data-paged", paged);
        if (!paged) {
            this.step = 0;
            this.render(0, 1);
            return;
        }
        const text = this.article;
        const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
        const top = this.getBoundingClientRect().top + scrollY;
        const room = innerHeight - top - (this.turn?.offsetHeight ?? 0) - (this.tools?.offsetHeight ?? 0) - 3.2 * rem;
        const minimum = 2 * parseFloat(getComputedStyle(text).lineHeight);
        // First try the whole passage without local controls. Reserve their
        // actual height only if we need multiple screens.
        const fit = height => {
            text.style.setProperty("--screen-height", Math.floor(Math.max(minimum, height)) + "px");
            const gap = parseFloat(getComputedStyle(text).columnGap);
            this.step = text.getBoundingClientRect().width + gap;
            return Math.max(1, Math.round((text.scrollWidth + gap) / this.step));
        };
        let count = fit(room);
        if (count > 1) {
            this.nav.hidden = false;
            count = fit(room - this.nav.offsetHeight);
        }
        const old = this.screen;
        // A ready signal can change the height of the turn controls. Keep the
        // final screen and its withdrawal button visible during that reflow.
        const index = !old || !old.index ? 0 : old.index + 1 === old.count
            ? count - 1 : Math.floor(old.index * count / old.count);
        this.render(index, count);
    }

    render(index, count) {
        this.nav.hidden = count === 1;
        this.back.disabled = index === 0;
        this.forward.disabled = index + 1 === count;
        this.toggleAttribute("data-continues", !this.forward.disabled);
        this.nav.querySelector("[data-screen-number]").textContent = `Screen ${index + 1} of ${count}`;
        this.article.scrollLeft = Math.round(this.step * index);
        const { text, start, end } = count === 1
            ? { text: this.article.innerText, start: 0, end: this.article.textContent.length } : columnText(this.article);
        if (this.screen?.index === index && this.screen.count === count && this.screen.text === text &&
            this.screen.start === start && this.screen.end === end) return;
        this.screen = { text, start, end, index, count };
        this.dispatchEvent(new CustomEvent("numa-shared-screen", { detail: this.screen, bubbles: true }));
    }

    move(step) {
        const index = this.screen.index + step;
        if (index < 0 || index >= this.screen.count) return false;
        this.render(index, this.screen.count);
        this.readFromTop();
        return true;
    }

    focusAction() {
        const action = this.turn?.querySelector("button:enabled, a") ?? this.tools?.querySelector("button:enabled");
        action?.focus();
    }
}

// For narration, retain the text inside marks and paragraph boundaries. Only
// nodes spanning two columns need a search for the first visible character.
function columnText(article) {
    // scrollLeft rounds to the device pixel. Use the middle of the gutter
    // as the boundary so the first glyph of a column is always included.
    const bounds = article.getBoundingClientRect();
    const halfGap = parseFloat(getComputedStyle(article).columnGap) / 2;
    const left = bounds.left - halfGap, right = bounds.right + halfGap;
    const range = document.createRange();
    function firstAt(node, edge) {
        let lo = 0, hi = node.length;
        while (lo < hi) {
            const mid = (lo + hi) >>> 1;
            range.setStart(node, mid);
            range.setEnd(node, mid + 1);
            if (range.getBoundingClientRect().left < edge) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
    const paragraphs = [];
    let offset = 0, visibleStart, visibleEnd = 0;
    for (const paragraph of article.querySelectorAll("p")) {
        const walker = document.createTreeWalker(paragraph, NodeFilter.SHOW_TEXT);
        let words = "";
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
            const startOffset = offset;
            offset += node.length;
            range.selectNodeContents(node);
            const bounds = range.getBoundingClientRect();
            if (bounds.right <= left || bounds.left >= right) continue;
            const start = bounds.left < left ? firstAt(node, left) : 0;
            const end = bounds.right > right ? firstAt(node, right) : node.length;
            if (start < end) visibleStart ??= startOffset + start;
            words += node.data.slice(start, end);
            visibleEnd = startOffset + end;
        }
        if (words.trim()) paragraphs.push(words.trim());
    }
    return { text: paragraphs.join("\n\n"), start: visibleStart ?? 0, end: visibleEnd };
}

customElements.define("numa-shared-page", SharedPage);

document.addEventListener("keydown", event => {
    if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey ||
        !["ArrowLeft", "ArrowRight", "ArrowDown"].includes(event.key) ||
        document.querySelector("dialog[open], :popover-open")) return;
    const page = document.querySelector("numa-shared-page");
    if (!page?.screen || (event.target !== document.body && event.target !== page.article)) return;
    event.preventDefault();
    if (event.repeat) return;
    if (event.key === "ArrowLeft") {
        page.move(-1);
    } else if (page.hasAttribute("data-continues")) {
        if (event.key === "ArrowRight") page.move(1);
        else page.forward.focus();
    } else {
        const next = page.querySelector("[data-next-shared-page]:enabled");
        if (event.key === "ArrowRight" && next) next.click();
        else page.focusAction();
    }
});
