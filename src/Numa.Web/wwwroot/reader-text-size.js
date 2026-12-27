(() => {
    const root = document.documentElement;
    const storageKey = "numa.textSize";
    const minimum = 80;
    const maximum = 200;
    const step = 10;
    let size = 100;

    // Apply the TV bookmark before layout, even if this browser blocks storage.
    const tvEntry = new URLSearchParams(location.search).get("tv") === "1";
    if (tvEntry) root.setAttribute("data-tv", "");
    try {
        if (tvEntry) localStorage.setItem("numa.tv", "on");
        else root.toggleAttribute("data-tv", localStorage.getItem("numa.tv") === "on");
        const saved = Number(localStorage.getItem(storageKey));
        if (saved >= minimum && saved <= maximum && saved % step === 0) size = saved;
    } catch { }

    function applySize() {
        root.style.setProperty("--reading-text-scale", size / 100);
    }

    function updateControl(panel) {
        panel.querySelector("output").value = `${size}%`;
        panel.querySelector('[data-text-size-step="-1"]').setAttribute("aria-disabled", String(size === minimum));
        panel.querySelector('[data-text-size-step="1"]').setAttribute("aria-disabled", String(size === maximum));
    }

    applySize();
    function setSize(value) {
        size = value >= minimum && value <= maximum && value % step === 0 ? value : 100;
        try { localStorage.setItem(storageKey, String(size)); } catch {}
        applySize();
        const panel = document.getElementById("reading-text-size");
        if (panel) updateControl(panel);
    }

    window.numaTextSize = { get: () => size, set: setSize };
    document.addEventListener("beforetoggle", event => {
        if (event.target.id === "reading-text-size" && event.newState === "open") updateControl(event.target);
    }, true);

    document.addEventListener("click", event => {
        const button = event.target.closest("[data-text-size-step]");
        if (!button) return;

        const nextSize = size + Number(button.dataset.textSizeStep) * step;
        if (nextSize < minimum || nextSize > maximum) return;

        setSize(nextSize);
        document.dispatchEvent(new Event("numa-size-adjusted"));
        document.dispatchEvent(new Event("numa-reading-text-size"));
    });
})();
