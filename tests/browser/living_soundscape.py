"""Offline Web Audio checks for layered, place-specific reading sound."""
from http.server import ThreadingHTTPServer
from threading import Thread

from playwright.sync_api import sync_playwright

from reading_sound import Handler


def fixture(browser, origin, errors):
    page = browser.new_page()
    page.on("pageerror", lambda exc: errors.append(str(exc)))
    page.add_init_script("localStorage.setItem('numa.reading-audio.v1', JSON.stringify({enabled:false}))")
    page.goto(origin)
    page.evaluate("""() => {
        window.player=document.querySelector("numa-sound");
        window.passage=document.body.appendChild(document.createElement("article"));
        passage.dataset.paginate="";
        window.clip=id=>"/sound-library/generated-"+id.repeat(64)+".mp3";
        window.site="ac15b78c7d91ab021aed02a1";
        window.layer=(soundscape,id,files,options={})=>({
            soundscape,key:"soundscape:"+id,kind:"background",repeat:"loop",
            signature:site,files,gain:.55,...options
        });
        window.bed=layer("bed","abc",[clip("a"),clip("b")],{steady:true});
        window.requests=[];
        window.starts=[];
        window.active=key=>player.layers.get(key)?.voice;
        const fetchNow=window.fetch;
        window.fetch=(url,options)=>{
            if (options?.method==="POST") return Promise.resolve(Response.json(window.plan));
            const index="abcde".split("").findIndex(id=>clip(id)===url);
            if (index<0 || options.headers?.["X-Numa-Sound"]!=="1") throw Error("Unexpected clip");
            requests.push(url);
            if (index===4) return new Promise((resolve,reject)=>{
                window.delayed=options.signal;
                delayed.addEventListener("abort",()=>reject(delayed.reason),{once:true});
            });
            const name=["atmoindoorair-1","atmoindoorair-2","room-1","snap-1"][index];
            return fetchNow("/sound-library/"+name+".mp3",options);
        };
        window.display=async (start,end,layers,changes=[])=>{
            Object.assign(passage.dataset,{soundStart:start,soundEnd:end,soundPace:300});
            window.plan={layers,changes,acoustics:"room"};
            await player.refresh();
        };
        window.observe=()=>{
            const begin=player.mix.start.bind(player.mix);
            player.mix.start=(...args)=>{
                const voice=begin(...args);
                if (voice) starts.push(voice);
                return voice;
            };
        };
    }""")
    return page


def start_rotation(page):
    page.evaluate("""async () => {
        await player.cinematic("start");
        observe();
        await display(0,40,[bed]);
    }""")
    page.wait_for_function("!!active(bed.key)")
    page.evaluate("""async () => {
        window.first=active(bed.key);
        await display(40,90,[{...bed,files:bed.files.slice().reverse(),gain:.4}]);
    }""")
    assert page.evaluate("""first===active(bed.key) && first.motion && first.tone<0 &&
        first.source.buffer.duration>67 && first.source.buffer.duration<80 && requests.length===1""")


def finish_rotation(page):
    # Real 68 and 79 second arrangements. Wait for the production audio clock,
    # including advance decoding and the overlap with the next approved take.
    page.wait_for_function("starts.length===2", timeout=82000)
    assert page.evaluate("""requests.length===2 && requests[0]!==requests[1] &&
        active(bed.key).source.buffer.duration!==first.source.buffer.duration &&
        first.interrupted.crossfade && first.end===active(bed.key).attackEnd &&
        first.tone===active(bed.key).tone""")
    page.evaluate("""async () => {
        window.second=active(bed.key);
        await display(90,120,[{...bed,signature:"ab0073f3"}]);
    }""")
    page.wait_for_function("active(bed.key)!==second && !!active(bed.key)")
    assert page.evaluate("second.interrupted.crossfade && second.tone!==active(bed.key).tone")
    page.evaluate("player.button.click()")
    page.wait_for_function("player.layers.size===0 && player.mix.voices.size===0")


def transitions(page):
    page.evaluate("""async () => {
        await player.cinematic("start",100);
        observe();
        const texture=layer("texture","s2",[clip("c")],{word:104,endWord:115,immediate:true,
            space:{from:{pan:.6,metres:4,material:"wood"}}});
        const detail=layer("detail","s3",[clip("d")],{word:107,endWord:119,repeat:"random",immediate:true,
            variation:{minGap:1,maxGap:1.15,minIntensity:.4,maxIntensity:.9,minRate:.9,maxRate:1.06}});
        const delayed=layer("detail","s4",[clip("e")],{word:113,endWord:114,repeat:"random",immediate:true});
        await display(100,130,[{...bed,word:102,endWord:119},texture,detail,delayed],
            [{word:120,hush:true}]);
    }""")
    assert page.evaluate("!requests.length && !player.mix.voices.size")
    assert page.evaluate("player.cueWords()") == [102, 104, 107, 113, 114, 115, 119]
    page.evaluate("player.narratedThrough(103)")
    page.wait_for_function("!!active(bed.key)")
    assert page.evaluate("requests.length===1")
    page.evaluate("player.narratedThrough(105)")
    # AudioParam values reflect the new placement after a rendering quantum.
    page.wait_for_function("active('soundscape:s2')?.filter.gain.value < -15", timeout=3500)
    assert page.evaluate("""() => {
        window.wall=active("soundscape:s2");
        const base=active(bed.key);
        return wall.filter.gain.value < -15 && wall.destination===.6 && wall.tone===base.tone &&
            wall.motion!==base.motion && wall.motion && base.motion && requests.length===2;
    }""")
    page.evaluate("player.speech(true,'whisper'); player.setSpeechPriority(true)")
    page.wait_for_function("player.mix.background.gain.value<.15")
    page.evaluate("player.speech(false); player.narratedThrough(108)")
    page.wait_for_function("starts.filter(v=>v.key==='soundscape:s3').length>=2")
    assert page.evaluate("""() => {
        const [a,b]=starts.filter(v=>v.key==='soundscape:s3');
        return a.level!==b.level && b.start-a.end>=.99 && b.start-a.end<1.6 &&
            a.route===player.mix.bed && a.kind==="background";
    }""")
    page.evaluate("player.narratedThrough(114)")
    page.wait_for_function("!!window.delayed")
    page.evaluate("player.narratedThrough(116)")
    assert page.evaluate("""delayed.aborted && wall.interrupted && !active("soundscape:s2") &&
        !player.layers.has("soundscape:s4") && wall.end-wall.interrupted.time<.3""")
    page.evaluate("player.narratedThrough(121)")
    page.wait_for_function("!player.layers.size && !player.mix.voices.size")
    assert page.evaluate("player.mix.quiet && !player.cueWords().length")
    page.evaluate("window.count=starts.length")
    page.wait_for_timeout(1450)
    assert page.evaluate("count===starts.length && !Object.keys(sessionStorage).some(k=>k.includes('soundscape'))")
    # A seek across the entire interval must never start a late effect.
    page.evaluate("player.cinematic('start',121)")
    assert page.evaluate("!player.layers.size && count===starts.length")
    page.evaluate("""async () => {
        await player.cinematic("end");
        await display(140,160,[layer("texture","s5",[clip("c")],{word:143,endWord:149,immediate:true})]);
        player.button.click();
    }""")
    page.wait_for_function("player.layers.get('soundscape:s5')?.waiting")
    assert page.evaluate("!active('soundscape:s5')")
    page.wait_for_function("!!active('soundscape:s5')")
    assert page.evaluate("player.ctx.currentTime >= player.pageClock.since+.58")
    page.evaluate("player.setMixLevel('ambientLevel',0)")
    page.wait_for_function("player.mix.ambientTrim.gain.value<.01")
    page.wait_for_function("!player.layers.size && !player.mix.voices.size")
    assert page.evaluate("player.ctx.currentTime >= player.pageClock.since+1.79")


def bounds(page):
    assert page.evaluate("""() => {
        const files=[clip("a")];
        const invalid=[{...bed,key:"soundscape:private/place"}, {...bed,signature:"private place"},
            {...bed,soundscape:"unknown"}, {...bed,key:"door"}, {...bed,word:3,endWord:2},
            {...bed,gain:0}, {...bed,word:"next"},
            {...bed,files:["https://invalid.example/a.mp3"]}, {...bed,files:["/sound-library/generated-1.mp3"]}];
        const many=type=>[1,2,3,4].map(i=>layer(type,type+i,files));
        const layers=player.currentLayers({layers:[...invalid,...many("bed"),...many("texture"),...many("detail")]});
        return [...layers.keys()].join(",")==="soundscape:bed1,soundscape:texture1,soundscape:texture2,"+
            "soundscape:detail1,soundscape:detail2,soundscape:detail3";
    }""")


def authored_cut(page):
    page.evaluate("""async () => {
        player.setMixLevel('ambientLevel',1);
        await player.cinematic('start',161);
        const fetchNow=window.fetch;
        window.missing=0;
        window.fetch=(url,options)=>{
            if (url===clip("f")) {
                missing++;
                return Promise.resolve(new Response("",{status:404}));
            }
            return fetchNow(url,options);
        };
        window.authored="atmosphere:authored";
        const local=layer("bed","f1",[clip("c"),clip("f")],{endWord:165});
        // Simulate an unavailable preferred take by marking its alternative
        // as the most recent recording. It is still an approved fallback.
        player.lastFiles.set(site+"/"+local.key+"/"+local.files.join("|"),[clip("c")]);
        await display(161,180,[local,{key:authored,kind:"background",repeat:"loop",
            atmosphere:true,word:165,gain:.5,files:[clip("a")],switches:[{word:170,files:[]}]}]);
    }""")
    page.wait_for_function("!!active('soundscape:f1')")
    assert page.evaluate("missing===1 && !active(authored)")
    page.evaluate("player.narratedThrough(166)")
    page.wait_for_function("!!active(authored)")
    assert page.evaluate("!player.layers.has('soundscape:f1') && player.cueWords().join(',')==='170'")
    page.evaluate("player.narratedThrough(171)")
    page.wait_for_function("!player.layers.size && !player.mix.voices.size")


def measure_long_buffer(page):
    # Simulate the decoder boundary without checking a second large recording
    # into the repository. The rotation test uses the real browser MP3 decoder.
    assert page.evaluate("""async () => {
        const {ReadingMix}=await import("/sound-library/reading-mix.js?v=19");
        const decode=player.ctx.decodeAudioData;
        const random=Math.random;
        try {
            let seconds=180;
            player.ctx.decodeAudioData=async ()=>player.ctx.createBuffer(1,24000*seconds,24000);
            const signal=new AbortController().signal;
            const load=()=>player.decodeFile(clip("c"),signal,false,true,"texture");
            const clipData=await load();
            seconds=181;
            if (!clipData?.dedicatedLoop || await load()) return false;
            const buffer=clipData.buffer;
            const pcm=buffer.getChannelData(0);
            for(let i=0;i<pcm.length;i++) pcm[i]=i%2===0 ? .045 : -.045;
            Math.random=()=>.25;
            const ctx=new OfflineAudioContext(1,24000*40,24000);
            const mix=new ReadingMix(ctx,.6);
            const voice=mix.start(buffer,"background",0,true,"soundscape:test",.6,null,
                {loop:true,dedicatedLoop:true,soundscape:"texture",floor:.55});
            const rendered=(await ctx.startRendering()).getChannelData(0);
            const levels=[];
            for (let second=3;second<40;second++) {
                let energy=0;
                for (const sample of rendered.subarray(second*24000,(second+1)*24000))
                    energy+=sample*sample;
                levels.push(Math.sqrt(energy/24000));
            }
            return voice.source.buffer===buffer && Math.min(...levels)>0 &&
                Math.max(...levels)/Math.min(...levels)>1.1 && Math.max(...levels)<.1;
        } finally {
            player.ctx.decodeAudioData=decode;
            Math.random=random;
        }
    }""")


if __name__ == "__main__":
    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        try:
            with sync_playwright() as pw:
                browser = pw.chromium.launch(headless=True)
                origin = f"http://127.0.0.1:{server.server_port}"
                errors = []
                long_page = fixture(browser, origin, errors)
                bounds(long_page)
                start_rotation(long_page)
                short_page = fixture(browser, origin, errors)
                transitions(short_page)
                authored_cut(short_page)
                measure_long_buffer(short_page)
                finish_rotation(long_page)
                assert not errors, errors
                browser.close()
        finally:
            server.shutdown()
    print("Approved takes, place continuity, layer bounds, speech, timing, rests and independent soundscapes passed.")
