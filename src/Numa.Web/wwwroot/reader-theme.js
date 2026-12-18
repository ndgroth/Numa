(() => {
    const root = document.documentElement;
    const storageKey = "numa.theme";
    const themes = new Set(document.currentScript.dataset.themes.split(" "));
    const themeColor = document.querySelector('meta[name="theme-color"]');

    function browserTheme() {
        try { return localStorage.getItem(storageKey); }
        catch { return null; }
    }

    function updateBrowserChrome() {
        const background = getComputedStyle(root).getPropertyValue("--mud-palette-background").trim();
        if (background && themeColor) themeColor.content = background;
    }

    const initialTheme = root.dataset.accountTheme ?? browserTheme();
    if (themes.has(initialTheme)) root.dataset.theme = initialTheme;
    document.addEventListener("DOMContentLoaded", updateBrowserChrome, { once: true });

    window.numaTheme = {
        get: () => root.dataset.theme,
        apply(theme, saveInBrowser) {
            if (!themes.has(theme)) throw new Error("Unknown reader theme.");
            if (saveInBrowser) localStorage.setItem(storageKey, theme);
            root.dataset.theme = theme;
            if (root.hasAttribute("data-account-theme")) root.dataset.accountTheme = theme;
            updateBrowserChrome();
            document.dispatchEvent(new Event("numa-reading-text-size"));
        }
    };
})();
