class ReaderImage extends HTMLElement {
    static observedAttributes = ["data-url"];
    images = new Set();

    release(url) {
        if (this.images.delete(url)) URL.revokeObjectURL(url);
    }

    // Let the rendered image, not the order of completed requests, determine
    // when an old blob can be retired.
    attributeChangedCallback(name, previous, current) {
        if (previous !== current) this.release(previous);
    }

    disconnectedCallback() {
        this.stop();
        for (const url of this.images) this.release(url);
    }

    stop() {
        this.controller?.abort();
    }

    async start(path, receiver, reading, turn, request = turn) {
        this.stop();
        const controller = this.controller = new AbortController();
        const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(240000)]);
        const notify = (url, pending, authored = false) => !controller.signal.aborted &&
            receiver.invokeMethodAsync("ReaderImageUpdated", reading, turn, url, pending, request, authored);
        let nextImage;
        try {
            let pending = false;
            while (!signal.aborted) {
                const response = await fetch(path, { headers: { "X-Numa-Image": "1" }, signal, cache: "no-store", redirect: "error" });
                if (signal.aborted) break;
                if (!pending && response.status === 204 && response.headers.get("X-Numa-Image") === "authored") {
                    await notify(null, false, true);
                    return;
                }
                if (response.status === 202) {
                    const status = response.headers.get("Location");
                    if (status) {
                        const next = new URL(status, location.origin);
                        if (next.origin !== location.origin) break;
                        path = next.href;
                    }
                    if (!pending && await notify(null, true) === false) return;
                    pending = true;
                    await new Promise(resolve => {
                        const done = () => { clearTimeout(timer); signal.removeEventListener("abort", done); resolve(); };
                        const timer = setTimeout(done, 2400);
                        signal.addEventListener("abort", done, { once: true });
                        if (signal.aborted) done();
                    });
                    continue;
                }
                if (response.status !== 200) break;
                const { url } = await response.json();
                if (typeof url !== "string" || !url.trim() || signal.aborted) break;
                const asset = new URL(url, location.origin);
                if (asset.origin !== location.origin) break;
                const image = await fetch(asset, { signal, redirect: "error" });
                if (image.status !== 200) break;
                const blob = await image.blob();
                if (!blob.size || signal.aborted) break;
                nextImage = URL.createObjectURL(blob);
                this.images.add(nextImage);
                const prepared = new Image();
                prepared.src = nextImage;
                await prepared.decode();
                if (signal.aborted) break;
                if (await notify(nextImage, false) !== false) nextImage = null;
                return;
            }
        } catch { /* A failed candidate leaves the current picture in place. */ }
        finally { if (nextImage && nextImage !== this.dataset.url) this.release(nextImage); }
        await notify(null, false);
    }
}

if (!customElements.get("numa-reader-image")) customElements.define("numa-reader-image", ReaderImage);
window.numaReaderImage = {
    start: (element, ...args) => { element.start(...args).catch(() => {}); },
    stop: element => element.stop()
};
