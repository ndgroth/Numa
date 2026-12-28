// Passage paging is view state. It operates on a copy of the authored text and sends no reading commands.
let current;

// One turn per reading. A scene has at most 64 interventions and a final part.
// The revision still protects commands, but bookmarks need not invalidate words.
const validPart = part => Number.isInteger(part) && part >= 0 && part <= 64;

function stored(area, key) {
    try { return window[area].getItem(key); } catch { return null; }
}

function positions(area, id) {
    const raw = stored(area, "numa.page." + id);
    if (!raw || raw.length > 8192) return null;
    try {
        const data = JSON.parse(raw);
        if (Number.isSafeInteger(data?.turn) && validPart(data.active) &&
            Array.isArray(data.parts) && data.parts.length <= 65) return data;
    } catch { }
    return null;
}

function savePositions(area, id, data) {
    try { window[area].setItem("numa.page." + id, JSON.stringify(data)); } catch { }
}

function tabPositions(id, turn, revision) {
    const tab = positions("sessionStorage", id);
    if (tab?.turn === turn) return tab;
    const local = positions("localStorage", id);
    const data = local?.turn === turn ? local : { turn, active: 0, parts: [] };
    // Older readers saved only the most recent part and keyed it by revision.
    if (!local && revision != null) {
        const [version, part] = stored("localStorage", "numa.source." + id)?.split("/") ?? [];
        if (version === String(revision) && validPart(Number(part))) data.active = Number(part);
        for (const [area, key, field] of [["localStorage", "page", "word"], ["sessionStorage", "seen", "seen"]]) {
            const [stamp, value] = stored(area, "numa." + key + "." + id)?.split("|") ?? [];
            const index = Number(stamp?.split("/")[2]);
            if (validPart(index) && stamp === id + "/" + revision + "/" + index && Number.isSafeInteger(Number(value)))
                (data.parts[index] ??= {})[field] = Number(value);
        }
        if (data.active || data.parts.length) savePositions("localStorage", id, data);
    }
    // Pin even the first part before a second tab can move the device default.
    savePositions("sessionStorage", id, data);
    return data;
}

function updatePosition(id, turn, part, entry) {
    if (!id || !Number.isSafeInteger(turn) || !validPart(part)) return;
    const tab = tabPositions(id, turn);
    const local = positions("localStorage", id);
    function update(data) {
        if (entry) data.parts[part] = entry;
        else data.active = part;
    }
    update(tab);
    savePositions("sessionStorage", id, tab);
    // An older tab may continue paging, but must not overwrite a newer turn.
    if (local?.turn > turn) return;
    if (local?.turn === turn) update(local);
    savePositions("localStorage", id, local?.turn === turn ? local : tab);
}

// Keep page navigation local to this browser. Neither a resize nor reading past
// an intervention commits an action or advances the story clock.
window.numaPages = {
    restore(id, turn, revision) {
        return String(tabPositions(id, turn, revision).active);
    },
    remember(id, turn, segment) {
        updatePosition(id, turn, segment);
    },
    nextForSpeech(root) {
        return root === current?.root && current.advance("speech");
    },
    confirmSpoken(root, page, index, label) {
        return root === current?.root && current.confirmSpoken(page,index,label);
    },
    seekForSpeech(root, word) {
        return root === current?.root && current.seek(word, "speech");
    },
    seekToWord(root, word) {
        return root === current?.root && current.seek(word, "manual");
    },
    rememberSpokenWord(root, word) {
        if (root === current?.root) current.rememberWord(word);
    },
    upcomingForSpeech(root) {
        return root === current?.root ? current.upcomingForSpeech() : null;
    },
    beforeForSpeech(root, word) {
        return root === current?.root ? current.beforeForSpeech(word) : null;
    },
    bindProse(root, receiver, terms) {
        findPassage();
        if (root === current?.root) current.bindProse(receiver, terms);
    },
    seenThrough(key) {
        return current?.root.dataset.pageKey === key ? current.seenThrough() : 0;
    },
    choicePage(key) {
        const data = current?.root.dataset;
        if (data?.pageKey !== key || !data.soundEnd) return null;
        return { start: Number(data.soundStart), end: Number(data.soundEnd) };
    },
    dialog(element, open) {
        if (open && !element.open) element.showModal();
        else if (!open && element.open) element.close();
    },
    upcoming(root) {
        return root === current?.root ? current.upcoming() : null;
    }
};

function findPassage() {
    const root = document.querySelector("[data-paginate]");
    if (root === current?.root) return;
    current?.dispose();
    current = root ? mountPassage(root) : undefined;
}

function mountPassage(root) {
    const source = root.querySelector("[data-passage]");
    const output = root.querySelector("[data-page-text]");
    const controls = root.querySelector("[data-page-controls]");
    const position = controls.querySelector("[data-page-position]");
    const previous = controls.querySelector("[data-previous-page]");
    const next = controls.querySelector("[data-next-page]");
    const nextLabel = next.querySelector("span") ?? next;
    const continuation = controls.querySelector("[data-page-continue]");
    const reread = controls.querySelector("[data-reread]");
    const article = source.parentElement;
    const narration = root.querySelector("numa-read-aloud");
    const measure = document.createElement("div");
    measure.className = "page-measure";
    measure.setAttribute("aria-hidden", "true");
    article.append(measure);

    // Display blocks can split a single manuscript paragraph. Count only its prose
    // and spoken words, excluding the added speaker labels from the audio offsets.
    const tokens = [];
    const introduced = new Map();
    let soundWord = 0;
    let arrival = 0;
    for (const node of source.children) {
        if (node.hasAttribute("data-arrival")) arrival = tokens.length;
        const speech = node.querySelector(".dialogue-words");
        const text = (speech ?? node).textContent;
        const block = { node, text, dialogue: Boolean(speech), start: tokens.length };
        // Document headings, numbered entries and labelled fields. Do not
        // reinterpret attributed speech or the edition's correspondence.
        block.form = !speech && !node.classList.contains("correspondence") &&
            /^(?:[\p{Lu}][\p{Lu}\d ,./&’–-]{5,100}|(?:\d+[.)] |(?:Amount|Total|Balance|Invoice|Item|Reference|Date|Account|Signature|Address|Payment|Due):\s).+)$/u.test(text);
        if (node.hasAttribute("data-word-start")) soundWord = Number(node.dataset.wordStart);
        for (const word of text.matchAll(/\P{White_Space}+/gu)) {
            for (const term of word[0].toLowerCase().match(/[\p{L}\p{M}\p{N}]+/gu) ?? [])
                if (term.length >= 3 && !introduced.has(term)) introduced.set(term, tokens.length);
            tokens.push({ block, offset: word.index, soundWord: soundWord++ });
        }
        block.end = tokens.length;
    }
    // A choice can finish the previous chapter in the same saved passage as
    // the next opening. Keep the outcome on its own side of a page turn.
    const chapterBreak = root.hasAttribute("data-chapter-outcome") && arrival > 0 && arrival < tokens.length;
    let bounds = [0], leaves = [], screenLeaves = [], spread = false;
    let shortOpening = false;
    let page = 0;
    let frame = 0;
    let signature = "";
    let anchor = 0;
    let pageKey = root.dataset.pageKey;
    const [readingId, version, segment] = pageKey?.split("/") ?? [];
    const turn = Number(root.dataset.pageTurn);
    // Alternate versions have different word offsets. Their navigation is
    // local and must not overwrite progress or highlights in the original.
    const part = root.hasAttribute("data-alternate-passage") ? NaN : Number(segment);
    // Keep the approved word on the same leaf as the picture. Vary which
    // nearby paragraph it sits beside without shuffling on resize or reread.
    const insets = [];
    for (const link of root.querySelectorAll(".passage-insets [data-inset-word]")) {
        const word = Number(link.dataset.insetWord);
        const index = tokens.findIndex(t => t.soundWord === word);
        if (index < arrival) continue;
        // A screen break or an intervention is not the end of the passage.
        if (index === tokens.length - 1 && !root.hasAttribute("data-voice-cut")) {
            insets.push({ link, index, slot: tokens.length });
            continue;
        }
        const slots = [tokens[index].block.start];
        const floor = Math.max(arrival, index - 36, (insets.at(-1)?.index ?? -1) + 1);
        while (slots.length < 3 && slots.at(-1) > floor) {
            const prior = tokens[slots.at(-1) - 1].block;
            if (prior.start < floor || prior.form || prior.dialogue || prior.node.classList.contains("correspondence")) break;
            slots.push(prior.start);
        }
        let seed = word;
        for (const c of readingId ?? "") seed = Math.imul(seed ^ c.charCodeAt(0), 16777619);
        insets.push({ link, index, slot: slots[(seed >>> 0) % slots.length] });
    }

    function insetCopy(photo, visible) {
        const link = photo.link.cloneNode(false);
        link.className = "passage-inset";
        if (photo.slot === tokens.length) link.dataset.side = "center";
        link.hidden = false;
        // The empty float measures exactly the same as the loaded image.
        // Never fetch art for the ruler or for the narrator's detached copy.
        if (visible) {
            const image = new Image();
            image.alt = link.dataset.alt;
            image.decoding = "async";
            image.src = link.href = link.dataset.photo;
            link.append(image);
        }
        return link;
    }

    let seenThrough = 0;
    if (readingId && Number.isSafeInteger(turn) && validPart(part)) {
        const saved = tabPositions(readingId, turn, version).parts[part];
        if (Number.isSafeInteger(saved?.word) && saved.word >= 0 && saved.word < tokens.length)
            anchor = saved.word;
        if (Number.isSafeInteger(saved?.seen) && saved.seen >= 0 && saved.seen <= soundWord)
            seenThrough = saved.seen;
    }

    function saveAnchor(offset = anchor) {
        anchor = offset;
        updatePosition(readingId, turn, part, { word: anchor, seen: seenThrough });
    }

    // Audio and saved notes refer to manuscript words. Pagination uses local
    // offsets within one authorized segment. Never jump on a progress event.
    function rememberWord(word) {
        if (!Number.isSafeInteger(word) || !root.isConnected) return;
        for (let i = bounds[page]; i < bounds[page + 1]; i++) {
            if (tokens[i].soundWord !== word) continue;
            if (anchor !== i) saveAnchor(i);
            return;
        }
    }

    function render(target, start, end, visible = false) {
        const nodes = [];
        const pictures = insets.length && document.documentElement.dataset.layout !== "text"
            ? insets.filter(photo => photo.index >= start && photo.index < end) : [];
        let picture = 0;
        for (let i = start; i < end;) {
            const block = tokens[i].block;
            const copy = block.node.cloneNode(true);
            copy.dataset.wordStart = String(tokens[i].soundWord);
            if (i !== block.start) copy.dataset.continued = "";
            if (block.dialogue && !visible) copy.querySelector("img")?.removeAttribute("src");
            // Format only the display copy and the matching measurement. The
            // manuscript, spoken text and word offsets remain unchanged.
            if (block.form) copy.classList.add("document-line");
            if (i === block.start && i === arrival) {
                if (root.dataset.chapterOpening) {
                    copy.classList.add("chapter-start");
                    if (shortOpening) copy.classList.add("short-opening");
                    if (i > 0) nodes.push(ornament(root.dataset.chapterOpening));
                } else if (i > 0) nodes.push(ornament());
            }
            while (picture < pictures.length && pictures[picture].slot <= i)
                nodes.push(insetCopy(pictures[picture++], visible));
            const limit = Math.min(end, block.end);
            if (i !== block.start || limit !== block.end) {
                // Long speeches repeat their portrait on continuation pages. Retain
                // all whitespace up to the first word on the next page.
                const from = i === block.start ? 0 : tokens[i].offset;
                const to = limit === block.end ? block.text.length : tokens[limit].offset;
                const words = block.dialogue ? copy.querySelector(".dialogue-words") : copy;
                words.textContent = block.text.slice(from, to);
                // A speech and its narrative tag may land on different pages.
                if (words.hasAttribute("data-voiced-length")) {
                    words.dataset.voicedLength = Math.max(0, Math.min(to, Number(words.dataset.voicedLength)) - from);
                    if (block.dialogue && words.dataset.voicedLength === "0") {
                        // Only the narrative tag remains. It has no speaker or portrait.
                        words.removeAttribute("class");
                        words.dataset.voice = "";
                        words.dataset.wordStart = copy.dataset.wordStart;
                        if (i !== block.start) words.dataset.continued = "";
                        nodes.push(words);
                        i = limit;
                        continue;
                    }
                }
            }
            nodes.push(copy);
            i = limit;
        }
        for (; picture < pictures.length; picture++) nodes.push(insetCopy(pictures[picture], visible));
        target.replaceChildren(...nodes);
    }

    function ornament(chapter) {
        const divider = document.createElement("div");
        divider.className = "scene-divider";
        divider.setAttribute("aria-hidden", "true");
        if (chapter) divider.dataset.heading = "Chapter " + chapter;
        return divider;
    }

    // Measure each leaf independently, then group adjacent leaves for screen
    // turns. The narrator and sound mixer see one ordered range per screen.
    function renderScreen(target, index) {
        const start = bounds[index], end = bounds[index + 1];
        if (!spread) return render(target, start, end, target === output);
        const middle = leaves[screenLeaves[index] + 1];
        target.replaceChildren();
        for (const [from, to] of [[start, middle], [middle, end]]) {
            if (from >= to) continue;
            const leaf = document.createElement("div");
            leaf.className = "book-leaf";
            render(leaf, from, to, target === output);
            target.append(leaf);
        }
    }

    // Work on the visible copy only, after measuring it. Preserve every
    // character, including punctuation, for selection and the narrator.
    let receiver;
    let terms = new Map();
    const normalize = value => value.toLowerCase();
    function annotate() {
        if (terms.size === 0 || root.hasAttribute("data-before-arrival")) return;
        const seen = new Set();
        for (const paragraph of output.querySelectorAll("p, .dialogue-speaker")) {
            if (paragraph.querySelector(".prose-link, button")) continue;
            const text = paragraph.textContent;
            const fragments = [];
            let cursor = 0;
            for (const match of text.matchAll(/[\p{L}\p{M}\p{N}]+/gu)) {
                const term = terms.get(normalize(match[0]));
                if (!term || seen.has(term) && !paragraph.matches(".dialogue-speaker")) continue;
                seen.add(term);
                // A native button is an atomic box, so wrapping the very first
                // word in one suppresses ::first-letter and changes line breaks.
                const initial = paragraph.closest(".chapter-start") && !cursor &&
                    !/[\p{L}\p{N}]/u.test(text.slice(0, match.index));
                const link = document.createElement(initial ? "span" : "button");
                if (initial) {
                    link.setAttribute("role", "button");
                    link.tabIndex = 0;
                } else link.type = "button";
                link.className = "prose-link";
                link.dataset.subject = term;
                link.setAttribute("aria-haspopup", "dialog");
                link.title = "Explore " + match[0];
                link.textContent = match[0];
                fragments.push(text.slice(cursor, match.index), link);
                cursor = match.index + match[0].length;
            }
            if (cursor) paragraph.replaceChildren(...fragments, text.slice(cursor));
        }
        for (const row of output.querySelectorAll(".dialogue-line")) {
            const name = row.querySelector(".dialogue-speaker .prose-link");
            const portrait = row.querySelector(".dialogue-portrait");
            if (!portrait || !name) continue;
            portrait.dataset.subject = name.dataset.subject;
            portrait.title = name.title;
        }
    }

    // Keep ordinary actions available while reading. A suggestion naming
    // something introduced later waits for that word on this screen. Its
    // shortcut and the time comparison must not give the label away either.
    const decisions = root.querySelector(".scene-decisions");
    function showChoices() {
        if (!decisions || bounds.length < 2) return;
        const end = bounds[page + 1];
        let pending = false;
        for (const choice of decisions.querySelectorAll("[data-choice-terms]")) {
            // An authored range replaces label matching. Ambiguous words and
            // later repeated mentions cannot open or prolong a decision.
            const unread = choice.dataset.choiceFirst !== undefined
                ? Number(root.dataset.soundEnd) < Number(choice.dataset.choiceFirst) ||
                    Number(root.dataset.soundStart) >= Number(choice.dataset.choiceLast ?? Infinity)
                : choice.dataset.choiceTerms.toLowerCase().split(" ").some(term => {
                const first = introduced.get(term) ?? introduced.get(term.endsWith("s") ? term.slice(0,-1) : term + "s");
                return first >= end;
            });
            choice.toggleAttribute("data-unread", unread);
            pending ||= unread;
        }
        const waiting = pending || root.hasAttribute("data-voice-cut") && end < tokens.length;
        for (const match of decisions.querySelectorAll("#action-matches option"))
            match.disabled = waiting;
    }

    function showPage(reason = "layout", offset = bounds[page]) {
        const count = bounds.length - 1;
        const last = page >= count - 1;
        const focus = reason === "layout" && output.contains(document.activeElement) ? document.activeElement : null;
        renderScreen(output, page);
        root.toggleAttribute("data-spread", spread);
        root.toggleAttribute("data-opens-chapter", !!output.querySelector(".chapter-start"));
        root.dataset.soundStart = String(tokens[bounds[page]].soundWord);
        root.dataset.soundEnd = String(tokens[bounds[page + 1] - 1].soundWord + 1);
        const extended = Number(root.dataset.soundEnd) > seenThrough;
        if (extended) seenThrough = Number(root.dataset.soundEnd);
        if (reason !== "layout" || extended) saveAnchor(reason === "layout" ? anchor : offset);
        root.toggleAttribute("data-before-arrival", bounds[page + 1] <= arrival);
        annotate();
        if (reason !== "layout" && document.documentElement.dataset.motion !== "instant" &&
            !matchMedia("(prefers-reduced-motion: reduce)").matches)
            output.animate([{ opacity: .46 }, { opacity: 1 }], { duration: 180, easing: "ease-out" });
        source.hidden = true;
        output.hidden = false;
        controls.hidden = count <= 1 && !continuation;
        root.toggleAttribute("data-more-pages", !last);
        showChoices();
        if (previous) previous.disabled = page === 0;
        if (chapterBreak) {
            const enteringChapter = bounds[page + 1] === arrival;
            nextLabel.textContent = enteringChapter ? "Next chapter" : "Next";
            next.setAttribute("aria-label", enteringChapter ? "Next chapter" : "Next page");
        }
        next.hidden = last;
        if (continuation) continuation.hidden = !last;
        reread.hidden = !last || !!continuation;
        const first = screenLeaves[page] + 1;
        const total = leaves.length - 1;
        position.textContent = first < screenLeaves[page + 1] ? `Pages ${first}–${first + 1} of ${total}`
            : total > 1 ? `Page ${first} of ${total}` : "";
        if (focus && focus !== output) {
            const target = Array.from(output.querySelectorAll(".prose-link, .passage-inset")).find(node =>
                focus.dataset.subject ? node.dataset.subject === focus.dataset.subject :
                    focus.dataset.insetWord && node.dataset.insetWord === focus.dataset.insetWord);
            (target ?? output).focus({preventScroll:true});
        }
        root.dispatchEvent(new CustomEvent("numa-reader-page", { bubbles: true, detail: { reason } }));
        if (reason === "manual") {
            output.focus({ preventScroll: true });
            if (output.getBoundingClientRect().top < 54) output.scrollIntoView({ block: "start" });
        }
    }

    // Keep a short exchange intact. For a longer paragraph, avoid a single
    // opening line at the foot or a single closing line on the next leaf.
    function balance(start, end, room, line) {
        const block = tokens[end - 1].block;
        const boundary = Math.max(start, block.start);
        const height = (from, to) => {
            render(measure, from, to);
            return measure.getBoundingClientRect().height;
        };
        // Adding a picture can push just its anchor word off the page. Carry
        // the paragraph with it, or a few lines of a long one.
        const displaced = insets.find(photo => photo.index === end);
        if (displaced && document.documentElement.dataset.layout !== "text") {
            const paragraph = tokens[end].block.start;
            if (paragraph > start && height(paragraph, end + 1) <= room) return paragraph;
            const tail = Math.max(paragraph, end + 1 - 20);
            if (tail > start && height(tail, end + 1) <= room) return tail;
            if (displaced.slot === tokens.length) return tail > start ? tail : tokens.length;
        }
        if (end < block.end) {
            if (block.start > start && (block.dialogue && block.end - block.start < 160 &&
                height(block.start, block.end) <= room || height(block.start, end) < line * 1.7))
                end = block.start;
            else if (block.end - end <= 32 && height(end, block.end) < line * 1.6) {
                // Back up exactly one wrapped line. Bound the binary search to
                // the affected paragraph. Never strand an oversized paragraph.
                const used = height(boundary, end);
                let low = boundary + 1, high = end - 1, cut;
                while (low <= high) {
                    const mid = Math.floor((low + high) / 2);
                    if (height(boundary, mid) < used - line / 2) { cut = mid; low = mid + 1; }
                    else high = mid - 1;
                }
                if (cut && used >= 2.7 * line) end = cut;
                else if (boundary > start && height(boundary, block.end) <= room) end = boundary;
            }
        }
        const before = tokens[end - 1].block;
        const after = tokens[end]?.block;
        if (before.dialogue && after?.dialogue && before.start > start && after.start === end &&
            after.start !== arrival && after.end - before.start <= 80 && height(before.start, after.end) <= room)
            end = before.start;
        return end;
    }

    function paginate() {
        if (!root.isConnected || root.closest("[data-resizing-art]")) return;
        // Keep the dialog's opener mounted until native focus restoration.
        if (!output.hidden && document.querySelector("dialog[open]")) return;
        // The narrator is iterating the mounted paragraphs. Let it finish
        // before reflowing for a focus toggle or a change in player height.
        if (narration?.hasAttribute("data-playing")) return;
        const width = article.getBoundingClientRect().width;
        if (!width || !tokens.length) return;
        const sample = source.querySelector("p");
        if (!sample) return;
        const style = getComputedStyle(sample);
        const gap = Number.parseFloat(getComputedStyle(article).getPropertyValue("--leaf-gap")) || 0;
        spread = gap > 0 && width >= 2 * Math.max(280, 15 * Number.parseFloat(style.fontSize)) + gap;
        measure.style.width = (spread ? (width - gap) / 2 : width) + "px";
        // Document coordinates keep the split stable when the reader scrolls. A short viewport can
        // still scroll to read at least two lines even when browser chrome and headings take most of it.
        const height = window.visualViewport?.height ?? document.documentElement.clientHeight;
        const top = article.getBoundingClientRect().top + window.scrollY;
        const line = Number.parseFloat(style.lineHeight);
        // Keep the first actions within reach on taller screens. Very short
        // viewports still give all available space to the passage and pager.
        const actionRoom = root.querySelector(".scene-decisions .custom-prompt, .scene-decisions .open-actions")
            ? Math.min(155, Math.max(0, (height - top - 360) * .38)) : 0;
        const tv = document.documentElement.dataset.tv !== undefined && window.innerWidth >= 900;
        const rem = tv ? parseFloat(getComputedStyle(document.documentElement).fontSize) : 0;
        const footer = tv ? Math.max(75, 3.75 * rem) +
            (root.querySelector("[data-show-choices], [data-close-choices]") ? Math.max(58, 2.7 * rem) : 0) : 78 + actionRoom;
        const room = Math.max(line * 2, Math.floor(height - top - footer));
        const metrics = [width, room, spread, gap, window.innerWidth, height, style.fontFamily, style.fontSize, style.lineHeight,
            style.fontWeight, style.letterSpacing, style.wordSpacing, style.getPropertyValue("--paragraph-gap"),
            document.documentElement.dataset.alignment, document.documentElement.dataset.layout].join("|");
        if (metrics === signature) return;
        signature = metrics;
        shortOpening = false;
        const opening = tokens[arrival]?.block;
        if (root.dataset.chapterOpening && opening && !opening.dialogue && !opening.form &&
            !opening.node.classList.contains("correspondence") && opening.end < tokens.length) {
            // Measure once at leaf width, before balancing. The hidden ruler
            // and the visible copy must agree even when a photo follows.
            render(measure, arrival, Math.min(opening.end, arrival + 128));
            shortOpening = measure.querySelector(".chapter-start").getBoundingClientRect().height < line * 1.5;
        }
        leaves = [0];
        let start = 0;
        while (start < tokens.length) {
            // A wrapped speaker name or tall portrait can take up most of a
            // short screen. Allow the same minimum reading space below the name.
            let pageRoom = room;
            if (tokens[start].block.dialogue || insets.some(photo => photo.index === start)) {
                render(measure, start, start + 1);
                pageRoom = Math.max(room, measure.getBoundingClientRect().height + line);
            }
            // Find the last word that fits with real browser line wrapping and paragraph spacing.
            const limit = chapterBreak && start < arrival ? arrival : tokens.length;
            let low = start + 1;
            let high = Math.min(start + 48, limit);
            let best = low;
            while (high < limit) {
                render(measure, start, high);
                if (measure.getBoundingClientRect().height > pageRoom) break;
                best = high;
                low = high + 1;
                high = Math.min(limit, start + (high - start) * 2);
            }
            while (low <= high) {
                const end = Math.floor((low + high) / 2);
                render(measure, start, end);
                if (measure.getBoundingClientRect().height <= pageRoom) {
                    best = end;
                    low = end + 1;
                } else {
                    high = end - 1;
                }
            }
            if (!chapterBreak || best !== arrival) best = balance(start, best, pageRoom, line);
            leaves.push(best);
            start = best;
        }
        measure.replaceChildren();
        // An odd number of leaves before the opening makes a one-leaf spread.
        // Start pairing again at the opening without skipping or renumbering a leaf.
        screenLeaves = [0];
        for (let i = 0; i < leaves.length - 1;) {
            const pair = spread && i + 2 < leaves.length && !(chapterBreak && leaves[i + 1] === arrival);
            i += pair ? 2 : 1;
            screenLeaves.push(i);
        }
        bounds = screenLeaves.map(i => leaves[i]);
        output.style.minHeight = bounds.length > 2 ? room + "px" : "";
        page = Math.max(0, bounds.findIndex((end, i) => i > 0 && end > anchor) - 1);
        showPage();
    }

    function schedule() {
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(paginate);
    }
    function advance(reason) {
        if (page >= bounds.length - 2) return false;
        page++;
        showPage(reason);
        return true;
    }
    const advanceManually = () => advance("manual");
    const goBack = () => {
        if (page === 0) return;
        page--;
        showPage("manual");
    };
    const restart = () => { page = 0; showPage("manual"); };
    const gestures = new AbortController();
    const gestureOptions = { signal: gestures.signal };
    document.addEventListener("close", schedule, { ...gestureOptions, capture:true });
    output.addEventListener("focusin", event => {
        const link = event.target;
        if (link.matches(".passage-inset")) return rememberWord(Number(link.dataset.insetWord));
        if (!link.matches(".prose-link")) return;
        const row = link.closest("[data-word-start]");
        if (!row) return;
        let word = Number(row.dataset.wordStart);
        const paragraph = link.closest("p");
        if (paragraph) {
            const range = document.createRange();
            range.selectNodeContents(paragraph);
            range.setEndBefore(link);
            word += range.toString().match(/\P{White_Space}+\p{White_Space}+/gu)?.length ?? 0;
        }
        rememberWord(word);
    }, gestureOptions);
    let touch, suppressClickUntil = 0;
    const selected = () => !window.getSelection()?.isCollapsed;
    article.addEventListener("touchstart", event => {
        touch = event.touches.length === 1 ? event.touches[0] : null;
    }, { ...gestureOptions, passive: true });
    article.addEventListener("touchcancel", () => touch = null, gestureOptions);
    article.addEventListener("touchend", event => {
        if (!touch || event.touches.length || selected()) return;
        const end = event.changedTouches[0];
        const dx = end.clientX - touch.clientX, dy = end.clientY - touch.clientY;
        touch = null;
        if (Math.abs(dx) < 56 || Math.abs(dx) < Math.abs(dy) * 1.65) return;
        suppressClickUntil = performance.now() + 450;
        if (dx > 0) goBack(); else advanceManually();
    }, { ...gestureOptions, passive: true });
    article.addEventListener("click", event => {
        if (event.defaultPrevented || selected() || performance.now() < suppressClickUntil ||
            event.altKey || event.shiftKey || event.metaKey || event.ctrlKey) return;
        const subject = event.target.closest("[data-subject]")?.dataset.subject;
        if (receiver && subject) {
            if (narration?.hasAttribute("data-playing")) narration.stop();
            receiver.invokeMethodAsync("OpenReference", pageKey, subject).catch(() => {});
            return;
        }
        if (controls.hidden || !event.detail || event.target.closest("a, button")) return;
        const rect = article.getBoundingClientRect();
        const edge = Math.min(64, rect.width * .14);
        if (event.clientX <= rect.left + edge) goBack();
        else if (event.clientX >= rect.right - edge) advanceManually();
    }, gestureOptions);
    const onKey = event => {
        if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey ||
            event.metaKey || event.shiftKey || document.querySelector("dialog[open], :popover-open")) return;
        const target = event.composedPath()[0];
        if (output.contains(target) && target.matches("span.prose-link[role=button]") &&
            (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            if (!event.repeat) target.click();
            return;
        }
        if (target.isContentEditable || target.closest("input, textarea, select, numa-read-aloud") ||
            event.target.closest("numa-read-aloud, numa-sound, #reading-playback, #reading-sound")) return;
        if (target.closest(".scene-decisions") && !target.matches("[data-show-choices]") ||
            document.querySelector("html[data-tv] .scene-decisions[data-actions-open]")) return;
        if (controls.hidden || !controls.getClientRects().length ||
            target.closest("a, button:not([data-next-page], [data-previous-page], [data-page-continue], [data-reread], [data-show-choices]), summary, [role=slider]")) return;
        if (event.key === "ArrowLeft" && page > 0) {
            event.preventDefault();
            goBack();
        } else if (event.key === "ArrowRight" && page < bounds.length - 2) {
            event.preventDefault();
            advanceManually();
        } else if (event.key === "ArrowRight" && !event.repeat && continuation &&
            !continuation.hidden && !continuation.disabled && continuation.getAttribute("aria-keyshortcuts") === "ArrowRight") {
            event.preventDefault();
            continuation.click();
        }
    };
    // Saving a bookmark updates the revision in place. Keep the current word
    // and source part across reloads. New turns mount a new passage instead.
    const revision = new MutationObserver(() => {
        pageKey = root.dataset.pageKey;
    });
    revision.observe(root, { attributes: true, attributeFilter: ["data-page-key"] });
    const playback = new MutationObserver(schedule);
    const menuChanges = new MutationObserver(showChoices);
    if (decisions) menuChanges.observe(decisions, { childList: true, subtree: true, attributes: true,
        attributeFilter: ["data-choice-terms", "data-choice-first", "data-choice-last"] });
    if (narration) playback.observe(narration, { attributes: true, attributeFilter: ["data-playing"] });
    document.addEventListener("keydown", onKey);
    previous?.addEventListener("click", goBack);
    next.addEventListener("click", advanceManually);
    reread.addEventListener("click", restart);
    const resize = new ResizeObserver(schedule);
    resize.observe(article);
    // The plate and heading can acquire their final heights after the first DOM paint.
    for (const element of [root.closest(".scene-grid")?.querySelector(".scene-rail"),
        document.querySelector(".reader-heading"), document.querySelector(".masthead"),
        document.querySelector(".reader-nav"), narration]) {
        if (element) resize.observe(element);
    }
    window.addEventListener("resize", schedule);
    window.visualViewport?.addEventListener("resize", schedule);
    document.addEventListener("numa-reading-text-size", schedule);
    document.fonts?.ready.then(schedule);
    schedule();
    return {
        root,
        advance,
        rememberWord,
        seenThrough: () => seenThrough,
        confirmSpoken(key,index,label) {
            if (!receiver || !root.isConnected || key !== pageKey || key !== root.dataset.pageKey ||
                root.closest("[hidden]") || narration?.dataset.busy === "yes" || page !== bounds.length-2 || output.hidden ||
                root.hasAttribute("data-more-pages")) return false;
            return receiver.invokeMethodAsync("ConfirmSpoken",key,index,label);
        },
        bindProse(bridge, labels) {
            receiver = bridge;
            terms = new Map(labels.map(term => [normalize(term), term]));
            if (!output.hidden) annotate();
        },
        seek(word, reason) {
            if (!Number.isInteger(word) || bounds.length < 2) return false;
            const offset = tokens.findIndex(t => t.soundWord === word);
            if (offset < 0) return false;
            const index = bounds.findIndex(bound => bound > offset) - 1;
            if (index < 0) return false;
            if (index !== page || reason === "manual") {
                page = index;
                showPage(reason, offset);
            } else saveAnchor(offset);
            return true;
        },
        // Only this authorized source segment is tokenized. Return detached
        // display blocks, never mount them, turn a page or request a new part.
        upcomingForSpeech() {
            if (page + 2 >= bounds.length) return null;
            const fragment = document.createDocumentFragment();
            renderScreen(fragment, page + 1);
            return fragment;
        },
        beforeForSpeech(word) {
            if (!Number.isSafeInteger(word) || bounds.length < 2) return null;
            const end = tokens.findIndex(t => t.soundWord === word);
            if (end < 1 || end >= bounds[page+1]) return null;
            const fragment = document.createDocumentFragment();
            render(fragment, tokens[end-1].block.start, end);
            return fragment;
        },
        upcoming() {
            if (page+2 >= bounds.length) return null;
            const from = bounds[page+1], to = bounds[page+2];
            // Never cross a story decision or mount the next page to prepare it.
            const portrait = tokens.slice(from,to).find(t=>t.block.dialogue)?.block.node.querySelector("img");
            return {start:tokens[from].soundWord, end:tokens[to-1].soundWord+1, portrait};
        },
        dispose() {
            cancelAnimationFrame(frame);
            gestures.abort();
            resize.disconnect();
            revision.disconnect();
            playback.disconnect();
            menuChanges.disconnect();
            document.removeEventListener("keydown", onKey);
            previous?.removeEventListener("click", goBack);
            window.removeEventListener("resize", schedule);
            window.visualViewport?.removeEventListener("resize", schedule);
            document.removeEventListener("numa-reading-text-size", schedule);
            next.removeEventListener("click", advanceManually);
            reread.removeEventListener("click", restart);
        }
    };
}

// Interactive Server replaces the scene root at a new turn and when returning from another tab.
new MutationObserver(findPassage).observe(document.body, { childList: true, subtree: true });
findPassage();
