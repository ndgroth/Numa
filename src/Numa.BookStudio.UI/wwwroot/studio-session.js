// Keep a local reader alive while a server-rendered Studio page owns the tab.
let session;
function connect() {
    session ??= new EventSource("/_numa/studio-session");
}
window.addEventListener("pagehide", () => {
    session?.close();
    session = null;
});
window.addEventListener("pageshow", connect);
connect();
