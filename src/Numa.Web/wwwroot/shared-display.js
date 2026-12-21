// Narrate only the screen's common words. Never turn the group's page for them.
let utterance;
function stop() {
    if (!utterance) return;
    utterance = null;
    speechSynthesis.cancel();
    const button = document.querySelector("[data-screen-listen]");
    if (button) {
        button.textContent = "Listen";
        button.setAttribute("aria-pressed","false");
    }
}
function refresh() {
    const button = document.querySelector("[data-screen-listen]");
    if (!button) { stop(); return; }
    button.hidden = !("speechSynthesis" in window);
}
document.addEventListener("numa-shared-screen", event => {
    if (!event.target.closest(".shared-screen")) return;
    stop();
    refresh();
});
document.addEventListener("click", event => {
    const button = event.target.closest("[data-screen-listen]");
    if (!button) return;
    if (utterance) { stop(); return; }
    const text = document.querySelector(".shared-screen numa-shared-page")?.screen?.text;
    if (!text) return;
    const status = document.querySelector("[data-screen-status]");
    const voices = speechSynthesis.getVoices().filter(voice => voice.localService);
    const language = document.documentElement.lang.split("-")[0];
    const voice = voices.find(voice => voice.lang.split("-")[0] === language);
    if (!voice) {
        status.textContent = "A matching device voice is unavailable.";
        return;
    }
    const line = new SpeechSynthesisUtterance(text);
    line.voice = voice;
    line.lang = voice.lang;
    line.onend = () => { if (utterance === line) stop(); };
    line.onerror = () => {
        if (utterance !== line) return;
        stop();
        status.textContent = "This device couldn’t play the narration.";
    };
    status.textContent = "";
    button.textContent = "Stop";
    button.setAttribute("aria-pressed","true");
    utterance = line;
    speechSynthesis.speak(line);
});
window.addEventListener("pagehide", stop);
new MutationObserver(() => {
    if (utterance && !document.querySelector(".shared-screen [data-screen-listen]")) stop();
}).observe(document.body,{childList:true,subtree:true});
