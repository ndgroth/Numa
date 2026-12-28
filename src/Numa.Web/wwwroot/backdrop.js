// The layout keeps this rotation alive across browsing pages. Only public
// covers participate, independently of the selected book or banner playback.
customElements.define("numa-backdrop", class extends HTMLElement {
    connectedCallback() {
        this.innerHTML = `
            <div class="backdrop-art" aria-hidden="true"></div>
            <div class="backdrop-credit" role="group" aria-label="Background cover" hidden>
                <a></a>
            </div>`;
        const stage = this.querySelector(".backdrop-art");
        const credit = this.querySelector(".backdrop-credit");
        const title = credit.querySelector("a");
        const motion = matchMedia("(prefers-reduced-motion: reduce)");
        const {signal} = this.controller = new AbortController();
        let visible = false, hovering = false, pending = false, settled = false;
        let books, queue = [], current, timer;
        const running = () => visible && !document.hidden && !signal.aborted;
        const paused = () => motion.matches || hovering || title.matches(":focus");
        this.readyForPage = () => settled;

        const cameras = new Map();
        const schedule = () => {
            clearTimeout(timer);
            const stopped = !running() || paused();
            for (const pan of cameras.values()) {
                if (stopped && pan.playState !== "paused") pan.pause();
                if (!stopped && pan.playState === "paused") pan.play();
            }
            if (!pending && !stopped && (!books || books.length > (current ? 1 : 0)))
                timer = setTimeout(advance, 16000 + Math.random() * 9000);
        };

        // Keep the outgoing cover fully opaque and moving until its replacement
        // has decoded and faded in. At most two layers are needed.
        const show = (image, book) => {
            const previous = current;
            current = image;
            previous?.classList.replace("showing", "leaving");
            if (!motion.matches) {
                image.style.setProperty("--fade-time", (2500 + Math.random() * 1500) + "ms");
                cameras.set(image, startPan(image));
            }
            stage.append(image);
            if (previous) image.getBoundingClientRect();
            image.classList.add("showing");
            if (previous) {
                const discard = () => {
                    cameras.get(previous)?.cancel();
                    cameras.delete(previous);
                    previous.remove();
                };
                const fade = image.getAnimations().find(a => a.transitionProperty === "opacity");
                if (fade) fade.finished.then(discard, discard);
                else discard();
            }
            title.href = "/catalogue?title=" + encodeURIComponent(book.id);
            title.textContent = book.title;
            title.title = "View " + book.title + " in the Shop";
            credit.hidden = false;
            document.body.classList.add("with-backdrop");
        };

        const advance = async () => {
            if (pending || !running() || (current && paused())) return;
            pending = true;
            try {
                if (!books) {
                    const response = await fetch("/shop-backdrops", {signal});
                    if (!response.ok) return;
                    books = await response.json();
                }
                // Limit failed downloads and retain the last good cover.
                for (let tries = 0; tries < Math.min(3, books.length); tries++) {
                    if (!running() || (current && paused())) return;
                    const previous = current?.getAttribute("src");
                    if (!queue.length) queue = shuffledCovers(books, previous);
                    const book = queue[0];
                    if (book.coverUrl === previous) { queue.shift(); continue; }
                    const image = new Image();
                    image.alt = "";
                    image.src = book.coverUrl;
                    try { await image.decode(); } catch {
                        if (!image.complete || !image.naturalWidth) { queue.shift(); continue; }
                    }
                    if (!running() || (current && paused())) return;
                    queue.shift();
                    show(image, book);
                    break;
                }
            } catch {
                books = null;
            } finally {
                pending = false;
                settled = true;
                schedule();
            }
        };
        const sync = () => {
            document.body.classList.toggle("with-backdrop", visible && !!current);
            if (!current && running()) advance();
            schedule();
        };
        title.addEventListener("focus", schedule, {signal});
        title.addEventListener("blur", schedule, {signal});
        title.addEventListener("pointerenter", () => { hovering = true; schedule(); }, {signal});
        title.addEventListener("pointerleave", () => { hovering = false; schedule(); }, {signal});
        motion.addEventListener("change", () => {
            if (motion.matches) {
                cameras.forEach(pan => pan.cancel());
                cameras.clear();
            } else if (current) cameras.set(current, startPan(current));
            schedule();
        }, {signal});
        signal.addEventListener("abort", () => {
            clearTimeout(timer);
            cameras.forEach(pan => pan.cancel());
        }, {once:true});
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
        this.observer.disconnect();
        document.body.classList.remove("with-backdrop");
    }
});

// Every public cover gets one turn per pass, without repeating at the seam.
function shuffledCovers(books, previous) {
    const covers = shuffle([...books]);
    if (covers.length > 1 && covers[0].coverUrl === previous)
        covers.push(covers.shift());
    return covers;
}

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
