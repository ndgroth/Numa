"""Run with python tests/browser/reading_image.py and Playwright Chromium installed."""
from pathlib import Path
from playwright.sync_api import sync_playwright

ASSETS = Path(__file__).resolve().parents[2] / "src/Numa.Web/wwwroot"
PAGE = """<!doctype html><numa-reader-image hidden></numa-reader-image><img alt="Plate">
<script type="module" src="/reader-image.js"></script>"""


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page()
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.route("**/*", lambda route: route.abort())
        page.route("**/reader", lambda r: r.fulfill(body=PAGE, content_type="text/html"))
        page.route("**/reader-image.js", lambda r: r.fulfill(path=ASSETS / "reader-image.js"))
        page.goto("http://127.0.0.1/reader")
        page.evaluate("""icon => {
            const loader = document.querySelector("numa-reader-image");
            const image = document.querySelector("img");
            const original = window.fetch;
            const empty = () => new Response(null, {status:204});
            window.events = [];
            window.unexpected = [];
            window.fetch = async (target, options) => {
                if (String(target).startsWith("blob:")) return original(target, options);
                const path = new URL(target, location.origin).pathname;
                switch (path) {
                    case "/pending": return new Response(null, {status:202, headers:{Location:"/empty"}});
                    case "/empty": return empty();
                    case "/authored": return new Response(null, {status:204, headers:{"X-Numa-Image":"authored"}});
                    case "/blocked": return new Response(null, {status:403});
                    case "/network": throw Error("offline");
                    case "/missing": return Response.json({url:""});
                    case "/external": return Response.json({url:"https://invalid.example/photo"});
                    case "/bad": return Response.json({url:"/corrupt"});
                    case "/corrupt": return new Response("broken", {headers:{"Content-Type":"image/jpeg"}});
                    case "/download": return Response.json({url:"/blocked"});
                    case "/blank": return Response.json({url:"/no-bytes"});
                    case "/no-bytes": return new Response("");
                    case "/late": await new Promise(resolve => window.resume = resolve); return empty();
                    case "/good": return Response.json({url:"/asset"});
                    case "/asset": return new Response(icon, {headers:{"Content-Type":"image/svg+xml"}});
                    default: unexpected.push(path); throw Error("unexpected request");
                }
            };
            const receiver = { async invokeMethodAsync(name, reading, turn, url, pending, request, authored) {
                events.push({name, reading, turn, url, pending, request, authored});
                if (url) {
                    image.src = loader.dataset.url = url;
                    await image.decode();
                    if (turn === 9) await new Promise(resolve => window.ack = resolve);
                } else if (authored) {
                    image.removeAttribute("src");
                    delete loader.dataset.url;
                }
                return true;
            }};
            window.show = (path, turn) => loader.start(path, receiver, "reader", turn, 100 + turn);
            window.visible = () => image.complete && image.naturalWidth > 0 && image.src === loader.dataset.url;
            window.available = url => original(url).then(r => r.ok, () => false);
        }""", (ASSETS.parents[2] / "images/corporate/numa-symbol.svg").read_text(encoding="utf-8"))
        page.evaluate("show('/good', 1)")
        initial = page.evaluate("events[0].url")
        assert initial.startswith("blob:") and page.evaluate("visible()")
        page.evaluate("window.events.length = 0")
        page.evaluate("show('/pending', 2)")
        assert page.evaluate("events.map(e => e.pending)") == [True, False]
        for path in ["empty", "blocked", "network", "missing", "external", "bad", "download", "blank"]:
            page.evaluate("path => show('/' + path, 3)", path)
        assert page.evaluate("events.length === 10 && events.every(e => !e.url && !e.authored && e.request === e.turn + 100)")
        assert page.evaluate("url => visible() && available(url)", initial)
        # A late response cannot clear a newer turn's image or progress.
        page.evaluate("window.delayed = show('/late', 4); void 0")
        page.evaluate("show('/good', 5)")
        page.evaluate("resume(); delayed")
        assert page.evaluate("events.length === 11 && events.at(-1).turn === 5 && visible()")
        assert not page.evaluate("available", initial)
        # A Blazor acknowledgment can arrive after the next image has rendered.
        page.evaluate("window.delayed = show('/good', 9); void 0")
        page.wait_for_function("!!window.ack")
        page.evaluate("show('/good', 10)")
        page.evaluate("ack(); delayed")
        current = page.evaluate("events.at(-1).url")
        assert page.evaluate("url => visible() && available(url)", current)
        page.evaluate("show('/authored', 11)")
        assert page.evaluate("events.at(-1).authored && !document.querySelector('img').hasAttribute('src')")
        assert not page.evaluate("available", current)
        page.evaluate("show('/good', 12)")
        page.evaluate("document.querySelector('numa-reader-image').remove()")
        assert not page.evaluate("available(events.at(-1).url)")
        assert not errors and not page.evaluate("unexpected"), errors
        browser.close()
        print("Reader image failures, authored changes, stale events and URL cleanup passed.")


if __name__ == "__main__":
    main()
