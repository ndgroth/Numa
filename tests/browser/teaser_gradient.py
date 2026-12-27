"""Offline banner contrast and visibility checks. Run python tests/browser/teaser_gradient.py."""
from base64 import b64encode
from pathlib import Path

from playwright.sync_api import expect, sync_playwright


WEB = Path(__file__).resolve().parents[2] / "src/Numa.Web/wwwroot"
HTML = """<!doctype html><html data-tv><main class="page-width home-shelf">
<numa-spotlight class="home-feature"><div class="feature-frame" data-teaser>
    <div class="feature-picture"><video class="playing"></video></div>
    <div class="feature-copy"><h1>The crossing</h1>
    <p class="feature-description">At daybreak, the last boat sets out across the bay.</p></div>
</div><div class="feature-buttons"><button class="feature-action">Read</button></div>
<button class="feature-sound">Sound</button></numa-spotlight></main>"""


def samples(banner, clear):
    # Read a line above the text. Chromium decodes its own screenshot, including pseudo-elements.
    png = b64encode(banner.screenshot()).decode("ascii")
    return banner.evaluate("""async (el, [png, clear]) => {
        const picture = new Image();
        picture.src = "data:image/png;base64," + png;
        await picture.decode();
        const canvas = document.createElement('canvas');
        canvas.width = picture.width;
        const ctx = canvas.getContext("2d");
        ctx.drawImage(picture, 0, 0);
        const sample = x => [...ctx.getImageData(Math.round(x), 6, 1, 1).data].slice(0, 3);
        const edge = el.querySelector(".feature-copy").getBoundingClientRect().right - el.getBoundingClientRect().left;
        return [sample(edge), sample(.46 * picture.width), sample(clear * picture.width)];
    }""", [png, clear])


def check(page, edition):
    banner = page.locator(".home-feature")
    picture = banner.locator(".feature-picture")
    picture.evaluate("(el, enabled) => el.toggleAttribute('data-edition-teaser', enabled)", edition)
    fraction, clear = (.60, .58) if edition else (.70, .65)
    assert abs(picture.bounding_box()["width"] / banner.bounding_box()["width"] - fraction) < .001
    expect(banner.locator(".feature-description")).to_have_css("color", "rgb(255, 255, 255)")
    for button in banner.locator("button").all():
        button.click(trial=True)
    video = picture.locator("video")
    for colour in (255, 12):
        video.evaluate("(el, c) => el.style.background = 'rgb(' + [c,c,c].join(',') + ')'", colour)
        edge, blend, full = samples(banner, clear)
        assert all(abs(n - colour) <= 2 for n in full), (edition, full)
        if colour == 255:
            assert blend[0] >= 85, (edition, blend)  # The left subject should still show through.
            linear = (n / 255 / 12.92 if n <= 10 else ((n / 255 + .055) / 1.055) ** 2.4 for n in edge)
            luminance = sum(k * channel for channel, k in zip(linear, (.2126, .7152, .0722)))
            assert 1.05 / (luminance + .05) >= 4.5, (edition, edge)


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 1280, "height": 720}, reduced_motion="reduce")
        page.set_content(HTML)
        for sheet in ("app", "bookshelf", "navigation", "backdrop"):
            page.add_style_tag(path=WEB / f"{sheet}.css")
        for tv in (True, False):
            page.locator("html").evaluate("(el, enabled) => el.toggleAttribute('data-tv', enabled)", tv)
            check(page, True)
            check(page, False)
        browser.close()
    print("Bright and dark teaser visibility, text contrast and controls passed.")
