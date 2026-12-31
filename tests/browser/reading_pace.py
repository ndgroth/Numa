"""Check the ordinary page clock and authored loop handoffs with local Web Audio."""
from threading import Thread
from http.server import ThreadingHTTPServer

from playwright.sync_api import sync_playwright

from reading_sound import Handler


def studio(browser, origin):
    page = browser.new_page()
    errors = []
    page.on("pageerror", lambda exc: errors.append(str(exc)))
    page.add_init_script("localStorage.setItem('numa.reading-audio.v1', JSON.stringify({enabled:false}))")
    page.goto(origin)
    page.evaluate("""() => {
        const reader = document.body.appendChild(document.createElement("section"));
        reader.className = "paper reader";
        reader.innerHTML = '<numa-sound data-plan="/plan" data-reading="studio" data-turn="2" data-active="yes"></numa-sound>' +
            '<p data-word-start="80" data-voice>Someone waited.</p>' +
            '<div data-word-start="82"><p data-voice>The latch clicked.</p></div>';
        const fetchNow = window.fetch;
        const layer = word => ({key:'door:'+word,word,kind:'effect',repeat:'once',files:['/sound-library/door-1.mp3']});
        window.fetch = (url,options) => options?.method==="POST"
            ? Promise.resolve(Response.json({layers:[layer(84),layer(85)]})) : fetchNow(url,options);
        window.sound = reader.querySelector("numa-sound");
        sound.button.click();
    }""")
    page.wait_for_function("sound.layers.get('door:84')?.waiting")
    assert page.evaluate("sound.pageClock.first===80 && sound.cueWords().join(',')==='84'")
    page.wait_for_function("sound.played.has('door:84')")
    assert page.evaluate("sound.ctx.currentTime >= sound.pageClock.since + 1.19")
    assert not errors, errors
    page.close()


def exercise(browser, origin):
    page = browser.new_page()
    errors = []
    page.on("pageerror", lambda exc: errors.append(str(exc)))
    page.add_init_script("localStorage.setItem('numa.reading-audio.v1', JSON.stringify({enabled:false}))")
    page.goto(origin)
    page.evaluate("""async () => {
        window.sound = document.querySelector("numa-sound");
        window.passage = document.body.appendChild(document.createElement("article"));
        passage.dataset.paginate = "";
        window.bed = "atmosphere:authored";
        window.track = "/sound-library/generated-" + "a".repeat(64) + ".mp3";
        window.background = {key:bed,kind:"background",repeat:"loop",atmosphere:true,files:[track],gain:.4};
        window.take = n => "/sound-library/paper-" + n + ".mp3";
        window.effect = (key,word) => ({key,word,kind:"effect",repeat:"once",files:[1,2,3].map(take)});
        window.next = (start,end,anchor=start,pace=600) => {
            Object.assign(passage.dataset,{soundStart:start,soundEnd:end,soundPace:pace,soundAnchor:anchor});
            return sound.refresh();
        };
        window.plan = {acoustics:"room", changes:[{word:111,room:"hall"}],
            layers:[background, effect("past",101), effect("close",108),
                effect("later",120), effect("hidden",128)]};
        window.requests = [];
        const fetchNow = window.fetch;
        window.fetch = (url,options) => {
            if (options?.method==="POST") return Promise.resolve(Response.json(plan));
            requests.push(url);
            return fetchNow(url===track ? "/sound-library/room-1.mp3" : url,options);
        };
        window.beds = [];
        const start = AudioBufferSourceNode.prototype.start;
        AudioBufferSourceNode.prototype.start = function(at,offset,...args) {
            if (this.loop) beds.push({at,offset,buffer:this.buffer});
            return start.call(this,at,offset,...args);
        };
        await next(100,128,102);
        sound.button.click();
    }""")
    page.wait_for_function("beds.length && sound.layers.get('close')?.waiting")
    assert page.evaluate("""sound.mix.profile==='room' && sound.cueWords().join(',')==='108,120' &&
        !sound.played.has('past') && requests.length===1 && requests[0]===track""")
    page.wait_for_function("sound.played.has('close')")
    assert page.evaluate("sound.ctx.currentTime >= sound.pageClock.since + .59")
    page.wait_for_function("sound.mix.profile==='hall'")
    # A slow request on the next page must not allow the old page's pending
    # effect to sound. The same atmosphere should continue through the wait.
    page.evaluate("""() => {
        window.original = sound.layers.get(bed).voice;
        const fetchNow = window.fetch;
        window.fetch = (url,options) => {
            if (options?.method==="POST") {
                window.fetch = fetchNow;
                return new Promise(resolve=>window.releasePage=()=>resolve(Response.json({layers:[background]})));
            }
            return fetchNow(url,options);
        };
        void next(128,140);
    }""")
    page.wait_for_timeout(1200)
    assert page.evaluate("!sound.played.has('later') && requests.length===2 && !original.interrupted")
    page.evaluate("releasePage()")
    page.wait_for_function("!!sound.plan && !sound.staging")
    assert page.evaluate("sound.layers.get(bed).voice===original")
    # New occurrences use the other takes, including after a page reflow.
    for pos in (140, 150):
        page.evaluate("""async pos => {
            window.plan = {layers:[background,effect("paper:" + pos,pos)]};
            await next(pos,pos+10);
        }""", pos)
        page.wait_for_function("pos => sound.played.has('paper:' + pos)", arg=pos)
    assert page.evaluate("new Set(requests).size===4 && requests.length===4")
    # A cinema start replaces the estimated clock with the narrator's position.
    page.evaluate("""async () => {
        window.plan = {layers:[background,effect('narrated',155)]};
        await sound.cinematic('start',150);
    }""")
    page.wait_for_timeout(800)
    assert page.evaluate("!sound.pageClock && sound.layers.get('narrated')?.waiting")
    page.evaluate("sound.narratedThrough(156)")
    page.wait_for_function("sound.performanceCues.has('narrated')")
    # Wait for the real 9-second room recording to turn over. Short takes play
    # a full extra native cycle before blending back into the same approved clip.
    page.wait_for_function("beds.length===2", timeout=22000)
    assert page.evaluate("""beds[0].offset===0 && beds[1].offset>0 && beds[0].buffer===beds[1].buffer &&
        requests.filter(f=>f===track).length===1 && original.interrupted?.crossfade &&
        original.end===sound.layers.get(bed).voice.attackEnd""")
    page.evaluate("sound.button.click()")
    page.wait_for_function("!sound.layers.size && !sound.mix.voices.size")
    assert not errors, errors
    page.close()


if __name__ == "__main__":
    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        try:
            with sync_playwright() as pw:
                browser = pw.chromium.launch(headless=True)
                origin = f"http://127.0.0.1:{server.server_port}"
                studio(browser, origin)
                exercise(browser, origin)
                browser.close()
        finally:
            server.shutdown()
    print("Ordinary reading pace, re-entry, page cancellation, cinema handoff and approved take rotation passed.")
