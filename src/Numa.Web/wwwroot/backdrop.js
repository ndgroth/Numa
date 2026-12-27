// The backdrop uses only public Shop artwork, never the active reading's media.
// Coalesce the old page unmounting and the new one rendering into one selection.
customElements.define("numa-backdrop-source", class extends HTMLElement {
    static observedAttributes = ["book"];
    attributeChangedCallback(_, before, book) {
        if (before === book) return;
        // A newly selected cover has its own sequence even when it names
        // the same book. Unrelated renders keep the same selection.
        this.selection = book ? {book} : null;
        document.dispatchEvent(new Event("numa-book-change"));
    }
    connectedCallback() { document.dispatchEvent(new Event("numa-book-change")); }
    disconnectedCallback() { document.dispatchEvent(new Event("numa-book-change")); }
});

customElements.define("numa-backdrop", class extends HTMLElement {
    connectedCallback() {
        this.innerHTML = `
            <div class="backdrop-art" aria-hidden="true"></div>
            <div class="backdrop-credit" role="group" aria-label="Background photograph" hidden>
                <a></a>
            </div>`;
        const stage = this.querySelector(".backdrop-art");
        const credit = this.querySelector(".backdrop-credit");
        const title = credit.querySelector("a");
        const motion = matchMedia("(prefers-reduced-motion: reduce)");
        const controller = this.controller = new AbortController();
        const {signal} = controller;
        let visible = false, hovering = false, catalogue, current, currentBook, currentSource, poolSource;
        let photos = [], position = 0, request = 0, pendingSource, incoming;
        const selected = () => document.querySelector("numa-backdrop-source")?.selection ?? null;
        const running = () => visible && !document.hidden && !signal.aborted;
        let settled = false;
        const cameras = new Map();
        const videos = new TeaserVideos(signal);
        const discard = image => {
            cameras.get(image)?.cancel();
            cameras.delete(image);
            videos.discard(image);
            image.remove();
        };
        this.readyForPage = () => settled && (!current || selected() === currentSource);
        const schedule = () => {
            const stopped = motion.matches || !running() || hovering || title.matches(":focus");
            for (const pan of cameras.values()) {
                if (stopped && pan.playState !== "paused") pan.pause();
                if (!stopped && pan.playState === "paused") pan.play();
            }
            const upcoming = current && pendingSource === undefined && photos.length > 1 ? photos[position % photos.length] : null;
            videos.update(current, upcoming?.video, !stopped, motion.matches,
                upcoming ? {photoMs: 16000 + Math.random() * 9000, advance} : null);
        };

        // Keep the outgoing layer intact until the incoming photo has decoded.
        // A later selection supersedes outstanding downloads, even during a fade.
        const layerFor = (still, photo) => {
            const image = photo.video ? document.createElement("div") : still;
            if (photo.video) {
                image.className = "backdrop-clip";
                image.dataset.video = photo.video;
                image.append(still);
            }
            return image;
        };
        const show = (image, photo, restore = false) => {
            const still = image.querySelector("img") ?? image;
            // The splash provides the initial dissolve. For subsequent changes
            // keep a fading picture over its predecessor, even during rapid clicks.
            const initial = !current || document.querySelector("#startup-splash:not([inert])");
            current?.classList.replace("showing", "leaving");
            if (!motion.matches) {
                image.style.setProperty("--fade-time", (2500 + Math.random() * 1500) + "ms");
                cameras.set(image, startPan(still));
            }
            if (initial || restore) {
                image.classList.add("showing");
                [...stage.children].forEach(discard);
                stage.append(image);
            } else {
                while (stage.childElementCount > 2) discard(stage.firstElementChild);
                stage.append(image);
                image.getBoundingClientRect();
                image.classList.add("showing");
                const removeOld = () => {
                    if (image === current) stage.querySelectorAll(".leaving").forEach(discard);
                };
                const fade = image.getAnimations().find(a => a.transitionProperty === "opacity");
                if (fade) fade.finished.then(removeOld, removeOld);
                else queueMicrotask(removeOld);
            }
            current = image;
            currentBook = photo.id;
            title.href = "/catalogue?title=" + encodeURIComponent(photo.id);
            title.textContent = photo.title;
            title.title = "View " + photo.title + " in the Shop";
            credit.hidden = false;
            document.body.classList.add("with-backdrop");
            try { sessionStorage.setItem("numa.backdrop", photo.url); } catch {}
        };

        const advance = async () => {
            if (!running()) return;
            const ticket = ++request;
            if (incoming) videos.discard(incoming);
            incoming = null;
            const source = selected();
            const stale = () => ticket !== request || !running() || source !== selected();
            pendingSource = source;
            videos.cancelAdvance();
            try {
                catalogue ??= fetch("/shop-backdrops", {signal}).then(response => {
                    if (!response.ok) throw Error();
                    return response.json();
                });
                const books = await catalogue;
                if (stale()) return;
                let restarting = false;
                if (source !== poolSource || !photos.length) {
                    const book = source && books.find(b => b.id === source.book || b.libraryId === source.book);
                    const all = books.flatMap(b => b.photos.map(url => ({url, id:b.id, title:b.title, video:b.videos?.[url]})));
                    restarting = !!book;
                    photos = book ? all.filter(p => p.id === book.id) : shuffle(all);
                    if (!photos.length) return;
                    // On full document navigations, restore only an image still in the public list.
                    if (!book && !current && !document.getElementById("startup-splash")) {
                        let last;
                        try { last = sessionStorage.getItem("numa.backdrop"); } catch {}
                        const previous = all.find(p => p.url === last);
                        if (previous) {
                            const image = new Image();
                            image.alt = "";
                            image.src = previous.url;
                            try { await image.decode(); } catch {}
                            if (stale()) return;
                            if (image.naturalWidth) show(layerFor(image, previous), previous, true);
                        }
                    }
                    // When a book is closed, let another title introduce the general rotation.
                    const first = photos.findIndex(p => p.id !== currentBook);
                    if (first > 0) [photos[0], photos[first]] = [photos[first], photos[0]];
                    poolSource = source;
                    position = 0;
                }
                for (let tries = 0; tries < Math.min(3, photos.length); tries++) {
                    const photo = photos[position++ % photos.length];
                    if (!restarting && current && (current.querySelector("img") ?? current).getAttribute("src") === photo.url) {
                        if (photos.length === 1) { currentSource = source; return; }
                        continue;
                    }
                    const image = new Image();
                    image.alt = "";
                    image.fetchPriority = "high";
                    image.src = photo.url;
                    try { await image.decode(); } catch {
                        if (stale()) return;
                        if (!image.complete || !image.naturalWidth) continue;
                    }
                    if (stale()) return;
                    const layer = incoming = layerFor(image, photo);
                    if (photo.video && !motion.matches) await videos.ready(layer);
                    if (incoming === layer) incoming = null;
                    if (stale()) { videos.discard(layer); return; }
                    show(layer, photo);
                    currentSource = source;
                    return;
                }
            } catch {
                catalogue = null;
            } finally {
                if (ticket === request) {
                    settled = true;
                    pendingSource = undefined;
                    schedule();
                }
            }
        };
        const sync = () => {
            document.body.classList.toggle("with-backdrop", visible && !!current);
            const source = selected();
            if (running() && source !== pendingSource && (!current || source !== currentSource || source !== poolSource))
                advance();
            schedule();
        };
        document.addEventListener("numa-book-change", () => {
            clearTimeout(this.selectionTimer);
            this.selectionTimer = setTimeout(sync, 0);
        }, {signal});
        title.addEventListener("focus", schedule, {signal});
        title.addEventListener("blur", schedule, {signal});
        title.addEventListener("pointerenter", () => { hovering = true; schedule(); }, {signal});
        title.addEventListener("pointerleave", () => { hovering = false; schedule(); }, {signal});
        motion.addEventListener("change", () => {
            if (motion.matches) {
                cameras.forEach(pan => pan.cancel());
                cameras.clear();
            } else if (current) cameras.set(current, startPan(current.querySelector("img") ?? current));
            schedule();
        }, {signal});
        signal.addEventListener("abort", () => cameras.forEach(pan => pan.cancel()), {once:true});
        document.addEventListener("visibilitychange", sync, {signal});
        this.observer = new IntersectionObserver(([entry]) => {
            if (signal.aborted) return;
            visible = entry.isIntersecting;
            sync();
        });
        this.observer.observe(stage);
    }

    disconnectedCallback() {
        this.controller.abort();
        clearTimeout(this.selectionTimer);
        this.observer.disconnect();
        document.body.classList.remove("with-backdrop");
    }
});

// Start partway through an eased drift, independently for speed and zoom.
function driftCurve(random, target, duration) {
    let rising = random() < .5;
    let from = target(!rising), to = target(rising);
    let start = -4 * random(), end = start + duration();
    return seconds => {
        while (seconds >= end) {
            start = end;
            end += duration();
            rising = !rising;
            from = to;
            to = target(rising);
        }
        const t = (seconds - start) / (end - start);
        return from + (to - from) * (1 - Math.cos(Math.PI * t)) / 2;
    };
}

// The cubic B-spline weights are nonnegative and sum to one. The maximum
// displacement of 7% stays inside the 8% margin at minimum zoom.
function* cameraFrames(random = Math.random) {
    let angle = random() * Math.PI * 2;
    const step = (random() < .5 ? -1 : 1) * Math.PI / 3;
    const nextPoint = () => {
        angle += step * (.8 + .4 * random());
        return [(4 + 3 * random()) * Math.cos(angle), (4 + 3 * random()) * Math.sin(angle)];
    };
    const zoom = driftCurve(random,
        inward => inward ? 1.205 + .015 * random() : 1.16 + .015 * random(),
        () => 14 + 8 * random());
    const speed = driftCurve(random,
        fast => fast ? .90 + .30 * random() : .35 + .25 * random(),
        () => 5 + 5 * random());
    const points = Array.from({length: 4}, nextPoint);
    // Integrate speed in spline segments per six seconds. Carry the fractional
    // position and neighbouring controls across one-minute animation batches.
    const interval = .25;
    let t = 0, rate = speed(0);
    for (let minute = 0; ; minute++) {
        yield Array.from({length: 60 / interval + 1}, (_, i) => {
            const seconds = minute * 60 + i * interval;
            if (i > 0) {
                const nextRate = speed(seconds);
                t += (rate + nextRate) / 2 * interval / 6;
                rate = nextRate;
                if (t >= 1) {
                    t -= 1;
                    points.shift();
                    points.push(nextPoint());
                }
            }
            const weights = [(1 - t) ** 3, 4 - 6*t*t + 3*t**3, 1 + 3*t + 3*t*t - 3*t**3, t**3];
            const [x, y] = [0, 1].map(axis => weights.reduce((sum, weight, j) =>
                sum + weight * points[j][axis], 0) / 6);
            const scale = zoom(seconds);
            return {transform: `translate(${x.toFixed(5)}%, ${y.toFixed(5)}%) scale(${scale.toFixed(5)})`};
        });
    }
}

function startPan(image) {
    const path = cameraFrames();
    const pan = image.animate(path.next().value, {duration: 60000, fill: "both"});
    pan.onfinish = () => {
        if (pan.playState !== "finished" || !image.isConnected) return;
        pan.effect.setKeyframes(path.next().value);
        pan.play();
    };
    return pan;
}

function shuffle(items) {
    for (let end = items.length - 1; end > 0; end--) {
        const index = Math.floor(Math.random() * (end + 1));
        [items[index], items[end]] = [items[end], items[index]];
    }
    return items;
}
