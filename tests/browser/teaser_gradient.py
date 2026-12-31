"""Offline banner gradient and visibility checks. Run python tests/browser/teaser_gradient.py."""
from base64 import b64encode
from pathlib import Path

from playwright.sync_api import expect, sync_playwright


WEB = Path(__file__).resolve().parents[2] / "src/Numa.Web/wwwroot"
HTML = """<!doctype html><html data-tv><main class="page-width home-shelf">
<numa-spotlight class="home-feature"><div class="feature-frame" data-teaser>
    <div class="feature-picture"><img alt=""><video class="playing"></video></div>
    <div class="feature-copy"><h1>The crossing</h1>
    <p class="feature-description">At daybreak, the last boat sets out across the bay.</p></div>
</div><div class="feature-frame" inert><div class="feature-picture" data-under style="background:white"></div></div>
<div class="feature-buttons"><button class="feature-action">Read</button></div>
<button class="feature-sound">Sound</button></numa-spotlight></main>"""


def samples(banner):
    # Sample above and below the copy, inside the rounded corners.
    png = b64encode(banner.screenshot()).decode("ascii")
    return banner.evaluate("""async (el, png) => {
        const picture = new Image();
        picture.src = "data:image/png;base64," + png;
        await picture.decode();
        const canvas = document.createElement('canvas');
        canvas.width = picture.width;
        canvas.height = picture.height;
        const ctx = canvas.getContext("2d");
        ctx.drawImage(picture, 0, 0);
        const w = canvas.width;
        return [6, canvas.height - 7].flatMap(y =>
            [10, Math.floor(w/4), Math.floor(w/2), Math.floor(3*w/4), w-11].map(x =>
                [(x+.5)/w, [...ctx.getImageData(x, y, 1, 1).data].slice(0, 3)]));
    }""", png)


def check(page, teaser):
    banner = page.locator(".home-feature")
    picture = banner.locator(".feature-picture:not([data-under])")
    picture.evaluate("(el, enabled) => el.parentElement.toggleAttribute('data-teaser', enabled)", teaser)
    media = picture.locator("video" if teaser else "img")
    picture.locator("video").evaluate("(el, enabled) => el.hidden = !enabled", teaser)
    assert media.bounding_box() == banner.bounding_box()
    description = banner.locator(".feature-description")
    expect(description).to_have_css("color", "rgb(255, 255, 255)")
    expect(description).not_to_have_css("text-shadow", "none")
    for button in banner.locator("button").all():
        button.click(trial=True)
    # Include the midpoint of a fade from the previous white picture.
    for colour, opacity in ((255, 1), (12, 1), (12, .5)):
        media.evaluate("(el, c) => el.style.background = 'rgb(' + [c,c,c].join(',') + ')'", colour)
        picture.evaluate("(el, opacity) => el.style.opacity = opacity", opacity)
        source = colour * opacity + 255 * (1 - opacity)
        for position, channels in samples(banner):
            alpha = .5 * (1 - position)
            expected = [source * (1 - alpha) + navy * alpha for navy in (6, 22, 42)]
            assert all(abs(n - round(target)) <= 2 for n, target in zip(channels, expected, strict=True)), (
                page.viewport_size, teaser, opacity, position, channels, expected)


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 1280, "height": 720}, reduced_motion="reduce")
        page.set_content(HTML)
        for sheet in ("numa", "app", "bookshelf", "navigation", "backdrop"):
            page.add_style_tag(path=WEB / f"{sheet}.css")
        for tv in (True, False):
            page.locator("html").evaluate("(el, enabled) => el.toggleAttribute('data-tv', enabled)", tv)
            sizes = [(1280, 720), (960, 720)]
            if not tv:
                sizes.append((390, 844))
            for width, height in sizes:
                page.set_viewport_size({"width": width, "height": height})
                check(page, True)
                check(page, False)
        browser.close()
    print("Full-width teaser gradients, crossfades, text shadows and controls passed.")
