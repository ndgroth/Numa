"""Offline Library colours and responsive controls. Run python tests/browser/bookshelf_style.py."""
from base64 import b64encode
from pathlib import Path

from playwright.sync_api import expect, sync_playwright

from first_reader import LAPTOP, PHONE, fits


ROOT = Path(__file__).resolve().parents[2]
WEB = ROOT / "src/Numa.Web/wwwroot"
COVER = "data:image/png;base64," + b64encode((ROOT / "images/defaults/edition-cover.png").read_bytes()).decode()
ICON = '<svg class="reader-icon" viewBox="0 0 24 24" aria-hidden="true"><path fill="currentColor" d="M5 3v18l15-9z"/></svg>'
FILTERS = ("All books", "Not started", "In progress", "Favourites", "Finished", "Read together")
TABS = "".join(f'<button aria-pressed="{str(i == 0).lower()}">{label}</button>' for i, label in enumerate(FILTERS))


def book(title, author, summary):
    return f"""<article class="shelf-book" aria-label="{title}">
    <div class="cover-stage"><button class="book-cover"><img src="{COVER}" alt="">
        <span class="jacket-type {'long-title' if len(title) > 20 else ''}"><span>{title}</span></span>
        <span class="cover-badges"><span class="cover-age fr">-12</span></span></button></div>
    <div class="book-information">
        <div class="book-title-row"><div><h2>{title}</h2></div>
        <button class="library-heart" aria-pressed="false" aria-label="Add to favourites">&#9825;</button></div>
        <p class="byline">{author}</p><p class="shelf-excerpt">{summary}</p>
        <div class="book-actions">
            <button class="new-reading">{ICON}<span>New reading</span></button>
            <a class="read-together" href="#together">{ICON}<span>Read together</span></a>
        </div>
    </div>
    <div class="library-options">
        <a class="shelf-resume" href="#resume">{ICON} Resume<span>Crossing the estuary · Chapter 4</span></a>
        <button class="text-link" data-observe="reading-list" aria-expanded="false"><span>Your readings (1)</span>{ICON}</button>
        <details class="library-about"><summary>Book details</summary>
            <p class="book-metadata"><span>Edition 1</span><span class="age-rating fr">-12</span><span>Adventure</span></p>
            <p class="book-description">{summary}</p><a class="text-link" href="#about">About the book</a>
        </details>
    </div></article>"""


HTML = f"""<!doctype html><body class="with-backdrop">
<main class="page-width"><div class="library-page">
    <div class="page-heading"><h1>Your bookshelf</h1>
        <div class="catalog-search"><label for="book-search">Search books</label>
        <input id="book-search" type="search" placeholder="Title, author, scene or role"></div>
        <a class="text-link catalogue-link" href="#shop">{ICON}<span>Shop</span></a>
    </div>
    <div class="library-bar"><div class="library-tabs numa-tabs" role="group">{TABS}</div>
        <div class="library-filters"><select aria-label="Sort books"><option>Title A-Z</option>
        <option>Recently opened</option></select><span class="quiet-count">2 books</span></div>
    </div>
    <div class="library-grid">
        {book("Low Water", "Jane Martin", "A fishing boat returns to harbour with an empty cabin.")}
        {book("The Last Boat to the Islands", "Alex Lee", "Two brothers catch the last ferry on the longest day of the year.")}
    </div>
</div></main><numa-backdrop><div class="backdrop-art" style="background:white"></div></numa-backdrop>"""

READINGS = f"""<section class="book-readings"><ul class="run-list"><li class="reading-row">
    <a class="library-run" href="#read"><span class="run-action">{ICON}</span><strong>At the landing</strong>
    <div class="shelf-progress"><span>Chapter 4 of 12</span><progress value="4" max="12"></progress></div>
    <small>In progress · Edition 1</small></a>
    <button class="icon-button delete-reading" aria-label="Delete reading">{ICON}</button>
    <div class="reading-confirm"><span>Delete this reading? This cannot be undone.</span>
    <button class="button button-secondary">Cancel</button><button class="button confirm-delete">Delete</button></div>
</li></ul></section>"""


def check_contrast(page):
    # Composite the actual translucent layers over the brightest possible cover.
    failures = page.locator(".library-page :is(h1,h2,p,label,input,button,a,select,summary,.quiet-count,small,.shelf-progress)").evaluate_all(
        r"""els => {
            const rgb = value => value.match(/[\d.]+/g).map(Number);
            const brightness = rgb(getComputedStyle(document.querySelector('.backdrop-art')).filter)[0];
            const luminance = rgb => rgb.map(v => v <= 10 ? v / 3294.6 : ((v/255 + .055)/1.055)**2.4)
                .reduce((sum, c, i) => sum + c * [.2126, .7152, .0722][i], .05);
            return els.filter(el => el.getClientRects().length).flatMap(el => {
                let bg = [0,0,0], remaining = 1;
                for (let e = el; e && e !== document.body; e = e.parentElement) {
                    const layer = rgb(getComputedStyle(e).backgroundColor), alpha = layer[3] ?? 1;
                    bg = bg.map((v,i) => v + remaining * layer[i] * alpha);
                    remaining *= 1-alpha;
                }
                const fg = luminance(rgb(getComputedStyle(el).color));
                const ratio = fg / luminance(bg.map(v => v + remaining * 255 * brightness));
                return Math.max(ratio,1/ratio) < 4.5 ? [[el.outerHTML.slice(0,90), ratio]] : [];
            });
        }""")
    assert not failures, failures


def check(page):
    page.set_content(HTML)
    for sheet in ("numa", "app", "library", "reader-tools", "bookshelf", "navigation", "backdrop"):
        page.add_style_tag(path=WEB / f"{sheet}.css")
    cards = page.locator(".shelf-book")
    for panel in (cards.first, page.locator(".library-bar"), page.locator("#book-search"), page.locator("select")):
        assert panel.evaluate("el => getComputedStyle(el).backgroundColor.match(/\\d+/g).slice(0,3).every(c => c < 90)")
    check_contrast(page)
    cards.first.locator("summary").click()
    expect(cards.first.locator(".book-description")).to_be_visible()
    cards.first.locator("[data-observe=reading-list]").evaluate("""(button, rows) => {
        button.setAttribute('aria-expanded', 'true');
        button.closest('article').insertAdjacentHTML('beforeend', rows);
    }""", READINGS)
    for size in (LAPTOP, PHONE, {"width": 320, "height": 640}):
        page.set_viewport_size(size)
        fits(page)
        search = page.locator("#book-search")
        assert search.bounding_box()["width"] >= 240, size
        assert (cards.first.bounding_box()["y"] == cards.last.bounding_box()["y"]) == (size == LAPTOP)
        for control in cards.first.locator("button,a,summary").all():
            control.click(trial=True)
            assert control.bounding_box()["height"] >= 44, (size, control.inner_text())
        check_contrast(page)
    page.locator("html").evaluate("el => el.dataset.contrast = 'true'")
    expect(cards.first).to_have_css("background-color", "rgb(255, 255, 255)")


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        check(browser.new_page(viewport=LAPTOP, reduced_motion="reduce"))
        browser.close()
    print("Bookshelf panels, text contrast, details and expanded readings passed.")
