"""Exercise the map's arrival boundary and Leaflet tooltips offline."""
from pathlib import Path

from playwright.sync_api import expect, sync_playwright


ASSETS = Path(__file__).resolve().parents[2] / "src/Numa.Web/wwwroot"


def check_tooltips(page):
    # Load the actual module and bundled Leaflet assets. No external tile requests.
    def offline(route):
        path = route.request.url.removeprefix("https://numa.test/")
        if not path:
            route.fulfill(content_type="text/html", body="""<!doctype html>
                <div class="reading-room" data-panel="Map" style="overflow-wrap:anywhere">
                    <section class="geography"><div class="geography-canvas"></div></section>
                </div>""")
        elif path in ("reader-geography.js", "vendor/leaflet/leaflet.js", "vendor/leaflet/leaflet.css"):
            route.fulfill(path=ASSETS / path, content_type="text/css" if path.endswith(".css") else "text/javascript")
        else:
            route.abort()

    page.route("**/*", offline)
    page.goto("https://numa.test/")
    for sheet in ("numa.css", "app.css", "reader.css", "reader-map.css", "reader-tools.css"):
        page.add_style_tag(path=ASSETS / sheet)
    canvas = page.locator(".geography-canvas")
    for width in (320, 390, 1280):
        page.set_viewport_size({"width": width, "height": 680})
        canvas.evaluate("""async el => {
            const {mount} = await import('/reader-geography.js');
            const place = (id,name,longitude) => ({id,name,kind:'landmark',availability:'available',
                point:{latitude:0,longitude}});
            await mount(el, {
                places:[place('west','East Head granite posts',-1), place('center','Central station',0),
                    place('east','DestinationWithNoBreaksInThisLongPlaceName',1)],
                unknownPoints:[{latitude:-0.4,longitude:0.5}],
                readers:Array.from({length:4}, (_,i) => ({placeId:'center', character:'Wendy Middleford',
                    username:'Wendy'+i, isYou:i===0}))
            }, {invokeMethodAsync:async()=>{}});
        }""")
        markers = canvas.locator(".geography-marker")
        expect(markers).to_have_count(8)
        for marker in markers.all():
            marker.hover()
            tip = canvas.get_by_role("tooltip").last
            expect(tip).to_be_visible()
            assert tip.evaluate("""el => {
                const frame = el.closest('.geography-canvas').getBoundingClientRect();
                const box = el.getBoundingClientRect();
                // Measure text only. Leaflet's pointer extends beyond the tooltip box.
                const range = document.createRange();
                range.selectNodeContents(el);
                const text = range.getBoundingClientRect();
                return box.width >= 50 && box.height < 130 && text.left >= box.left && text.right <= box.right &&
                    box.left >= frame.left && box.top >= frame.top &&
                    box.right <= frame.right && box.bottom <= frame.bottom;
            }"""), (width, marker.get_attribute("aria-label"), tip.bounding_box())
            page.mouse.move(0, 0)
        west = canvas.locator('[aria-label^="East Head"]')
        west.focus()
        tip = canvas.get_by_role("tooltip").last
        expect(tip).to_contain_text("East Head granite posts")
        assert tip.bounding_box()["height"] < (75 if width < 500 else 40)
        canvas.evaluate("async el => (await import('/reader-geography.js')).unmount(el)")

def check_witnesses(page):
    canvas = page.locator(".geography-canvas")
    for width, scale in ((320, 100), (390, 200), (1280, 100)):
        page.set_viewport_size({"width": width, "height": 720})
        page.evaluate("size => document.documentElement.style.fontSize = size+'%'", scale)
        canvas.evaluate("""async el => {
            const {mount,select} = await import('/reader-geography.js');
            const place = (id,name,longitude) => ({id,name,kind:'landmark',availability:id==='port'?'here':'available',
                point:{latitude:0,longitude}});
            window.mapChecks=[];
            await mount(el, {
                places:[place('port','Landing',0),place('hill','Beacon',0.001)],
                here:'port', peopleHere:['Ada'], lastSeen:[{placeId:'hill',character:'Ben',chapter:2}],
                connections:[{from:'port',to:'hill',mode:'walk',metres:230,minutes:3,path:[]}],
                journeys:[{actionId:'go',placeId:'hill',label:'Climb',mode:'walk',minutes:5,metres:260,path:[]}],
                readers:[{placeId:'port',character:'Kit',isYou:true}]
            }, {invokeMethodAsync:async(method,id)=>window.mapChecks.push([method,id])},true,false);
            select(el,'port',null);
        }""")
        expect(canvas.locator("path.geography-reference")).to_have_attribute("stroke-dasharray", "7 7")
        expect(canvas.locator(".leaflet-tile")).to_have_count(0)
        here = canvas.locator(".geography-character-here")
        past = canvas.locator(".geography-character-seen")
        expect(here).to_have_accessible_name("Ada / Present")
        expect(past).to_have_accessible_name("Ben / Last seen · Chapter 2")
        past.focus()
        past.press("Enter")
        here.tap()
        calls = page.evaluate("window.mapChecks.filter(([method])=>method!=='SetTilesAvailable')")
        assert calls == [["InspectMarker", "hill"], ["InspectMarker", "port"]], calls
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        canvas.evaluate("async el => (await import('/reader-geography.js')).unmount(el)")


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(has_touch=True)
        page.set_content("""<!doctype html>
            <div class="reading-room" data-panel="Map">
                <button class="reader-tab" data-observe="read">Read</button>
                <button class="reader-tab" data-observe="map">Map</button>
                <div data-paginate hidden><p data-arrival>Arrival</p></div>
                <p class="desk-note map-before-arrival" role="status">Keep reading to explore the map.</p>
                <section class="geography"><button>Travel</button></section>
                <details class="geography-visit-history" open><summary>Places</summary></details>
                <section class="reader-map">The landing</section>
            </div>""")
        for sheet in ("reader-map.css", "reader-tools.css"):
            page.add_style_tag(path=ASSETS / sheet)
        passage = page.locator("[data-paginate]")

        def check_map(available):
            expect(page.locator('[data-observe="read"]')).to_be_visible()
            expect(page.locator(".map-before-arrival")).to_be_visible(visible=not available)
            for selector in ('[data-observe="map"]', ".geography", ".geography-visit-history", ".reader-map"):
                expect(page.locator(selector)).to_be_visible(visible=available)

        check_map(False)  # Initial layout has not measured the arrival yet.
        passage.evaluate("p => { p.dataset.soundEnd = '10'; p.dataset.beforeArrival = ''; }")
        check_map(False)
        passage.evaluate("p => delete p.dataset.beforeArrival")
        check_map(True)
        passage.evaluate("p => p.dataset.beforeArrival = ''")
        check_map(False)  # Resizing the page can put the arrival below the fold again.
        passage.evaluate("p => { p.replaceChildren(); delete p.dataset.beforeArrival; delete p.dataset.soundEnd; }")
        check_map(True)  # A scene without a transition needs no wait state.
        passage.evaluate("p => p.dataset.mapAfter = '8'")
        check_map(False)
        passage.evaluate("p => {p.dataset.soundEnd = '4';p.dataset.beforeMap='';}")
        check_map(False)
        passage.evaluate("p => {p.dataset.soundEnd = '9';delete p.dataset.beforeMap;}")
        check_map(True)
        check_tooltips(page)
        check_witnesses(page)
        browser.close()
    print("Passed map arrival and evidence boundaries, tooltips, reference paths and character inspection at narrow widths and 200% root text.")


if __name__ == "__main__":
    main()
