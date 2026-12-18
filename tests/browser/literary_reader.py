"""Offline page and picture interactions. Run python tests/browser/literary_reader.py."""
from urllib.parse import urlparse
from playwright.sync_api import expect, sync_playwright
from read_aloud import WEB

CSS = "".join(f'<link rel="stylesheet" href="/{s}.css">' for s in
              ["app", "dialogue", "reader", "reading-display", "viewpoint", "literary"])
ART = "/readings/abc/art/"
TALK = """<div class="dialogue-line">
    <span class="dialogue-portrait"><img src="/readings/abc/art/person.svg?turn=0" alt=""></span>
    <div class="dialogue-copy"><span class="dialogue-speaker">Lee</span>
    <p class="dialogue-words" data-voice='{}' data-voiced-length="15">What happened?</p></div></div>"""
PROSE = """<p data-voice>Seven boats were moored beside the jetty.</p>
<p data-voice class="correspondence">Tell me when you can.</p>
<p data-voice>Invoice: 23017</p>""" + TALK + TALK.replace("Lee", "Pat").replace("What happened?", "Nothing.") + \
        "".join(f"<p data-voice>{' '.join(f'line{i}_{j}' for j in range(49+i%5))}</p>" for i in range(13))
HTML = f"""<!doctype html><html data-layout="spread">{CSS}
<script type="module" src="/reader-pages.js"></script>
<script type="module" src="/illustrations.js"></script>
<main class="page-width"><div class="reading-room" data-panel="Read">
<div class="reader-heading"><h1>The crossing</h1></div>
<numa-sound data-turn="1"></numa-sound>
<div class="scene-grid"><aside class="scene-rail">
 <figure class="scene-plate"><a href="{ART}plate.svg?plate=true&turn=0">
 <img src="{ART}plate.svg?plate=true&turn=0" alt="Scene illustration"></a></figure>
 <numa-illustration-size></numa-illustration-size>
 <button class="viewpoint-card"><img width="40" height="46" src="{ART}actor.svg"></button>
</aside>
<div data-paginate data-page-key="abc/2/0" data-chapter-opening="1" class="scene-column">
<article class="scene-text"><div data-passage>{PROSE}</div><div data-page-text tabindex="-1" hidden></div></article>
<nav data-page-controls hidden class="page-controls">
<button data-previous-page class="page-button">Previous</button><span data-page-position></span>
<button data-next-page class="page-button">Next</button><button data-reread class="page-button" hidden>Reread</button></nav>
<div class="scene-decisions"><button>Choose</button></div>
</div></div></div></main>
<dialog class="reader-gallery"><a href="{ART}plate.svg?plate=true&turn=0" data-gallery-photo>
<img alt="First" src="{ART}plate.svg?plate=true&turn=0"><strong>First</strong></a>
<a href="{ART}second.svg?plate=true&turn=1" data-gallery-photo>
<img alt="Second" src="{ART}second.svg?plate=true&turn=1"><strong>Second</strong></a></dialog></html>"""


def check_drop_cap(page):
    prose = ('<p data-voice>Lee waited until the last boat had left the harbour.</p>'
             '<p data-voice>The boatman had promised to come back before dark. '
             'The first lights came on across the water. Nobody had touched the oars.</p>'
             '<p data-voice>The steps were wet.</p>')
    picture = ('<div class="passage-insets" hidden><a data-inset-word="22" data-side="right" '
               f'data-photo="{ART}bank.svg" data-alt="The bank" hidden></a></div>')
    markup = HTML.replace(PROSE, prose).replace("</article>", "</article>" + picture)
    markup = markup.replace('data-layout="spread"', 'data-layout="standard"')
    page.route("**/drop-cap", lambda r: r.fulfill(body=markup, content_type="text/html"))
    page.set_viewport_size({"width": 1280, "height": 855})
    page.goto("http://numa.test/drop-cap")
    text = page.locator("[data-page-text]")
    expect(text.locator(".short-opening")).to_be_visible()
    page.evaluate("""window.opened = [];
        numaPages.bindProse(document.querySelector('[data-paginate]'),
            {invokeMethodAsync:async (...args) => window.opened.push(args.at(-1))},['Lee'])""")
    name = text.get_by_role("button", name="Lee")
    name.press("Enter")
    assert page.evaluate("window.opened") == ["Lee"]
    for spacing in ["standard", "close", "open"]:
        page.evaluate("""s => {
            document.documentElement.dataset.spacing = s;
            document.dispatchEvent(new Event('numa-reading-text-size'));
            return new Promise(resolve => requestAnimationFrame(() => resolve(true)));
        }""", spacing)
        metrics = text.evaluate("""el => {
            const [a,b,c] = el.querySelectorAll('p');
            const line = parseFloat(getComputedStyle(a).lineHeight);
            return {line, first:a.offsetHeight, step:b.offsetTop-a.offsetTop,
                    gap:c.offsetTop-b.offsetTop-b.offsetHeight,
                    face:getComputedStyle(a,'::first-letter').fontFamily};
        }""")
        assert abs(metrics['first'] - metrics['line']) < 1 and abs(metrics['step'] - metrics['line']) < 1, metrics
        assert metrics['gap'] > 5 and "Old English" in metrics['face'], metrics
    page.set_viewport_size({"width": 390, "height": 844})
    expect(text.locator(".short-opening")).to_have_count(0)
    expect(text.locator(".chapter-start")).to_be_visible()
    assert text.locator(".chapter-start").evaluate("a => a.offsetHeight >= parseFloat(getComputedStyle(a).lineHeight)*1.9")


def check_insets(page, original, read):
    # Word indices refer to spoken prose only, including the split dialogue above.
    anchors = {original.index("line4_8"): "left", original.index("line10_8"): "right",
               len(original) - 1: "center"}
    metadata = '<div class="passage-insets" hidden>' + "".join(
        f'<a data-inset-word="{word}" data-side="{"left" if side == "center" else side}" data-photo="{ART}bank-{side}.svg?turn=1" '
        f'data-alt="{side.title()} bank" aria-haspopup="dialog" hidden></a>'
        for word, side in anchors.items()) + "</div>"
    markup = HTML.replace("abc/2/0", "abc/3/0").replace("</article>", "</article>" + metadata)
    requested = set()

    def landscape(route):
        requested.add(urlparse(route.request.url).path)
        route.fulfill(content_type="image/svg+xml", body=(
            '<svg xmlns="http://www.w3.org/2000/svg" width="600" height="400">'
            '<rect width="600" height="400" fill="steelblue"/></svg>'))

    page.route("**/insets", lambda r: r.fulfill(body=markup, content_type="text/html"))
    page.route("**/bank-*.svg*", landscape)
    page.set_viewport_size({"width": 1500, "height": 800})
    page.goto("http://numa.test/insets")
    root = page.locator("[data-paginate]")
    text = root.locator("[data-page-text]")
    pager = root.locator("[data-page-controls]")
    expect(text.locator(".book-leaf")).to_have_count(2)
    expect(root.locator(".passage-insets")).to_be_hidden()
    assert not requested, "Measuring later leaves must not fetch their pictures"

    def check_photo(word, side):
        link = text.locator(f'a.passage-inset[data-inset-word="{word}"][data-side="{side}"]')
        expect(link).to_be_visible()
        expect(link).to_have_css("float", "none" if side == "center" else side)
        expect(link.locator("img")).to_have_attribute("alt", f"{side.title()} bank")
        # A paragraph box spans the column even when all its text is below the picture.
        # Check actual line fragments beside it, and the anchor in this leaf's text.
        info = link.evaluate(r"""async a => {
            const image = a.querySelector('img');
            await image.decode();
            const photo = image.getBoundingClientRect();
            const leaf = a.closest('.book-leaf, [data-page-text]');
            const column = leaf.getBoundingClientRect();
            if (a.dataset.side === 'center') {
                const last = a.previousElementSibling;
                return {below:!a.nextElementSibling && last.getBoundingClientRect().bottom <= photo.top,
                    offset:(photo.left + photo.right - column.left - column.right) / 2,
                    closingWords:last.textContent.trim().split(/\s+/).length};
            }
            const block = a.nextElementSibling;
            const range = document.createRange();
            range.selectNodeContents(block);
            const beside = [...range.getClientRects()].some(r =>
                r.width > 0 && r.top < photo.bottom && r.bottom > photo.top &&
                (a.dataset.side === 'left' ? r.left >= photo.right : r.right <= photo.left));
            const start = Number(a.dataset.insetWord);
            const words = [...leaf.querySelectorAll('p[data-word-start]')].find(p => {
                const index = start - Number(p.dataset.wordStart);
                return index >= 0 && index < p.textContent.trim().split(/\s+/).length;
            });
            return {word:words?.textContent.trim().split(/\s+/)[start - Number(words.dataset.wordStart)], beside,
                width:photo.width, height:photo.height, column:column.width, em:parseFloat(getComputedStyle(a).fontSize)};
        }""")
        if side == "center":
            assert info["below"] and abs(info["offset"]) < 1 and info["closingWords"] > 1, info
            return link
        assert info.get("word") == original[word] and info["beside"], info
        assert abs(info["width"] - 1.5 * info["height"]) <= 1, info
        target = min(280, max(152, page.viewport_size["height"] * .26))
        allowed = max(.48 * info["column"], info["column"] - 13 * info["em"])
        assert abs(info["width"] - min(1.5 * target, allowed)) <= 1, info
        return link

    def walk(first_visit):
        seen, photos = [], []
        top = pager.evaluate("e => e.getBoundingClientRect().top + scrollY")
        while True:
            start = int(root.get_attribute("data-sound-start"))
            end = int(root.get_attribute("data-sound-end"))
            assert start == len(seen) and end > start
            seen.extend(text.evaluate(read))
            assert end == len(seen)
            here = [word for word in anchors if start <= word < end]
            expect(text.locator("a.passage-inset")).to_have_count(len(here))
            for word in here:
                side = anchors[word]
                link = check_photo(word, side)
                photos.append(word)
                link.click()
                viewer = page.locator(".art-viewer")
                expect(viewer.locator("img")).to_have_attribute("alt", f"{side.title()} bank")
                viewer.get_by_role("button", name="Zoom in").click()
                expect(viewer.get_by_role("button", name="Fit to screen")).to_be_visible()
                page.keyboard.press("Escape")
                expect(viewer).to_have_count(0)
                assert int(root.get_attribute("data-sound-start")) == start
            if first_visit:
                assert requested == {f"{ART}bank-{anchors[word]}.svg" for word in photos}
            assert abs(top - pager.evaluate("e => e.getBoundingClientRect().top + scrollY")) <= 1
            assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
            if root.locator("[data-next-page]").is_hidden():
                break
            root.locator("[data-next-page]").click()
        assert seen == original and photos == list(anchors)
        root.locator("[data-reread]").click()

    walk(first_visit=True)
    # A single desktop column has room for the full illustration. On a phone the
    # same anchor must still appear beside the correct words at the reduced size.
    page.evaluate("delete document.documentElement.dataset.layout; dispatchEvent(new Event('resize'))")
    expect(text.locator(".book-leaf")).to_have_count(0)
    word = next(iter(anchors))
    assert root.evaluate("(r, w) => numaPages.seekForSpeech(r, w)", word)
    check_photo(word, anchors[word])
    page.evaluate("window.resized = false; document.addEventListener('numa-reader-page', () => window.resized = true, {once:true})")
    page.set_viewport_size({"width": 390, "height": 740})
    page.wait_for_function("window.resized && document.querySelector('[data-page-text]').clientWidth <= 390")
    # Keep the word explicitly sought, even if an earlier word at the start of
    # the desktop page no longer fits on the same phone screen.
    assert int(root.get_attribute("data-sound-start")) <= word < int(root.get_attribute("data-sound-end"))
    check_photo(word, anchors[word])
    assert root.evaluate("r => numaPages.seekForSpeech(r, 0)")
    walk(first_visit=False)


def check_position(page, original):
    word = original.index("line7_24")
    markup = HTML.replace("abc/2/0", "position/2/1").replace("line7_24", "Theodore").replace(
        "<main ", '<script src="/reader-theme.js" data-themes="day night"></script>'
                  '<style>html[data-theme=night] .scene-text p {letter-spacing:.08em}</style><main ')
    page.route("**/position", lambda route: route.fulfill(body=markup, content_type="text/html"))
    page.set_viewport_size({"width": 1366, "height": 855})
    page.goto("http://numa.test/position")
    root = page.locator("[data-paginate]")
    text = page.locator("[data-page-text]")
    name = text.get_by_role("button", name="Theodore")
    expect(text).to_be_visible()
    page.evaluate("""() => {
        window.calls = [];
        window.bind = () => numaPages.bindProse(document.querySelector('[data-paginate]'),
            {invokeMethodAsync:async (...args) => window.calls.push(args)}, ['Theodore']);
        window.bind();
        window.reflows = 0;
        document.addEventListener('numa-reader-page', () => window.reflows++);
    }""")
    assert root.evaluate("(e,w)=>numaPages.seekForSpeech(e,w)", word)
    name.focus()
    page.evaluate("window.reflows = 0; numaTheme.apply('night',false)")
    page.wait_for_function("window.reflows > 0")
    expect(name).to_be_focused()
    # A modal retains focus and the mounted opener until closed. A narrower
    # layout must keep its word, even if the old first word is on another page.
    page.evaluate("document.querySelector('.reader-gallery').showModal()")
    page.set_viewport_size({"width": 390, "height": 844})
    expect(page.locator("dialog[open]")).to_be_visible()
    page.keyboard.press("Escape")
    expect(text.locator(".book-leaf")).to_have_count(0)
    expect(name).to_be_focused()
    assert int(root.get_attribute("data-sound-start")) <= word < int(root.get_attribute("data-sound-end"))
    # Map hides the reader without unmounting it. A bookmark changes the
    # revision in place, keeping the visible part and local position.
    page.evaluate("""() => {
        document.querySelector('.scene-grid').hidden = true;
        document.querySelector('.reading-room').dataset.panel = 'Map';
    }""")
    expect(text).to_be_hidden()
    page.keyboard.press("ArrowRight")
    page.set_viewport_size({"width": 2560, "height": 1600})
    page.evaluate("""() => {
        document.querySelector('.scene-grid').hidden = false;
        document.querySelector('.reading-room').dataset.panel = 'Read';
        document.querySelector('[data-paginate]').dataset.pageKey = 'position/3/1';
    }""")
    expect(text.locator(".book-leaf").first).to_be_visible()
    expect(name).to_be_visible()
    assert page.evaluate("numaPages.restore('position',3)") == "1"
    assert page.evaluate("localStorage.getItem('numa.page.position')") == f"position/3/1|{word}"
    # Remount the authorized segment, simulating reconnect.
    page.evaluate("""() => {
        const old = document.querySelector('[data-paginate]');
        const replacement = old.cloneNode(true);
        replacement.querySelector('.page-measure').remove();
        replacement.querySelector('[data-page-text]').replaceChildren();
        old.replaceWith(replacement);
        window.bind();
    }""")
    expect(name).to_be_visible()
    page.set_viewport_size({"width": 390, "height": 844})
    expect(text.locator(".book-leaf")).to_have_count(0)
    expect(name).to_be_visible()
    assert page.evaluate("window.calls") == []
    assert page.evaluate("numaPages.restore('position',4)") is None
    # A role or revision may change before the mutation observer runs. Even on
    # the last screen, an old spoken proposal must never reach the bridge.
    assert root.evaluate("(e,w)=>numaPages.seekForSpeech(e,w)", len(original) - 1)
    expect(root.locator("[data-reread]")).to_be_visible()
    assert not root.evaluate("""e=>{
        e.dataset.pageKey = 'position/4/0';
        return numaPages.confirmSpoken(e,'position/3/1',0,'Choose');
    }""")
    assert not root.evaluate("""e=>{
        e.remove();
        return numaPages.confirmSpoken(e,'position/4/0',0,'Choose');
    }""")
    assert page.evaluate("window.calls") == []


def main():
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 1500, "height": 800})
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.set_default_timeout(5000)

        def reply(route):
            path = urlparse(route.request.url).path
            if path == "/":
                return route.fulfill(body=HTML, content_type="text/html")
            if path.startswith(ART):
                return route.fulfill(path=WEB.parents[2] / "images/corporate/numa-symbol.svg")
            return route.fulfill(path=WEB / path[1:])

        page.route("**/*", reply)
        page.goto("http://numa.test/")
        text = page.locator("[data-page-text]")
        expect(text.locator(".book-leaf")).to_have_count(2)
        expect(text.locator(".chapter-start")).to_have_count(1)
        expect(text.locator(".document-line")).to_be_visible()
        expect(text.locator(".correspondence")).to_have_css("font-style", "italic")
        assert text.locator(".chapter-start").evaluate(
            "p=>parseFloat(getComputedStyle(p,'::first-letter').fontSize)>2*parseFloat(getComputedStyle(p).fontSize)")
        assert text.locator(".book-leaf").first.locator(".dialogue-line").count() == 2
        page.evaluate("numaPages.bindProse(document.querySelector('[data-paginate]'),{},['boats'])")
        expect(text.locator("button.prose-link")).to_have_text("boats")
        page.wait_for_function("numaIllustrations.seen('abc',true).items.length===2")
        assert {rec["kind"] for rec in page.evaluate("numaIllustrations.seen('abc',true).items")} == {"actor", "speaker"}
        assert page.evaluate("numaIllustrations.seen('abc').items[0].kind") == "scene"
        page.evaluate("""localStorage.setItem('numa.pictures.long',JSON.stringify(
            Array.from({length:500},(_,turn)=>({turn,kind:'scene',word:0}))))""")
        batch = page.evaluate("numaIllustrations.seen('long',false,18)")
        assert batch["more"] and len(batch["items"]) == 18 and batch["items"][0]["turn"] == 481
        assert "svg" not in page.evaluate("localStorage.getItem('numa.pictures.abc')")

        # Reconstruct the spoken text in reading order. Both leaves must map to
        # exactly the words and positions produced by the single-page source.
        read = "root=>Array.from(root.querySelectorAll('p[data-voice]'), p=>p.textContent).join(' ').split(/\\s+/).filter(Boolean)"
        original = page.locator("[data-passage]").evaluate(read)
        seen = []
        pager = page.locator("[data-page-controls]")
        y = pager.bounding_box()["y"]
        while True:
            assert abs(y - pager.bounding_box()["y"]) <= 1
            seen.extend(text.evaluate(read))
            if page.locator("[data-next-page]").is_hidden():
                break
            assert page.locator(".scene-decisions").is_hidden()
            page.locator("[data-next-page]").click()
        assert seen == original
        assert page.locator(".scene-decisions").is_visible()
        page.locator("[data-reread]").click()
        expect(text.locator(".chapter-start")).to_have_count(1)
        width = page.get_by_role("separator", name="Illustration width")
        width.focus()
        page.keyboard.press("ArrowRight")
        size = width.get_attribute("aria-valuenow")
        assert page.evaluate("localStorage.getItem('numa.illustration.width')") == size
        page.reload()
        expect(width).to_have_attribute("aria-valuenow", size)
        expect(text.locator(".book-leaf")).to_have_count(2)
        page.locator(".scene-plate a").click()
        viewer = page.locator(".art-viewer")
        expect(viewer).to_be_visible()
        canvas = viewer.locator(".art-canvas")
        canvas.hover()
        page.mouse.wheel(0, -400)
        expect(page.get_by_role("button", name="Fit to screen")).to_be_visible()
        photo = canvas.locator("img")
        before = photo.evaluate("e=>e.style.transform")
        page.mouse.down()
        page.mouse.move(750, 466, steps=4)
        page.mouse.up()
        assert photo.evaluate("e=>e.style.transform") != before
        page.keyboard.press("Escape")
        expect(viewer).to_have_count(0)
        page.evaluate("document.querySelector('.reader-gallery').showModal()")
        page.locator("[data-gallery-photo]").first.click()
        page.get_by_role("button", name="Next illustration").click()
        expect(viewer.locator("img")).to_have_attribute("alt", "Second")
        page.get_by_role("button", name="Close illustration").click()
        page.keyboard.press("Escape")
        page.set_viewport_size({"width":390, "height":740})
        expect(text.locator(".book-leaf")).to_have_count(0)
        expect(width).to_be_hidden()
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        check_insets(page, original, read)
        check_position(page, original)
        check_drop_cap(page)
        assert not errors, errors
        browser.close()
        print("Passed two-page text, inline photos, gallery, zoom, focus, resume, reconnect and stale confirmations.")


if __name__ == "__main__":
    main()
