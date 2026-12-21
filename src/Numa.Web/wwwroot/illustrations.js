// Only remember images that made it onto a reading page. Store numerical
// positions, never the URLs, signed segment tokens, names or private prose.
const storageKey = id => "numa.pictures." + id;
const pictureLimit = 4096;
// Turn and word positions cross the browser boundary as nonnegative Int32s.
const validPosition = value => Number.isInteger(value) && value >= 0 && value <= 2147483647;
let historyId, marks = [];
function historyFor(id) {
    if (historyId !== id) {
        historyId = id;
        marks = [];
        try {
            const saved = JSON.parse(localStorage.getItem(storageKey(id)));
            if (Array.isArray(saved)) marks = saved.slice(-pictureLimit).filter(m => validPosition(m?.turn) &&
                ["actor", "scene", "speaker"].includes(m.kind) && validPosition(m.word));
        } catch { }
    }
    return marks;
}

function record() {
    const room = document.querySelector('.reading-room[data-panel="Read"]');
    const page = room?.querySelector("[data-paginate][data-sound-end]");
    if (!page || document.hidden) return;
    const turn = Number(room.querySelector("numa-sound")?.dataset.turn) - 1;
    const id = page.dataset.pageKey?.split("/")[0];
    if (!validPosition(turn) || !id) return;
    const seen = historyFor(id);
    let changed = false;
    for (const img of room.querySelectorAll(".scene-plate img, .viewpoint-card img, [data-page-text] .dialogue-portrait img")) {
        if (!img.complete || !img.naturalWidth || img.currentSrc !== img.src || !img.getClientRects().length ||
            getComputedStyle(img).visibility !== "visible") continue;
        const url = new URL(img.currentSrc);
        const [, owner, file] = url.pathname.match(/^\/readings\/([^/]+)\/art\/([^/]+)$/) ?? [];
        if (!owner || owner.replaceAll("-", "") !== id || url.origin !== location.origin) continue;
        const kind = img.closest(".scene-plate") ? "scene" : img.closest(".viewpoint-card") ? "actor" : "speaker";
        if (kind !== "actor" && url.searchParams.get("turn") !== String(turn)) continue;
        const word = kind === "speaker" ? Number(img.closest("[data-word-start]")?.dataset.wordStart) : 0;
        if (!validPosition(word)) continue;
        // A speaker's portrait can repeat on each page of the same exchange.
        const hash = [...file].reduce((n,c) => Math.imul(n ^ c.codePointAt(0), 16777619), 2166136261);
        if (seen.findLast(m => m.kind === kind)?.hash === hash ||
            seen.some(m => m.turn === turn && m.hash === hash)) continue;
        seen.push({turn, kind, word, hash});
        changed = true;
    }
    if (changed) {
        if (seen.length > pictureLimit) seen.splice(0, seen.length - pictureLimit);
        try { localStorage.setItem(storageKey(id), JSON.stringify(seen)); } catch { }
    }
}
window.numaIllustrations = {
    // Keep both the server projection and the browser-to-Blazor payload
    // bounded irrespective of the number of chapters already encountered.
    seen(id, portraits, offset = 0) {
        record();
        const all = historyFor(id);
        portraits ??= all.length > 0 && !all.some(m => m.kind === "scene");
        const matches = all.filter(m => (m.kind !== "scene") === portraits).reverse();
        const end = offset + 18;
        return { portraits, more: matches.length > end,
            items:matches.slice(offset,end).map(({turn,kind,word}) => ({turn,kind,word})) };
    }
};
document.addEventListener("numa-reader-page", record);
document.addEventListener("visibilitychange", record);

// A handle exists only beside a scene illustration. Its width is a browser
// preference, separate from the story, and may be reset with the text options.
class IllustrationSize extends HTMLElement {
    connectedCallback() {
        this.grid = this.closest(".scene-grid");
        const rail = this.closest(".scene-rail");
        const options = {signal:(this.abort = new AbortController()).signal};
        this.tabIndex = 0;
        this.setAttribute("role","separator");
        this.setAttribute("aria-label","Illustration width");
        this.setAttribute("aria-orientation","vertical");
        this.setAttribute("aria-valuemin","18");
        this.setAttribute("aria-valuemax","58");
        this.title = "Drag or use the arrow keys to resize. Double-click to reset.";
        const key = "numa.illustration.width";
        const measured = () => Math.round(100 * rail.offsetWidth / this.grid.offsetWidth);
        const update = value => {
            this.value = value ? Math.min(58, Math.max(18, Math.round(value))) : null;
            if (this.value) this.grid.style.setProperty("--rail-share", this.value + "%");
            else this.grid.style.removeProperty("--rail-share");
            const width = this.value ?? measured();
            this.setAttribute("aria-valuenow", Number.isFinite(width) ? width : 33);
            this.setAttribute("aria-valuetext", this.getAttribute("aria-valuenow") + "%");
        };
        const save = () => {
            try {
                if (this.value) localStorage.setItem(key, this.value);
                else localStorage.removeItem(key);
            } catch { }
        };
        const reset = () => { update(null); save(); };
        let saved;
        try { saved = Number(localStorage.getItem(key)); } catch { }
        update(saved);
        document.addEventListener("click", event => {
            if (event.target.closest("[data-reset-reading]")) reset();
        },options);
        document.addEventListener("numa-reading-text-size",() => update(this.value),options);
        this.addEventListener("dblclick",reset,options);
        this.addEventListener("keydown", event => {
            const width = this.value ?? measured();
            const step = event.shiftKey ? 5 : 1;
            const values = {ArrowLeft:width - step, ArrowRight:width + step, Home:18, End:58, Enter:null};
            if (!Object.hasOwn(values,event.key)) return;
            event.preventDefault();
            update(values[event.key]);
            save();
        },options);
        let drag;
        this.addEventListener("pointerdown", event => {
            if (event.button !== 0 || !event.isPrimary) return;
            this.focus({preventScroll:true});
            this.setPointerCapture(event.pointerId);
            this.grid.setAttribute("data-resizing-art","");
            drag = {x:event.clientX, width:measured()};
        },options);
        this.addEventListener("pointermove", event => {
            if (drag && this.hasPointerCapture(event.pointerId))
                update(drag.width + 100 * (event.clientX - drag.x) / this.grid.offsetWidth);
        },options);
        this.addEventListener("lostpointercapture", () => {
            drag = null;
            save();
            this.grid.removeAttribute("data-resizing-art");
            document.dispatchEvent(new Event("numa-reading-text-size"));
        },options);
    }
    disconnectedCallback() {
        this.abort?.abort();
        this.grid?.removeAttribute("data-resizing-art");
        this.grid?.style.removeProperty("--rail-share");
    }
}
customElements.define("numa-illustration-size", IllustrationSize);

const motion = () => document.documentElement.dataset.motion !== "instant" &&
    !matchMedia("(prefers-reduced-motion: reduce)").matches;

// The reader deliberately mounts a fresh plate on a viewpoint change. Keep
// only the previous visible frame of the same element, entirely in memory.
const prior = new WeakMap();
document.addEventListener("load", event => {
    const image = event.target;
    if (!image.matches?.(".reading-room img")) return;
    record();
    if (!image.matches(".scene-plate img") || !motion() || !image.naturalWidth ||
        !image.clientWidth || getComputedStyle(image).visibility !== "visible") return;
    const previous = prior.get(image);
    const frame = document.createElement("canvas");
    const scale = Math.min(1, 1200 / Math.max(image.naturalWidth, image.naturalHeight));
    frame.width = Math.round(image.naturalWidth * scale);
    frame.height = Math.round(image.naturalHeight * scale);
    frame.getContext("2d")?.drawImage(image, 0, 0, frame.width, frame.height);
    prior.set(image, frame);
    if (!previous) return;
    previous.setAttribute("aria-hidden","true");
    image.parentElement.append(previous);
    const fade = previous.animate([{opacity:1},{opacity:0}], {duration:320,easing:"ease-out"});
    fade.onfinish = fade.oncancel = () => previous.remove();
},true);

function zoom(link) {
    const photos = link.hasAttribute("data-gallery-photo")
        ? [...link.closest(".reader-gallery").querySelectorAll("[data-gallery-photo]")] : [link];
    let index = photos.indexOf(link);
    const dialog = document.createElement("dialog");
    dialog.className = "art-viewer";
    dialog.setAttribute("aria-label", "Scene illustration");
    dialog.innerHTML = '<div class="art-canvas"><img draggable="false" alt=""></div>' +
        '<div class="art-tools"><button type="button" class="art-previous" aria-label="Previous illustration">‹</button>' +
        '<button type="button" class="zoom-picture">Zoom in</button>' +
        '<button type="button" class="art-next" aria-label="Next illustration">›</button>' +
        '<button type="button" class="art-close" aria-label="Close illustration" autofocus>×</button></div>' +
        '<div class="art-caption" role="status"></div>';
    const canvas = dialog.querySelector(".art-canvas");
    const image = canvas.querySelector("img");
    const previous = dialog.querySelector(".art-previous"), next = dialog.querySelector(".art-next");
    const enlarge = dialog.querySelector(".zoom-picture");
    const caption = dialog.querySelector(".art-caption");
    previous.hidden = next.hidden = photos.length < 2;
    let scale = 1, x = 0, y = 0, drag, moved = false, startedOutside = false;
    const bound = (v, limit) => Math.min(limit, Math.max(-limit,v));
    const fitScale = () => Math.min(canvas.clientWidth / image.naturalWidth, canvas.clientHeight / image.naturalHeight);
    // The full-screen canvas includes the empty bands around the fitted picture.
    function outsidePicture(event) {
        if (!image.naturalWidth) return false;
        const box = canvas.getBoundingClientRect();
        const factor = fitScale() * scale;
        return Math.abs(event.clientX - box.left - box.width / 2 - x) > image.naturalWidth * factor / 2 ||
            Math.abs(event.clientY - box.top - box.height / 2 - y) > image.naturalHeight * factor / 2;
    }
    function paint() {
        if (canvas.hidden) return;
        const w = canvas.clientWidth, h = canvas.clientHeight;
        const fit = fitScale();
        x = bound(x, Math.max(0,(image.naturalWidth * fit * scale - w) / 2)) || 0;
        y = bound(y, Math.max(0,(image.naturalHeight * fit * scale - h) / 2)) || 0;
        image.style.transform = "translate(" + x + "px," + y + "px) scale(" + scale + ")";
        dialog.classList.toggle("enlarged",scale > 1);
        enlarge.textContent = scale > 1 ? "Fit to screen" : "Zoom in";
    }
    function magnify(target, cx = 0, cy = 0) {
        if (canvas.hidden) return;
        const zoom = Math.max(1, Math.min(6, target));
        const ratio = zoom / scale;
        x = cx + (x - cx) * ratio;
        y = cy + (y - cy) * ratio;
        scale = zoom;
        paint();
    }
    function show(i) {
        index = (i + photos.length) % photos.length;
        const photo = photos[index];
        canvas.hidden = false;
        image.src = photo.href;
        image.alt = photo.querySelector("img").alt;
        caption.textContent = photo.hasAttribute("data-gallery-photo")
            ? (index + 1) + " / " + photos.length + " · " + [...photo.querySelectorAll("small,strong")].map(n => n.textContent).join(" · ") : "";
        drag = null;
        x = y = 0;
        magnify(1);
    }
    image.onerror = () => {
        canvas.hidden = true;
        scale = 1;
        dialog.classList.remove("enlarged");
        caption.textContent = "Couldn’t load illustration. " + caption.textContent;
        enlarge.textContent = "Retry image";
    };
    previous.onclick = () => show(index - 1);
    next.onclick = () => show(index + 1);
    enlarge.onclick = () => canvas.hidden ? show(index) : magnify(scale > 1 ? 1 : 2);
    dialog.querySelector(".art-close").onclick = () => dialog.close();
    canvas.onwheel = e => {
        if (e.ctrlKey || !e.deltaY) return;
        e.preventDefault();
        const rect = canvas.getBoundingClientRect();
        magnify(scale * Math.exp(-bound(e.deltaY * (e.deltaMode ? 22 : 1), 180) / 500),
            e.clientX - rect.x - rect.width / 2, e.clientY - rect.y - rect.height / 2);
    };
    canvas.onpointerdown = e => {
        if (e.button !== 0 || !e.isPrimary) return;
        moved = false;
        startedOutside = outsidePicture(e);
        if (scale === 1) return;
        canvas.setPointerCapture(e.pointerId);
        drag = {x:e.clientX, y:e.clientY, left:x, top:y};
    };
    canvas.onpointermove = e => {
        if (!drag || !canvas.hasPointerCapture(e.pointerId)) return;
        const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
        moved ||= Math.abs(dx) + Math.abs(dy) > 3;
        x = drag.left + dx; y = drag.top + dy;
        paint();
    };
    canvas.onlostpointercapture = () => drag = null;
    canvas.onclick = e => {
        if (moved) return;
        if (outsidePicture(e)) {
            if (startedOutside) dialog.close();
        } else if (!startedOutside) enlarge.click();
    };
    dialog.onkeydown = e => {
        if (e.ctrlKey || e.metaKey || e.altKey) return;
        if (e.key === "+" || e.key === "=") magnify(scale * 1.25);
        else if (e.key === "-") magnify(scale / 1.25);
        else if (e.key === "0") magnify(1);
        else if (scale > 1 && e.key.startsWith("Arrow")) {
            x += e.key === "ArrowLeft" ? 64 : e.key === "ArrowRight" ? -64 : 0;
            y += e.key === "ArrowUp" ? 64 : e.key === "ArrowDown" ? -64 : 0;
            paint();
        } else if (photos.length > 1 && (e.key === "ArrowLeft" || e.key === "ArrowRight"))
            show(index + (e.key === "ArrowLeft" ? -1 : 1));
        else return;
        e.preventDefault();
        e.stopPropagation();
    };
    const changes = new MutationObserver(() => {
        if (!link.isConnected || photos[index].href !== image.src) dialog.close();
    });
    const resize = new ResizeObserver(paint);
    dialog.onclose = () => { changes.disconnect(); resize.disconnect(); dialog.remove(); };
    document.body.append(dialog);
    dialog.showModal();
    show(index);
    resize.observe(canvas);
    changes.observe(document.body, { childList:true, subtree:true, attributeFilter:["href"] });
}
document.addEventListener("click", event => {
    const link = event.target.closest(".reading-room .scene-plate a, .reading-room .passage-inset, .reader-gallery [data-gallery-photo]");
    if (!link || event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return;
    event.preventDefault();
    zoom(link);
});
