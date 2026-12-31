"""Offline profile sizing and D-pad regression. Run python tests/browser/profile_layout.py."""
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright

from first_reader import LAPTOP, PHONE, fits


ROOT = Path(__file__).resolve().parents[2]
WEB = ROOT / "src/Numa.Web/wwwroot"
TV = {"width": 1280, "height": 720}


def picker(count):
    # Mirror ProfilePicker.Show with fictitious names and no credentials or account requests.
    names = ("Ada", "Sam", "Noor", "Alex", "Jun")
    tiles = "".join(f"""
        <button class="profile-tile" type="submit" name="profile" value="{index}"
                {'data-remote-start' if index == 0 else ''}>
            <span class="profile-avatar" aria-hidden="true">{name[0]}</span>
            <bdi class="profile-name">{name}</bdi>
        </button>""" for index, name in enumerate(names[:count]))
    return f"""<!doctype html><meta charset="utf-8">
        <script src="/reader-text-size.js"></script>
        <link rel="stylesheet" href="/startup.css"><link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css">
        <link rel="stylesheet" href="/navigation.css"><link rel="stylesheet" href="/reading-status.css">
        <link rel="stylesheet" href="/startup-login.css"><script type="module" src="/navigation.js"></script>
        <script type="module" src="/button-progress.js"></script><script type="module" src="/reading-status.js"></script>
        <script type="module" src="/fullscreen.js"></script>
        <body class="startup-login">
        <button type="button" class="fullscreen-toggle" data-fullscreen-toggle hidden>
            <span data-fullscreen-enter>Enter</span><span data-fullscreen-exit hidden>Exit</span>
        </button>
        <main class="profile-picker" aria-labelledby="profiles-heading">
            <header class="startup-brand">
                <img class="brand-symbol" src="/images/corporate/numa-symbol.svg#on-dark" alt="" width="240" height="272">
                <img class="brand-wordmark" src="/images/corporate/numa-wordmark.svg" alt="Numa" width="645" height="92">
            </header>
            <h1 id="profiles-heading">Who’s reading?</h1>
            <form class="profile-grid" method="post">{tiles}
                <a class="profile-tile profile-add" href="/account/register">
                    <span class="profile-avatar"><svg viewBox="0 0 48 48"><path d="M24 8v32M8 24h32"/></svg></span>
                    <span class="profile-name">Add profile</span>
                </a>
                <numa-reading-status data-submit-stage="Opening profile…"></numa-reading-status>
            </form>
            <footer class="profile-controls">
                <a class="profile-sign-in" href="/account/sign-in">Sign in</a>
                <a class="profile-manage" href="/profiles?manage=1">Manage profiles</a>
            </footer>
        </main></body>"""


def serve(route):
    path = urlsplit(route.request.url).path
    if path.startswith("/picker/"):
        return route.fulfill(content_type="text/html", body=picker(int(path.split("/")[-1])))
    base = ROOT if path.startswith("/images/corporate/") else WEB
    return route.fulfill(path=base / path[1:])


def check_startup_brand(scope, splash=False):
    """Keep the two-tone symbol, white lettering and transparent backing on every entry screen."""
    brand = scope.locator(".startup-brand")
    expect(brand).to_have_css("background-color", "rgba(0, 0, 0, 0)")
    expect(brand).to_have_css("background-image", "none")
    expect(brand).to_have_css("filter", "none")
    expect(brand.locator("img")).to_have_count(3 if splash else 2)
    symbol = brand.locator(".splash-symbol" if splash else ".brand-symbol")
    expect(symbol).to_have_attribute("src", "/images/corporate/numa-symbol.svg#on-dark")
    expect(symbol).to_have_css("filter", "none")
    white = "brightness(0) invert(1)"
    expect(brand.locator(".splash-wordmark" if splash else ".brand-wordmark")).to_have_css("filter", white)
    if splash:
        expect(brand.locator(".splash-tagline")).to_have_css("filter", white)
    for image in brand.locator("img").all():
        expect(image).to_be_in_viewport(ratio=1)
        assert image.evaluate("el => el.complete && el.naturalWidth > 0")
    # Measure the artwork itself, including the tagline when centring the splash lettering.
    size = brand.evaluate("""el => {
        const [icon, word, tagline] = [...el.querySelectorAll('img')].map(img => img.getBoundingClientRect());
        return {wide: innerWidth >= 1280 && innerHeight >= 720, login: !!el.closest('.login-dialog'),
            width: word.right - icon.left, gap: word.left - icon.right, ratio: word.width / icon.width,
            offset: (icon.top + icon.bottom - word.top - (tagline ?? word).bottom) / 2};
    }""")
    if size["wide"]:
        minimum = 375 if splash else 190 if size["login"] else 240
        assert size["width"] >= minimum, size
    assert size["gap"] > 0 and abs(size["ratio"] - 4) < .05 and abs(size["offset"]) <= 1, size
    # A missing SVG :target rule can load successfully but leave the mark navy on navy.
    # Sample the left stroke, red accent and transparent area in the 240 × 272 viewBox.
    pixels = symbol.evaluate("""img => {
        const canvas = document.createElement('canvas');
        canvas.width = 240;
        canvas.height = 272;
        const ctx = canvas.getContext('2d');
        ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
        return [[24,136], [210,219], [120,24]].map(([x,y]) => [...ctx.getImageData(x,y,1,1).data]);
    }""")
    assert pixels[0] == [255, 255, 255, 255] and pixels[2][3] == 0, pixels
    assert pixels[1] == [255, 67, 81, 255], pixels  # #FF4351 on black


def check_layout(page, count, tv=False, wrap=False):
    page.goto(f"http://numa.test/picker/{count}" + ("?tv=1" if tv else ""))
    assert page.locator("html").evaluate("el => el.hasAttribute('data-tv')") == tv
    fits(page)
    expect(page.locator("body")).to_have_css("background-color", "rgb(0, 0, 0)")
    check_startup_brand(page)
    avatars = page.locator(".profile-avatar")
    expect(avatars).to_have_count(count + 1)
    boxes = [avatar.bounding_box() for avatar in avatars.all()]
    assert all(box and abs(box["width"] - box["height"]) < 1 for box in boxes), boxes
    rows = {round(box["y"]) for box in boxes}
    if wrap:
        # Two saved profiles and Add may fit on one row on wider phones.
        if count == 5:
            assert len(rows) > 1, boxes
        assert all(box["width"] >= 64 for box in boxes), boxes
        return
    assert len(rows) == 1, boxes
    assert all(80 <= box["width"] <= 116 for box in boxes), boxes
    assert page.evaluate("document.documentElement.scrollHeight <= innerHeight")
    for link in page.locator(".profile-controls a").all():
        expect(link).to_be_in_viewport(ratio=1)
        assert link.bounding_box()["height"] >= 44
    tiles = page.locator(".profile-tile")
    for index in range(count + 1):
        page.keyboard.press("ArrowDown" if index == 0 else "ArrowRight")
        expect(tiles.nth(index)).to_be_focused()
        expect(tiles.nth(index)).to_be_in_viewport(ratio=1)
        assert avatars.nth(index).evaluate("el => parseFloat(getComputedStyle(el).outlineWidth)") >= 2
    page.keyboard.press("ArrowDown")
    expect(page.locator(".profile-manage")).to_be_focused()
    page.keyboard.press("ArrowLeft")
    expect(page.locator(".profile-sign-in")).to_be_focused()


def check_pending_profile(page, touch):
    page.evaluate("""() => window.addEventListener("submit", e => {
        e.preventDefault();
        window.profile = new FormData(e.target, e.submitter).get("profile");
    }, {once:true})""")
    button = page.locator("button.profile-tile").first
    avatars = page.locator(".profile-avatar")
    before = [avatar.bounding_box() for avatar in avatars.all()]
    button.tap() if touch else button.press("Enter")
    expect(button).to_have_attribute("aria-busy", "true")
    assert page.evaluate("window.profile") == "0"
    status = page.locator("numa-reading-status[data-active]")
    expect(status).to_have_text("Opening profile…")
    expect(status).to_have_css("position", "fixed")
    assert status.evaluate("""el => {
        const box = el.getBoundingClientRect();
        return box.left < 50 && innerHeight - box.bottom <= 16 &&
            getComputedStyle(el, "::before").content !== "none";
    }""")
    assert before == [avatar.bounding_box() for avatar in avatars.all()]
    page.evaluate("window.dispatchEvent(new Event('pageshow'))")
    expect(status).to_have_count(0)
    expect(button).not_to_have_attribute("aria-busy", "true")


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        for viewport in (TV, LAPTOP, PHONE):
            page = browser.new_page(viewport=viewport, has_touch=viewport == PHONE)
            page.route("**/*", serve)
            for count in (2, 3, 5):
                check_layout(page, count, tv=viewport == TV, wrap=viewport == PHONE)
            check_pending_profile(page, touch=viewport == PHONE)
            if viewport == LAPTOP:
                toggle = page.locator("[data-fullscreen-toggle]")
                expect(toggle).to_be_in_viewport(ratio=1)
                toggle.click()
                expect(toggle).to_have_attribute("aria-pressed", "true")
                toggle.click()
                expect(toggle).to_have_attribute("aria-pressed", "false")
            page.close()
        browser.close()
    print("Profile rows, sizing, remote navigation and phone wrapping passed.")
