"""Live recognition smoke test using only generated speech on a virtual input.

Run this against local Studio. The browser has no microphone permission.
The test cancels a source choice, then confirms a page turn in a new preview.
"""
import sys
from urllib.parse import urlparse
from playwright.sync_api import sync_playwright, expect


SETUP = """
localStorage.setItem("numa.reading-audio.v1",JSON.stringify({enabled:false,volume:.25,lastVolume:.25}));
window.tracks=[];
Object.defineProperty(navigator.mediaDevices,'getUserMedia',{value:async () => {
    const ac=window.inputCtx=new AudioContext(), out=window.out=ac.createMediaStreamDestination();
    await ac.resume();
    tracks.push(...out.stream.getTracks());
    return out.stream;
}});
window.syntheticCommand=async text=>{
    const response=await fetch('/sound-library/read-aloud',{
        method:'POST',headers:{'X-Numa-Speech':'1','Content-Type':'application/json'},
        body:JSON.stringify({locale:'en',text})
    });
    if(!response.ok) throw Error('Device voice unavailable '+response.status);
    const source=inputCtx.createBufferSource();
    source.buffer=await inputCtx.decodeAudioData(await response.arrayBuffer());
    source.connect(out);
    source.start(inputCtx.currentTime+.48);
};
"""


def exercise(base):
    assert urlparse(base).hostname in ("localhost", "127.0.0.1")
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page()
        page.set_default_timeout(37000)
        page.add_init_script(SETUP)
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.on("request", lambda r: errors.append(r.url) if "openrouter-speech" in r.url else None)
        page.goto(base + "/manuscripts/gold-rush/play")
        page.locator('select[name="scenario"]').select_option("as-source-narrator")
        with page.expect_navigation():
            page.get_by_role("button", name="Start again", exact=True).click()
        url = page.url
        revision = page.locator('.reset input[name="revision"]').input_value()
        options = page.get_by_label("Listening options",exact=True)
        options.click()
        mic = page.get_by_role("checkbox", name="Voice control",exact=True)
        expect(mic).not_to_be_checked()
        assert page.evaluate("tracks.length===0")
        mic.check()
        status = page.locator(".mic-banner span")
        expect(status).to_have_text("Listening",timeout=12000)

        def speak(text):
            with page.expect_response("**/sound-library/recognize-command") as rec:
                page.evaluate("syntheticCommand",text)
            assert rec.value.ok, rec.value.status
            # Confirmation can unload the response document immediately.
            if text != "Confirm.": print(text,rec.value.json())

        speak("Choose two.")
        expect(status).to_have_text("Confirm or cancel · Keep reading",timeout=30000)
        speak("Cancel.")
        expect(status).to_have_text("Cancelled. Listening.",timeout=10000)
        assert page.url==url and page.locator('.reset input[name="revision"]').input_value()==revision
        page.get_by_role("button", name="Turn off microphone").click()
        assert page.evaluate("tracks.length===1 && tracks[0].readyState==='ended'")
        options.click()
        mic.check()
        expect(status).to_have_text("Listening",timeout=12000)
        speak("Option two.")
        expect(status).to_have_text("Confirm or cancel · Keep reading",timeout=30000)
        with page.expect_navigation():
            speak("Confirm.")
        assert page.url!=url and page.locator('.reset input[name="revision"]').input_value()==revision
        assert page.evaluate("tracks.length===0")
        assert not errors, errors
        for headers, body, expected in [
            ({}, bytes(16000), 403),
            ({"X-Numa-Speech":"1","Origin":"https://other.invalid"}, bytes(16000),403),
            ({"X-Numa-Speech":"1"}, bytes(256002),400),
            ({"X-Numa-Speech":"1"}, bytes(9999),400),
            ({"X-Numa-Speech":"1"}, bytes(16000),200),
        ]:
            reply=page.request.post(base+"/sound-library/recognize-command",data=body,headers={
                "Content-Type":"application/octet-stream",**headers})
            assert reply.status==expected, reply.status
            if expected==200: assert reply.json()=={"text":"","confidence":0}
        browser.close()
        print("Verified local speech, worklet, recognition, read-back, cancellation and request bounds.")


if __name__=="__main__":
    exercise(sys.argv[1].rstrip("/") if len(sys.argv)>1 else "http://127.0.0.1:5094")
