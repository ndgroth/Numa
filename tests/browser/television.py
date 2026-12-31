"""Pass --offline for TV input checks, or a disposable loopback origin for the full reading checks."""
import re
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from disposable_readers import DisposableReaders
from first_reader import LAPTOP, PHONE, expect_centred, fits, register_reader
from profile_layout import check_startup_brand
from read_together import click, confirm_shared_reading, start_shared_reading
from reading_tools import confirm_reading


def check_sign_in_keys(page):
    expect(page.locator("html")).to_have_attribute("data-tv", "")
    press = page.keyboard.press
    press("ArrowDown")
    email = page.locator("[type=email]")
    expect(email).to_be_focused()
    page.keyboard.type("abc")
    press("ArrowLeft")
    press("Backspace")
    expect(email).to_have_value("ac")
    press("ArrowDown")
    expect(page.locator("[type=password]")).to_be_focused()
    press("ArrowDown")
    expect(page.locator("form button")).to_be_focused()


def check_tv_scale(page):
    """Keep more text on the screen without shrinking focus targets or overriding Aa."""
    page.goto("http://numa.test/scale?tv=1")
    for width, height, minimum, maximum in [(1280, 720, 20, 22), (1920, 1080, 28, 30), (3840, 2160, 40, 43)]:
        page.set_viewport_size({"width": width, "height": height})
        sizes = page.evaluate("""() => {
            const font = selector => parseFloat(getComputedStyle(document.querySelector(selector)).fontSize);
            const rect = selector => document.querySelector(selector).getBoundingClientRect();
            return {story: font('.scene-text p'), choice: font('.choice'), target: rect('.choice').height,
                title: font('.home-feature h1'), banner: rect('.home-feature').height,
                cover: rect('.home-cover').width, nav: font('.destination')};
        }""")
        assert minimum <= sizes["story"] <= maximum, (width, sizes)
        assert 17 <= sizes["choice"] < sizes["story"] and sizes["target"] >= 44, (width, sizes)
        assert sizes["nav"] >= 14 and sizes["banner"] <= height * .43, (width, sizes)
        assert sizes["title"] <= width * .04 and sizes["cover"] <= width * .13, (width, sizes)
        page.locator("[data-text-size-step='1']").click()
        enlarged = page.locator(".scene-text p").evaluate("p => parseFloat(getComputedStyle(p).fontSize)")
        assert abs(enlarged - sizes["story"] * 1.1) < .01, (width, sizes)
        page.locator("[data-text-size-step='-1']").click()
    prompt = page.locator(".feature-sound")
    assert prompt.evaluate("b => getComputedStyle(b,'::before').content.includes(b.dataset.audioPrompt)")
    page.locator("[data-tv-toggle]").click()
    expect(page.locator("html")).not_to_have_attribute("data-tv", "")
    assert prompt.evaluate("b => getComputedStyle(b,'::before').content") == "none"
    assert page.locator("html").evaluate("el => getComputedStyle(el).fontSize") == "16px"


def check_splash_colors(page):
    black = "rgb(0, 0, 0)"
    white = "rgb(255, 255, 255)"
    paper = "rgb(247, 246, 242)"

    def check_panel(panel, background):
        expect(panel).to_be_visible()
        expect(panel).to_have_css("background-color", background)
        expect(panel).to_have_css("color", white)
        check_startup_brand(panel, splash=True)
        expect(panel.locator("progress")).to_have_css("background-color", "rgb(255, 67, 81)")
        expect(panel.locator("[data-reload]")).to_have_css("color", black)
        expect(panel.locator("[data-reload]")).to_have_css("background-color", white)

    for mode, viewport in [("", LAPTOP), ("?tv=1", {"width": 1920, "height": 1080})]:
        page.set_viewport_size(viewport)
        page.goto("http://numa.test/splash" + mode)
        expect(page.locator("body")).to_have_css("background-color", black)
        splash = page.locator("#startup-splash")
        check_panel(splash, black)
        splash.evaluate("el => el.remove()")
        expect(page.locator("body")).to_have_css("background-color", paper)
        current = page.locator("#components-reconnect-modal")
        for state, underlying in [("show", white), ("retrying", black), ("failed", white), ("rejected", paper)]:
            page.locator("html").evaluate("(el, colour) => el.style.background = colour", underlying)
            current.evaluate("(el, state) => el.className = 'splash components-reconnect-' + state", state)
            check_panel(current, "rgba(0, 0, 0, 0.76)")
            expect(current.locator("[data-message]")).to_have_css("color", white)
            expect(current.locator("[data-detail]")).to_have_css("color", "rgb(230, 230, 230)")
        current.evaluate("el => el.className = 'splash components-reconnect-hide'")
        expect(current).to_be_hidden()


def check_tv_inputs(browser):
    """Use the real pager, menu and preference scripts without touching a library."""
    from literary_reader import ART, HTML, WEB
    scripts = """<link rel="stylesheet" href="/navigation.css">
        <script src="/reader-text-size.js"></script>
        <script type="module" src="/navigation.js"></script>"""
    menu = """<header class="masthead"><div class="book-tools">
        <button data-book-menu popovertarget="book-menu">Menu</button></div>
        <div id="book-menu" popover class="tool-panel">
        <div class="mode-heading"><button class="tool-close" popovertarget="book-menu"
            popovertargetaction="hide">Close</button></div>
        <button class="reader-tab selected">Read</button></div></header>"""
    reader = HTML.replace("<main ", scripts + '<link rel="stylesheet" href="/reader-tools.css">' + menu + "<main ")
    scale = """<!doctype html><link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css"><link rel="stylesheet" href="/reader.css">
        <link rel="stylesheet" href="/bookshelf.css"><link rel="stylesheet" href="/solo.css">""" + scripts + """
        <button class="destination">Library</button>
        <div class="home-feature"><h1>The crossing</h1>
        <button class="feature-sound" data-audio-prompt="Press an arrow for sound">Sound</button></div>
        <div class="home-covers"><button class="home-cover">First</button><button class="home-cover">Second</button></div>
        <div class="reading-room"><div class="scene-text"><p>The boat approaches.</p></div>
        <div class="scene-decisions"><div class="choice-list"><button class="choice">Wait</button></div></div></div>
        <button data-text-size-step="1">Larger</button><button data-text-size-step="-1">Smaller</button>
        <button data-tv-toggle>TV mode</button>"""
    account = scripts + """<link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css">
        <main class="account-page"><a href="/" data-remote-back>Home</a>
        <form class="account-form"><input type="hidden"><label>Email<input type="email"></label>
        <label>Password<input type="password"></label><button>Sign in</button></form>
        <button data-tv-toggle>TV mode</button></main>"""
    page = browser.new_page(viewport={"width": 1920, "height": 1080})
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    splash = '<!doctype html><link rel="stylesheet" href="/startup.css"><link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css">' + scripts
    for identity in ("startup-splash", "components-reconnect-modal"):
        splash += f"""<div class="splash" id="{identity}"><div class="splash-card">
            <div class="startup-brand">
                <img class="splash-symbol" src="/images/corporate/numa-symbol.svg#on-dark" alt="">
                <img class="splash-wordmark" src="/images/corporate/numa-wordmark.svg" alt="Numa">
                <img class="splash-tagline" src="/images/corporate/decision-systems-tagline.svg" alt="Decision Systems">
            </div>
            <progress max="12" value="6"></progress><p data-message>Opening</p>
            <small data-detail>Checking the server again</small><button data-reload>Reload</button>
            </div></div>"""

    def serve(route):
        path = urlsplit(route.request.url).path
        pages = {"/": reader, "/sign-in": account, "/scale": scale, "/splash": splash}
        if path in pages:
            return route.fulfill(content_type="text/html", body=pages[path])
        if path.startswith("/images/corporate/"):
            return route.fulfill(path=WEB.parents[2] / path[1:])
        if path.startswith(ART):
            return route.fulfill(path=WEB.parents[2] / "images/corporate/numa-symbol.svg")
        return route.fulfill(path=WEB / path[1:])

    page.route("**/*", serve)
    check_splash_colors(page)
    check_tv_scale(page)
    page.set_viewport_size({"width": 1920, "height": 1080})
    page.goto("http://numa.test/?tv=1")
    root = page.locator("html")
    expect(root).to_have_attribute("data-tv", "")
    text = page.locator("[data-page-text]")
    expect(text).to_be_visible()
    initial = text.text_content()
    press = page.keyboard.press
    press("ArrowRight")
    expect(text).not_to_have_text(initial)
    press("ArrowLeft")
    expect(text).to_have_text(initial)
    press("ArrowDown")
    expect(page.locator(".choice")).to_be_focused()
    press("Escape")
    expect(text).to_be_focused()
    press("ArrowUp")
    press("Enter")
    panel = page.locator("#book-menu")
    expect(panel.locator(".reader-tab")).to_be_focused()
    press("Backspace")
    expect(panel).to_be_hidden()
    # TV browsers may handle the physical Back button before the page receives it.
    press("Enter")
    expect(panel.locator(".reader-tab")).to_be_focused()
    press("ArrowUp")
    expect(panel.locator(".tool-close")).to_be_focused()
    press("Enter")
    expect(panel).to_be_hidden()
    expect(page.locator("[data-paginate]")).to_have_attribute("data-page-turn", "3")
    page.evaluate("""() => {
        const splash = document.createElement('div')
        splash.className = 'splash'
        splash.innerHTML = '<button data-reload>Reload</button>'
        splash.firstChild.onclick = () => splash.remove()
        document.body.append(splash)
    }""")
    press("ArrowRight")
    expect(page.locator("[data-reload]")).to_be_focused()
    expect(text).to_have_text(initial)
    press("Enter")
    expect(page.locator("[data-reload]")).to_have_count(0)

    page.goto("http://numa.test/sign-in")
    toggle = page.locator("[data-tv-toggle]")
    expect(toggle).to_have_attribute("aria-pressed", "true")
    check_sign_in_keys(page)
    toggle.click()
    page.reload()
    expect(toggle).to_have_attribute("aria-pressed", "false")
    page.locator("form button").focus()
    press("Backspace")
    expect(page).to_have_url("http://numa.test/sign-in")
    page.add_init_script("Storage.prototype.setItem = () => { throw Error('Storage disabled') }")
    page.goto("http://numa.test/?tv=1")
    expect(root).to_have_attribute("data-tv", "")
    assert not errors, errors
    page.close()
    print("TV sizing, entry, page turns, menu dismissal, account input and blocked storage passed.")


def check_alignment(page, selector):
    """Horizontal pairs share a centre line. Narrow navigation stacks the label below its icon."""
    pairs = page.locator(selector).evaluate_all("""controls => controls.map(control => {
        const icon = control.querySelector(':scope > svg, :scope > .brand-symbol').getBoundingClientRect();
        const label = control.querySelector(':scope > span, :scope > .brand-wordmark').getBoundingClientRect();
        const stacked = getComputedStyle(control).flexDirection === 'column';
        const center = box => stacked ? box.x + box.width / 2 : box.y + box.height / 2;
        return [control.innerText || control.className, icon.width, label.width, center(icon) - center(label)];
    })""")
    assert pairs, selector
    for name, icon, label, difference in pairs:
        assert icon > 0 and label > 0 and abs(difference) < .1, (name, difference, page.viewport_size)


def check_remote(browser, origin):
    page = browser.new_page(viewport=LAPTOP)
    page.goto(origin + "/?tv=1")
    expect(page.locator("html")).to_have_attribute("data-tv", "")
    page.goto(origin + "/account/sign-in")
    check_sign_in_keys(page)
    page.goto(origin + "/settings")
    expect(page.locator(".device-settings [data-tv-toggle]")).to_have_attribute("aria-pressed", "true")
    page.locator(".device-settings [data-tv-toggle]").click()
    expect(page.locator("html")).not_to_have_attribute("data-tv", "")
    page.locator(".device-settings [data-tv-toggle]").click()
    expect(page.locator("html")).to_have_attribute("data-tv", "")
    page.goto(origin + "/")
    feature = page.locator(".home-feature [data-remote-start]")
    expect(feature).to_be_visible()
    wordmark = page.locator(".brand .brand-wordmark")
    expect(wordmark).to_have_attribute("src", re.compile(r"/?images/corporate/numa-wordmark(?:\.[a-z0-9]+)?\.svg$"))
    wordmark.evaluate("image => image.decode()")
    for size in (PHONE, {"width": 1920, "height": 1080}, LAPTOP):
        page.set_viewport_size(size)
        fits(page)
        check_alignment(page, ".destinations .destination, .feature-action")
        if size != PHONE:
            check_alignment(page, ".masthead .brand")
    page.keyboard.press("ArrowDown")
    expect(feature).to_be_focused()
    page.goto(origin + "/bookshelf")
    expect(page.locator(".new-reading").first).to_be_visible()
    check_alignment(page, ".library-page :is(.new-reading,.read-together,[data-observe=reading-list])")
    page.get_by_role("button", name="Start a new reading of Nika").click()
    rail = page.locator(".masthead")
    browsing_colour = rail.evaluate("el => getComputedStyle(el).backgroundColor")
    expect_centred(page.locator("dialog.reading-confirmation"))
    expect(rail).to_have_css("background-color", browsing_colour)
    confirm_reading(page)
    expect_centred(page.locator("dialog.viewpoint-entry"))
    expect(rail).to_have_css("background-color", browsing_colour)
    expect(page.locator(".opening-lead")).to_be_visible()
    expect(page.locator("#opening-characters")).to_be_hidden()
    page.keyboard.press("ArrowDown")
    expect(page.locator(".opening-lead")).to_be_focused()
    page.keyboard.press("Enter")
    panel = page.locator(".scene-decisions")
    expect(panel.locator("#custom-action")).to_be_visible()
    text = page.locator("[data-page-text]")
    expect(text).to_be_visible()
    passage = page.locator("[data-paginate]")
    turn = passage.get_attribute("data-page-turn")
    for w, h in [(1280, 720), (1920, 1080), (2560, 1440)]:
        page.set_viewport_size({"width": w, "height": h})
        page.wait_for_function("""() => {
            const b = document.querySelector('[data-page-controls]').getBoundingClientRect();
            return b.top > innerHeight * .6 && b.bottom <= innerHeight;
        }""")
        fits(page)
        check_alignment(page, ".book-tools :is([data-book-menu],.focus-button), .page-button:visible")
        initial = text.text_content()
        page.keyboard.press("ArrowRight")
        expect(text).not_to_have_text(initial)
        page.keyboard.press("ArrowLeft")
        expect(text).to_have_text(initial)
        expect(passage).to_have_attribute("data-page-turn", turn)
    page.keyboard.press("ArrowUp")
    expect(page.locator("[data-book-menu]")).to_be_focused()
    page.keyboard.press("Enter")
    menu = page.locator("#book-menu")
    expect(menu).to_be_visible()
    check_alignment(page, "#book-menu .reading-shortcuts button:visible, #book-menu .book-links > *")
    expect(menu.locator(".reader-tab.selected")).to_be_focused()
    page.keyboard.press("Escape")
    expect(menu).to_be_hidden()
    page.keyboard.press("ArrowDown")
    expect(text).to_be_focused()
    page.keyboard.press("ArrowDown")
    action = panel.locator(".choice:visible, #custom-action:visible").first
    expect(action).to_be_focused()
    expect(action).to_be_in_viewport()
    if action.get_attribute("id") == "custom-action":
        page.keyboard.type("Wait")
        expect(page.locator("[data-action-next]")).to_be_enabled()
        page.keyboard.press("ArrowDown")
        expect(page.locator("[data-action-next]")).to_be_focused()
    else:
        page.keyboard.press("Enter")
        expect(action).to_have_attribute("aria-pressed", "true")
    expect(passage).to_have_attribute("data-page-turn", turn)
    page.keyboard.press("Escape")
    expect(panel).to_be_visible()
    expect(text).to_be_focused()
    expect(passage).to_have_attribute("data-page-turn", turn)
    page.close()
    print("TV page sizing, menu focus and choice isolation passed.")


def check_display(browser, origin, chapters, readers):
    member = browser.new_context(viewport=PHONE, is_mobile=True, has_touch=True)
    phone = member.new_page()
    partner = browser.new_page(viewport=LAPTOP)
    tv = member.new_page()
    tv.set_viewport_size({"width": 1920, "height": 1080})
    outsider = browser.new_page()
    if chapters:
        for reader in (phone, partner):
            register_reader(reader, origin, "Display", readers)
    else:
        phone.goto(origin + "/bookshelf")
    title = "Nika" if chapters else "Tom Sawyer"
    phone.locator("article.shelf-book", has_text=title).locator(".read-together").click()
    if chapters:
        confirm_shared_reading(phone)
    click(phone, "Create invitation")
    if chapters:
        confirm_shared_reading(phone)
    click(phone, "Invite a friend")
    expect_centred(phone.get_by_role("dialog"))
    link = phone.get_by_role("dialog").locator("[data-book-url]").input_value()
    assert link.startswith(origin + "/together/")
    phone.touchscreen.tap(4, 4)
    expect(phone.get_by_role("dialog")).to_have_count(0)
    display = phone.get_by_role("link", name="Shared screen").get_attribute("href")
    tv.goto(origin + display)
    if chapters:
        confirm_shared_reading(tv, group=True)
    expect(tv.locator(".screen-stage")).to_contain_text("Join on your phones")
    outsider.goto(origin + display)
    expect(outsider.locator("h1")).to_have_text("Shared screen unavailable")
    partner.goto(link)
    if chapters:
        confirm_shared_reading(partner)
    partner.get_by_role("button", name=re.compile("^Join as ")).first.click()
    if chapters:
        start_shared_reading(phone)
    for p in (phone, partner):
        expect(p.locator(".pair-text")).to_be_visible()
    if chapters:
        expect(tv.locator(".pair-text")).to_be_visible()
        expect(tv.locator(".screen-progress .time-of-day")).to_be_visible()
        expect(tv.locator(".screen-progress .story-weather:visible")).to_have_count(1)
        for p in (phone, partner):
            assert tv.locator(".pair-text").inner_text() in p.locator(".pair-text").inner_text()
        tv.keyboard.press("ArrowRight")
        for p in (phone, partner):
            expect(p.get_by_role("progressbar", name="Your page")).to_have_attribute("value", "1")
        click(phone, "Next page →")
        expect(tv.locator(".screen-progress")).to_contain_text("Page 1")
        click(partner, "Next page →")
        expect(tv.locator(".screen-progress")).to_contain_text("Page 2")
    else:
        expect(tv.locator(".screen-stage")).to_contain_text("Read your parts on your phones")
        for p in (phone, partner):
            expect(tv.locator("body")).not_to_contain_text(p.locator(".pair-text").inner_text())
            click(p, "Next page →")
        phone.locator(".pair-actions button").first.click()
        expect(phone.locator('.pair-turn [role=status]')).to_contain_text("Waiting for")
        partner.locator(".pair-actions button").last.click()
        expect(tv.locator("h1")).to_have_text("The brush")
    expect(tv.locator(".pair-actions, .pair-tools, .pair-line, .reading-persona")).to_have_count(0)
    for p in (tv, outsider, partner, phone):
        p.close()
    member.close()
    print(f"{title} screen follows the group without revealing private text or claiming a seat.")


if __name__ == "__main__":
    base = sys.argv[1].rstrip("/") if len(sys.argv) == 2 else ""
    if base == "--offline":
        with sync_playwright() as pw:
            with pw.chromium.launch() as engine:
                check_tv_inputs(engine)
        raise SystemExit(0)
    address = urlsplit(base)
    if address.scheme not in {"http", "https"} or address.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass a disposable loopback Numa origin.")
    with sync_playwright() as pw:
        with pw.chromium.launch() as engine, DisposableReaders() as readers:
            check_remote(engine, base)
            for chapter_book in (True, False):
                check_display(engine, base, chapter_book, readers)
