// A local audition of the suggested takes. No editing or provider requests.
const panel = document.querySelector(".foley-suggestions");
const preview = panel?.querySelector("[data-foley-preview]");
if (preview) {
    const sounds = [...panel.querySelectorAll("audio")];
    const status = panel.querySelector("[data-foley-message]");
    let playing = false;
    function stop() {
        playing = false;
        preview.textContent = "Play together";
        for (const clip of sounds) {
            clip.pause();
            clip.currentTime = 0;
        }
    }
    for (const clip of sounds) {
        clip.volume = 1 / sounds.length;
        clip.addEventListener("ended", () => {
            if (playing && sounds.every(sound => sound.ended || sound.paused)) stop();
        });
    }
    preview.hidden = false;
    preview.addEventListener("click", async () => {
        status.textContent = "";
        if (playing) return stop();
        playing = true;
        preview.textContent = "Stop preview";
        try {
            await Promise.all(sounds.map(sound => {
                sound.currentTime = 0;
                return sound.play();
            }));
        } catch {
            if (playing) {
                status.textContent = "One of these recordings could not play.";
                stop();
            }
        }
    });
    window.addEventListener("pagehide", stop);
}
