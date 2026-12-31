// The reader still owns its URLs, native form submissions and Blazor circuit.
// Silence the desktop player when leaving Numa for an unrelated document.
const reader = document.querySelector("iframe[data-numa-reader]");
const track = document.querySelector("audio[data-browsing-track]");
reader.addEventListener("load", () => {
    const page = reader.contentDocument;
    if (!page?.querySelector('script[data-src][src*="browsing-music"]')) track.pause();
    if (!page) return;
    if (document.activeElement === document.body) reader.focus();

    // Keep bookmarks, reload and the window title tied to the reader's
    // current page. Leave external checkout in the top-level browser.
    const reflect = () => {
        if (reader.contentDocument !== page) return;
        if (page.title) document.title = page.title;
        if (page.URL !== location.href) history.replaceState(null, "", page.URL);
    };
    reflect();
    page.defaultView.navigation?.addEventListener("currententrychange", reflect);
    new MutationObserver(reflect).observe(page.head, {childList:true, subtree:true, characterData:true});
    page.addEventListener("submit", event => {
        if (event.target.matches('form[action^="/payments/"]')) event.target.target = "_top";
    }, true);
});
