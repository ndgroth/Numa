"""Decode and render each bundled atmosphere across its real native loop boundary."""
from playwright.sync_api import sync_playwright
from reading_sound import ASSETS

RENDER = """async names => {
    const {ReadingMix} = await import('/sound-library/reading-mix.js?v=16');
    const rate=24000, seam=5*rate;
    const rows=[];
    // Render just the join of a 15 minute bed. Its decoded mono data alone
    // exceeds the normal cache, so the mix must not allocate a second copy.
    const longCtx=new OfflineAudioContext(1,rate*6,rate);
    const bed=longCtx.createBuffer(1,rate*900,rate);
    bed.getChannelData(0).fill(.25);
    bed.getChannelData(0).fill(-.25,bed.length-rate*4);
    const voice=new ReadingMix(longCtx,1).start(bed,"background",0,false,"room",1,null,
        {loop:true,offset:895,dedicatedLoop:true});
    if (voice.source.buffer!==bed || !voice.source.loop) throw Error("Full-length loop copied or disabled");
    const rendered=(await longCtx.startRendering()).getChannelData(0);
    if (Math.abs(rendered[seam]-rendered[seam-1])>.001 || rendered[seam]<.001)
        throw Error("Discontinuous long loop");
    for (const name of names) {
        const ctx=new OfflineAudioContext(2,rate*6,rate);
        const response=await fetch('/sound-library/'+name).catch(e=>{throw Error(name+' '+e);});
        const buffer=await ctx.decodeAudioData(await response.arrayBuffer());
        const mix=new ReadingMix(ctx,1);
        // Start five seconds from the end. No successor is supplied.
        const voice=mix.start(buffer,"background",0,false,"test",1,null,
            {loop:true,offset:buffer.duration-5});
        const data=(await ctx.startRendering()).getChannelData(0);
        const rms=(i,len)=>Math.sqrt(data.subarray(i,i+len).reduce((sum,x)=>sum+x*x,0)/len);
        const before=rms(seam-6000,6000), after=rms(seam,6000);
        let edge=0, peak=0;
        for(let i=seam-2400;i<seam+2400;i++){
            peak=Math.max(peak,Math.abs(data[i]));
            if (i!==seam) edge=Math.max(edge,Math.abs(data[i]-data[i-1]));
        }
        const jump=Math.abs(data[seam]-data[seam-1]);
        rows.push({name,seconds:buffer.duration,loop:voice.source.loop,peak,before,after,
            step:jump/Math.max(1e-8,edge),db:20*Math.log10(after/before)});
    }
    return rows;
}"""


def main():
    files = sorted(p.name for p in ASSETS.glob("atmo*-*.mp3"))
    assert len(files) >= 40
    with sync_playwright() as pw:
        browser = pw.chromium.launch(headless=True)
        page = browser.new_page()
        page.route("http://numa.test/",lambda r:r.fulfill(body="<!doctype html>",content_type="text/html"))
        page.route("**/reading-mix.js?*",lambda r:r.fulfill(path=ASSETS/"reading-mix.js",content_type="text/javascript"))
        sources = {f"http://numa.test/sound-library/{name}": ASSETS/name for name in files}
        page.route("**/*.mp3",lambda r:r.fulfill(path=sources[r.request.url],content_type="audio/mpeg"))
        page.goto("http://numa.test/")
        rows = page.evaluate(RENDER, files)
        browser.close()
    for row in rows:
        assert row["loop"] and 60 <= row["seconds"] <= 180, row
        assert row["peak"] < 1 and min(row["before"], row["after"]) > .00001, row
        assert row["step"] <= 1.1 and abs(row["db"]) < 6, row
    print(f"Passed {len(rows)} decoded atmospheres. Largest 250 ms RMS change across a join "
          f"{max(abs(row['db']) for row in rows):.2f} dB. Largest normalized splice step "
          f"{max(row['step'] for row in rows):.3f} of the nearby peak step.")


if __name__ == "__main__":
    main()
