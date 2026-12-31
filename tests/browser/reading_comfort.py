"""Offline Chromium checks for the real Aa panel and measured reading pages."""
from urllib.parse import urlparse

from playwright.sync_api import expect, sync_playwright

from first_reader import VIEWPORTS
from literary_reader import ART, HTML, PROSE, WEB


def fixture():
    # The appearance panel is plain HTML. Exercise the same controls as the reader.
    layout = (WEB.parent / "Components/Layout/MainLayout.razor").read_text(encoding="utf-8")
    start = layout.rindex("<div ", 0, layout.index('id="reading-text-size"'))
    panel = layout[start:].split("</nav>", 1)[0]
    level = (WEB.parent / "Components/Controls/LevelField.razor").read_text(encoding="utf-8")
    level = level[level.index("<numa-level>"):level.index("</numa-level>") + len("</numa-level>")]
    level = level.replace('@($"{Label} percent")', "Intensity percent").replace("@Label", "Intensity")
    level = level.replace("@id", "test-level").replace("@Value", "35").replace("@Appearance", "intensity")
    panel = panel.replace('<LevelField Label="Intensity" Value="35" Appearance="intensity" />', level)
    panel = ('<script type="module" src="/dialogs.js"></script>'
             '<link rel="stylesheet" href="/reader-tools.css">'
             '<link rel="stylesheet" href="/reading-journal.css">'
             '<script src="/reader-text-size.js"></script>'
             '<script type="module" src="/reading-display.js"></script>'
             '<button popovertarget="reading-text-size">Aa</button>' + panel)
    prose = "".join(f"<p data-voice>The ship passed the lighthouse at marker {i}.</p>" for i in range(90))
    return HTML.replace(PROSE, prose).replace("<main ", panel + "<main ")


def check(browser, size, markup):
    page = browser.new_page(viewport=size)
    page.set_default_timeout(5000)
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))

    def serve(route):
        path = urlparse(route.request.url).path
        if path == "/":
            return route.fulfill(content_type="text/html", body=markup)
        if path.startswith(ART):
            return route.fulfill(path=WEB.parents[2] / "images/corporate/numa-symbol.svg")
        return route.fulfill(path=WEB / path[1:])

    page.route("**/*", serve)
    page.goto("http://numa.test/")
    root = page.locator("[data-paginate]")
    panel = page.locator("#reading-text-size")
    text = page.locator("[data-page-text]")
    expect(text).to_be_visible()
    page.locator("[data-next-page]").click()
    word = int(root.get_attribute("data-sound-start"))
    assert word > 0

    def open_panel():
        page.get_by_role("button", name="Aa", exact=True).click()
        panel.get_by_text("Text spacing, weight and alignment", exact=True).click()

    def change(label, value):
        # Wait for the real paginator to recompute, not just for the setting to change.
        page.evaluate("""() => {
            window.reflowed = false;
            document.addEventListener('numa-reader-page', () => window.reflowed = true, {once:true});
        }""")
        panel.get_by_role("combobox", name=label, exact=True).select_option(value)
        page.wait_for_function("window.reflowed")
        assert int(root.get_attribute("data-sound-start")) <= word < int(root.get_attribute("data-sound-end"))

    open_panel()
    change("Paragraph spacing", "compact")
    gap = text.locator("p + p").first
    compact = gap.evaluate("p => parseFloat(getComputedStyle(p).marginTop)")
    change("Paragraph spacing", "open")
    assert gap.evaluate("p => parseFloat(getComputedStyle(p).marginTop)") > 2 * compact
    change("Letter spacing", "wide")
    change("Word spacing", "open")
    change("Text weight", "bold")
    change("Prose alignment", "justify")
    first = text.locator("p").first
    expect(first).to_have_css("font-weight", "700")
    expect(first).to_have_css("text-align", "justify")
    assert first.evaluate("""p => {
        const s = getComputedStyle(p);
        return parseFloat(s.wordSpacing) > 0 && parseFloat(s.letterSpacing) > 0;
    }""")
    assert panel.evaluate("e => e.scrollWidth <= e.clientWidth + 1")
    assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
    panel.locator("#preset-name").fill("My spacing")
    panel.locator("[data-save-preset]").click()
    expect(panel.locator("#preset-status")).to_have_text("Reading mode saved.")
    panel.locator("[data-reset-reading]").click()
    expect(first).to_have_css("font-weight", "400")
    expect(first).to_have_css("letter-spacing", "normal")
    panel.locator("#reader-mode").select_option(label="My spacing")
    page.reload()
    expect(first).to_have_css("font-weight", "700")
    open_panel()
    for name, value in dict(tracking="wide", wordgap="open", paragraphs="open",
                            weight="bold", alignment="justify").items():
        expect(panel.locator(f'[data-appearance="{name}"]')).to_have_value(value)
    page.keyboard.press("Escape")
    assert root.evaluate("r => numaPages.seekForSpeech(r, 0)")
    words = []
    while True:
        assert int(root.get_attribute("data-sound-start")) == len(words)
        words.extend(text.inner_text().split())
        if page.locator("[data-next-page]").is_hidden():
            break
        page.locator("[data-next-page]").click()
    assert words == page.locator("[data-passage] p").evaluate_all("ps => ps.flatMap(p => p.textContent.split(' '))")
    assert not errors, errors
    page.close()
    print(f"{size['width']} x {size['height']} passed typography, saved modes, reflow and all {len(words)} words.")


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        for viewport in VIEWPORTS:
            check(browser, viewport, fixture())
        browser.close()
