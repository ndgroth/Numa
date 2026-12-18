"""Exercise the real voice gate and decision bridge with synthetic, inaudible input.

Run with python tests/browser/voice_commands.py. All requests are intercepted.
No application, recognizer, audio hardware, microphone permission or account is used.
"""
from array import array
import io
from urllib.parse import urlparse
import wave

from playwright.sync_api import expect, sync_playwright

from listening_options import HTML, PASSAGE
from read_aloud import ASSETS, DECISION, WEB


ORIGIN = "http://localhost:39417"
CHOICES = """
<div id="reader-choices">
    <button class="choice" data-scene-request><span>Open the letter</span></button>
    <button class="choice" data-scene-request disabled><span>Unavailable</span></button>
    <button class="choice" data-scene-request hidden><span>Hidden</span></button>
    <button class="choice" data-scene-request><span id="second">Take the map</span></button>
    <form class="custom-form"><input id="custom-action" aria-label="Custom action">
        <label><input id="live" type="checkbox">Live AI</label>
    </form>
</div>"""
READER = HTML.replace(PASSAGE, '<p data-voice data-word-start="0">The door was shut.</p>').replace(DECISION, CHOICES)

SETUP = """
localStorage.setItem("numa.reading-audio.v1", JSON.stringify({enabled:false, volume:.25, lastVolume:.25}));
window.accepted = [];
window.permissionsAsked = [];
window.tracks = [];
window.arms = 0;
window.hiddenTab = hidden => {
    Object.defineProperty(document,"hidden",{value:hidden, configurable:true});
    document.dispatchEvent(new Event("visibilitychange"));
};
// A real MediaStreamTrack with no hardware attached. No microphone permission
// is requested, even if a test fails midway through setup.
Object.defineProperty(navigator, "mediaDevices", {value: {
    async getUserMedia(constraints) {
        permissionsAsked.push(constraints);
        const context = new AudioContext();
        const stream = context.createMediaStreamDestination().stream;
        tracks.push(stream.getAudioTracks()[0]);
        await context.close();
        return stream;
    }
}});
// Chromium's worklet loader can bypass Playwright interception. Supply the
// actual on-disk processor in a deterministic, offline worklet host. A real
// MessageChannel transfers the captured Float32Array back to the reader.
let processor, sampleRate, registered, channel;
class AudioWorkletProcessor {
    constructor() { this.port = channel.port2; }
}
function registerProcessor(name, klass) { registered = {name, klass}; }
Object.defineProperty(AudioContext.prototype,"audioWorklet",{get(){return {
    async addModule(path) {
        if (new URL(path, location.href).pathname !== "/sound-library/command-capture.js")
            throw new Error("Unrecognized worklet request");
        __COMMAND_PROCESSOR__
    }
};}});
AudioContext.prototype.createMediaStreamSource = function(stream) {
    if (!tracks.includes(stream.getAudioTracks()[0])) throw new Error("Unexpected audio input");
    return {connect(target) { window.inputGate=target; }, disconnect() { window.inputGate=null; }};
};
window.AudioWorkletNode = class {
    constructor(context, name, options) {
        if (name !== registered.name || options.numberOfOutputs!==0) throw new Error("Wrong gate");
        channel = new MessageChannel();
        this.port = channel.port1;
        sampleRate = context.sampleRate;
        processor = new registered.klass();
        channel.port2.addEventListener("message",e=>{ if(e.data==="listen") arms++; });
    }
    disconnect() { this.port.close(); channel.port2.close(); }
};
window.pulse = async function() {
    if(!inputGate || !tracks.at(-1).enabled || tracks.at(-1).readyState!=="live")
        throw new Error("Input was not connected");
    const context = new OfflineAudioContext(1, Math.round(1.35*sampleRate), sampleRate);
    const oscillator = context.createOscillator();
    oscillator.frequency.value = 440;
    const gain = context.createGain();
    gain.gain.value = .15;
    oscillator.connect(gain).connect(context.destination);
    oscillator.start(.25);
    oscillator.stop(.5);
    const pcm = (await context.startRendering()).getChannelData(0);
    for(let i=0; i+128<=pcm.length; i+=128)
        processor.process([[pcm.subarray(i,i+128)]]);
};
"""


def main():
    empty = io.BytesIO()
    with wave.open(empty, "wb") as track:
        track.setparams((1, 2, 24000, 0, "NONE", "NONE"))
        track.writeframes(b"\0\0" * 2800)
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        context = browser.new_context(viewport={"width": 440, "height": 780}, service_workers="block")
        context.add_init_script(SETUP.replace("__COMMAND_PROCESSOR__",
            (ASSETS / "command-capture.js").read_text(encoding="utf-8")))
        errors, phrases, prompts, received = [], [], [], []
        page = context.new_page()
        page.set_default_timeout(12000)
        page.on("pageerror", lambda exc: errors.append(str(exc)))

        def intercept(route):
            request = route.request
            path = urlparse(request.url).path
            name = path.split("/")[-1]
            if request.url.startswith(ORIGIN + "/"):
                if path == "/fixture":
                    return route.fulfill(body=READER, content_type="text/html")
                if name == "speech-options":
                    return route.fulfill(json={"recognition": True, "openRouter": True})
                if name == "plan":
                    return route.fulfill(json={"layers": []})
                if name == "read-aloud":
                    prompts.append(request.post_data_json["text"])
                    return route.fulfill(body=empty.getvalue(), content_type="audio/wav")
                if name == "recognize-command" and phrases:
                    received.append((request.method, request.headers, request.post_data_buffer))
                    text, confidence = phrases.pop(0)
                    return route.fulfill(json={"text": text, "confidence": confidence})
                for folder in (WEB, ASSETS, WEB.parents[2] / "images/controls"):
                    if name.endswith((".js", ".css", ".svg")) and (folder / name).is_file():
                        return route.fulfill(path=folder / name)
            errors.append(request.url)
            return route.abort()

        context.route("**/*", intercept)
        page.goto(ORIGIN + "/fixture")
        options = page.get_by_label("Listening options", exact=True)
        enable = page.get_by_role("checkbox", name="Voice control", exact=True)
        status = page.locator(".mic-banner span")
        off = page.get_by_role("button", name="Turn off microphone")
        expect(page.get_by_role("button", name="Read aloud", exact=True)).to_be_enabled()
        page.evaluate("""numaPages.bindProse(document.querySelector('[data-paginate]'), {
            async invokeMethodAsync(...args) { accepted.push(args); return true; }
        }, [])""")
        options.click()
        expect(enable).not_to_be_checked()
        assert page.evaluate("isSecureContext && permissionsAsked.length === 0")
        assert not received
        source = page.get_by_label("Voice source", exact=True)
        source.select_option("openRouter")
        enable.click()
        expect(enable).not_to_be_checked()
        assert page.evaluate("permissionsAsked.length === 0")
        source.select_option("device")
        enable.click()
        expect(status).to_have_text("Listening")
        page.wait_for_function("arms === 1")
        assert page.evaluate("permissionsAsked.length === 1 && permissionsAsked[0].video === false && "
                             "permissionsAsked[0].audio.channelCount === 1 && tracks[0].readyState === 'live'")

        def command(phrase, message, confidence=0.98):
            phrases.append((phrase, confidence))
            before = page.evaluate("arms")
            page.evaluate("pulse()")
            expect(status).to_have_text(message)
            # The mock accepts the action without replacing the page. A real
            # accepted action keeps the gate muted until a page change or timeout.
            page.wait_for_function("prior => arms > prior", arg=before)
            assert not phrases
            method, headers, raw = received[-1]
            assert method == "POST" and headers["x-numa-speech"] == "1"
            assert headers["content-type"] == "application/octet-stream"
            samples = array("h", raw)
            assert 0.6 * 16000 < len(samples) <= 8 * 16000
            assert 500 < max(samples) < 10_000 and min(samples) < -500
            assert max(abs(value) for value in samples[-6400:]) < 50

        def commits():
            return page.evaluate("accepted")

        command("choose two", "Confirm or cancel · Take the map")
        assert not commits() and prompts == ["Your choice. Take the map. Say confirm or cancel."]
        command("cancel", "Cancelled. Listening.")
        command("confirm", "No action awaiting confirmation.")
        assert not commits()

        command("choose one", "Confirm or cancel · Open the letter")
        command("confirm", "Please repeat the command.", confidence=.65)
        command("confirm", "No action awaiting confirmation.")
        assert not commits()

        command("choose two", "Confirm or cancel · Take the map")
        page.locator("#second").evaluate("node => node.textContent = 'Check the room'")
        command("confirm", "The options changed. Choose again.")
        assert not commits()
        command("choose one", "Confirm or cancel · Open the letter")
        command("confirm", "Continuing…")
        selected = [["ConfirmSpoken", "reading/2/0", 0, "Open the letter"]]
        assert commits() == selected
        command("confirm", "No action awaiting confirmation.")
        assert commits() == selected

        page.locator("#live").check()
        command("action go upstairs", "Use an empty action field with Live AI off.")
        page.locator("#live").uncheck()
        command("action check the stairs", "Confirm or cancel · check the stairs")
        assert prompts[-1] == "Your action. check the stairs. Say confirm or cancel."
        assert commits() == selected
        page.locator("#custom-action").fill("Keep my typed action")
        command("confirm", "The options changed. Choose again.")
        expect(page.locator("#custom-action")).to_have_value("Keep my typed action")
        page.locator("#custom-action").fill("")
        command("action read the note", "Confirm or cancel · read the note")
        assert commits() == selected
        command("confirm action", "Continuing…")
        selected.append(["ConfirmSpoken", "reading/2/0", -1, "read the note"])
        assert commits() == selected

        command("choose two", "Confirm or cancel · Check the room")
        page.evaluate("hiddenTab(true)")
        expect(off).to_be_hidden()
        assert page.evaluate("tracks.every(track => track.readyState === 'ended')")
        page.evaluate("hiddenTab(false)")
        options.click()
        expect(enable).not_to_be_checked()
        assert page.evaluate("permissionsAsked.length === 1")
        enable.click()
        expect(status).to_have_text("Listening")
        command("confirm", "No action awaiting confirmation.")
        assert commits() == selected
        off.click()
        assert page.evaluate("permissionsAsked.length === 2 && tracks.every(t => !t.enabled || t.readyState === 'ended')")
        assert not errors, errors
        browser.close()
        print("Passed real voice gate, opt-in, confirmation, stale decisions, dictation and hidden-tab release.")


if __name__ == "__main__":
    main()
