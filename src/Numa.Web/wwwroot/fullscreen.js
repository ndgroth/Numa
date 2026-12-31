const browserFullscreen = window.matchMedia("(display-mode: fullscreen)");

// The browser can still show its own controls at the edge of the screen.
const enterFullscreen = () => document.documentElement.requestFullscreen({navigationUI:"hide"});

function updateFullscreenControl() {
    const active = Boolean(document.fullscreenElement);
    for (const button of document.querySelectorAll("[data-fullscreen-toggle]")) {
        // Browser F11 owns the window. The document API cannot exit that mode.
        button.hidden = !document.fullscreenEnabled || (browserFullscreen.matches && !active);
        const label = active ? "Exit full screen" : "Enter full screen";
        button.setAttribute("aria-label", label);
        button.setAttribute("aria-pressed", String(active));
        button.title = label;
        button.querySelector("[data-fullscreen-enter]").hidden = active;
        button.querySelector("[data-fullscreen-exit]").hidden = !active;
    }
}

async function enterFullscreenOnLaunch() {
    if (document.visibilityState !== "visible") return;
    document.removeEventListener("visibilitychange", enterFullscreenOnLaunch);
    if (!document.fullscreenEnabled || document.fullscreenElement || browserFullscreen.matches) return;

    try {
        await enterFullscreen();
    } catch {
        // Browsers that require a gesture leave the header control available.
    }
}

document.addEventListener("click", async event => {
    const button = event.target.closest("[data-fullscreen-toggle]");
    if (!button) return;
    const status = document.querySelector("[data-fullscreen-status]");
    try {
        if (document.fullscreenElement) await document.exitFullscreen();
        else await enterFullscreen();
        if (status) status.textContent = "";
    } catch {
        if (status) status.textContent = "Full screen is unavailable. Try your browser's full-screen control.";
    }
});

document.addEventListener("fullscreenchange", updateFullscreenControl);
browserFullscreen.addEventListener("change", updateFullscreenControl);
new MutationObserver(updateFullscreenControl).observe(document.body, { childList: true, subtree: true });
updateFullscreenControl();

if (window === window.top) {
    document.addEventListener("visibilitychange", enterFullscreenOnLaunch);
    void enterFullscreenOnLaunch();
}
