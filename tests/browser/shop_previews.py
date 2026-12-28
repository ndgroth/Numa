"""Run with the loopback reader origin and the imported preview package directory."""
import json
import re
from pathlib import Path
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import LAPTOP, PHONE, fits


def check_title(credit, *, large_text=False):
    expect(credit).to_be_visible()
    assert credit.evaluate(r"""(link, largeText) => {
        const box = link.getBoundingClientRect();
        const text = document.createRange();
        text.selectNodeContents(link);
        const lines = text.getClientRects().length;
        const limit = largeText ? link.textContent.trim().split(/\s+/).length : (innerWidth < 600 ? 2 : 1);
        return box.left >= 0 && box.right <= innerWidth && link.scrollWidth <= link.clientWidth + 1
            && lines > 0 && lines <= limit;
    }""", large_text), credit.inner_text()


def swipe_preview(page):
    active = page.locator("numa-spotlight [data-frame]:not([inert]) .feature-picture:not([data-under]) img")
    previous = active.get_attribute("src")
    page.locator("numa-spotlight").evaluate("""banner => {
        const point = clientX => new Touch({identifier: 1, target: banner, clientX, clientY: 100});
        banner.dispatchEvent(new TouchEvent("touchstart", {touches: [point(180)]}));
        banner.dispatchEvent(new TouchEvent("touchend", {changedTouches: [point(60)]}));
    }""")
    expect(active).not_to_have_attribute("src", previous)


def rotation_timeout(image, photo_timeout):
    # Allow a 29-second film to finish and the next decoder to start.
    return 40000 if image.evaluate("img => !!img.parentElement.dataset.video") else photo_timeout


def numbered_scenes(book):
    frames = book.get("teaser") or [
        {"image": i, "text": text} for i, text in enumerate(book["captions"], 1)]
    scenes = {}
    for frame in frames:
        if frame["image"] > 0:
            scenes.setdefault(frame["image"], frame)
    return [scenes[n] for n in sorted(scenes)]


def check_featured_sequences(page, books):
    # Before choosing a cover, every featured preview should still include
    # all of its scenes together, even across a former eight-frame boundary.
    images = page.locator("numa-spotlight [data-frame] .feature-picture:not([data-under]) img")
    sources = images.evaluate_all("imgs => imgs.map(i => i.getAttribute('src') || i.dataset.src)")
    for book in books:
        prefix = f'/shop-art/{book["id"]}/'
        positions = [i for i, src in enumerate(sources) if src.startswith(prefix)]
        if not positions:
            continue
        expected = [prefix + str(frame["image"]) for frame in numbered_scenes(book)]
        start = positions[0]
        assert len(positions) == len(expected) and sources[start:start + len(expected)] == expected


def check(base, package):
    listing = json.loads((package / "shop.json").read_text(encoding="utf-8"))
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport=LAPTOP, reduced_motion="no-preference")
        page.goto(base + "/catalogue")
        shelf = page.locator(".home-row[aria-label='Also featured']")
        expect(shelf).to_be_visible()
        expect(page.locator("#startup-splash")).to_have_count(0)
        check_featured_sequences(page, listing["books"])
        first = shelf.locator("button").first
        first_title = first.locator("strong").inner_text()
        first.click()
        expect(first).to_have_attribute("aria-pressed", "true")
        expect(page.locator(".feature-frame:not([inert]) h1")).to_have_text(first_title)
        credit = page.locator(".backdrop-credit a")
        expect(credit).to_have_text(first_title)
        check_title(credit)
        expect(page.locator("numa-backdrop button, numa-spotlight :is(.slide-controls, [data-step], [data-toggle])")).to_have_count(0)
        # A narrow viewport and enlarged text used to squeeze the credit to a single letter.
        page.set_viewport_size({**PHONE, "width": 320})
        enlarged = page.add_style_tag(content="html:root { font-size: 250% !important; }")
        check_title(credit, large_text=True)
        enlarged.evaluate("style => style.remove()")
        page.set_viewport_size(LAPTOP)
        expect(page.locator("numa-spotlight [data-under]")).to_have_count(0)
        slide = page.locator(".feature-frame:not([inert]) .feature-picture:not([data-under]) img")
        photo = page.locator(".backdrop-art > img.showing, .backdrop-art > .showing img")
        opening = slide.get_attribute("src")
        swipe_preview(page)
        first.click()
        expect(slide).to_have_attribute("src", opening)
        expect(page.locator("numa-spotlight [data-under]")).to_have_count(0)
        page.goto(base + "/catalogue")
        expect(page.locator("#startup-splash")).to_have_count(0)
        page.locator(".catalogue-discovery").get_by_label("Access").select_option("Preview")
        check_title(credit)
        expect(page.locator(".backdrop-art")).to_have_css("filter", "brightness(0.34)")
        expect(page.locator(".masthead")).to_have_css("background-color", "rgba(9, 17, 26, 0.32)")
        for logo in (".brand-symbol", ".brand-wordmark"):
            expect(page.locator(".masthead " + logo)).to_have_css("filter", "brightness(0) invert(1)")
        expect(page.locator(".destination[aria-current=page]")).to_have_css("color", "rgb(255, 255, 255)")
        previous = photo.get_attribute("src")
        page.mouse.move(0, 0)
        expect(photo).not_to_have_attribute("src", previous, timeout=rotation_timeout(photo, 32000))
        if len(listing["books"]) > 1:
            layers = page.locator(".backdrop-art img")
            expect(layers).to_have_count(2)
            duration = page.locator(".backdrop-art > .showing").evaluate("el => parseFloat(getComputedStyle(el).transitionDuration)")
            assert 2.5 <= duration <= 4
            assert layers.evaluate_all("""async images => {
                const cameras = images.map(img => img.getAnimations().find(animation =>
                    animation.effect.getKeyframes().some(frame => frame.transform)));
                await Promise.all(cameras.map(camera => camera.ready));
                const start = cameras.map(camera => camera.currentTime);
                await new Promise(resolve => setTimeout(resolve, 200));
                return cameras.every((camera, i) => camera.currentTime > start[i]);
            }""")
        source = photo.get_attribute("src")
        if source.startswith("/shop-art/"):
            _, _, identity, scene = source.split("/")
            assert int(scene) > 0
            expect(credit).to_have_attribute("href", "/catalogue?title=" + identity)
        for index, book in enumerate(listing["books"]):
            page.set_viewport_size(PHONE if index % 2 else LAPTOP)
            card = page.get_by_role("button", name="Preview " + book["title"], exact=True)
            expect(card).to_be_visible()
            cover = card.locator("img")
            expect(cover).to_have_attribute("src", f'/shop-art/{book["id"]}/0')
            assert page.request.get(base + cover.get_attribute("src")).body() == (package / book["id"] / "cover.jpg").read_bytes()
            card.click()
            expect(page).to_have_url(base + "/catalogue")
            expect(page.locator(".book-extras-page")).to_have_count(0)
            expect(page.locator(".catalogue-discovery").get_by_label("Access")).to_have_value("Preview")
            expect(page.locator("numa-spotlight")).to_be_in_viewport()
            expect(page.locator("numa-spotlight").get_by_role("button", name=re.compile("close|dismiss", re.I))).to_have_count(0)
            active = page.locator("[data-frame]:not([inert])")
            expect(active.locator("h1")).to_have_text(book["title"])
            expect(credit).to_have_text(book["title"])
            check_title(credit)
            expect(credit).to_have_attribute("href", "/catalogue?title=" + book["id"])
            opening = f'/shop-art/{book["id"]}/1'
            expect(photo).to_have_attribute("src", opening)
            expect(slide).to_have_attribute("src", opening)
            expect(active.locator(".feature-context")).to_contain_text(book["language"])
            expect(active.locator(".feature-context")).to_contain_text(f'{book["sections"]} sections')
            expect(active.get_by_role("img", name="Locked")).to_be_visible()
            expect(card.locator(".catalogue-lock")).to_be_visible()
            status = re.compile(r"^(?:view (?:locked )?preview|locked\b.*|preview only)$", re.I)
            expect(page.locator("main").get_by_text(status)).to_have_count(0)
            expect(page.locator(".new-reading")).to_have_count(0)
            start = page.locator("numa-spotlight").get_by_role("button", name="Start reading", exact=True)
            expect(start).to_be_visible()
            if index == 0:
                # Focusing the title holds the background while the banner rotates.
                credit.focus()
                backdrop_url = photo.get_attribute("src")
                relative_position = "el => el.getBoundingClientRect().top - el.closest('numa-spotlight').getBoundingClientRect().top"
                button_position = start.evaluate(relative_position)
                previous_image = page.locator("numa-spotlight [inert] .feature-picture[data-under]")
                expect(previous_image).to_be_visible(timeout=rotation_timeout(slide, 20000))
                expect(previous_image).to_have_css("opacity", "1")
                page.wait_for_function("""() => {
                    const image = document.querySelector("[data-frame]:not([inert]) .feature-picture:not([data-under])");
                    const opacity = Number(getComputedStyle(image).opacity);
                    return opacity > 0 && opacity < 1;
                }""", timeout=1800)
                expect(previous_image).to_have_count(0)
                expect(photo).to_have_attribute("src", backdrop_url)
                assert start.evaluate(relative_position) == button_position
                credit.blur()
                expect(slide).to_have_attribute("src", f'/shop-art/{book["id"]}/2')
                card.click()
                expect(slide).to_have_attribute("src", opening)
            ordered = numbered_scenes(book)
            if listing["version"] == 3:
                assert [f["image"] for f in ordered] == list(range(1, 9))
            expect(page.locator("numa-spotlight [data-frame]")).to_have_count(len(ordered))
            expect(page.locator("numa-spotlight [data-under]")).to_have_count(0)
            for position, frame in enumerate(ordered):
                if position:
                    swipe_preview(page)
                image = active.locator(".feature-picture:not([data-under]) img")
                path = image.get_attribute("src")
                number = frame["image"]
                assert path == f'/shop-art/{book["id"]}/{number}', f"Out of order teaser: {path}"
                name = f"scene-{number}.jpg"
                expect(active.locator(".feature-description")).to_have_text(frame["text"])
                image.evaluate("img => img.decode()")
                assert page.request.get(base + path).body() == (package / book["id"] / name).read_bytes()
                fits(page)
            banner = page.locator("numa-spotlight").element_handle()
            page.locator("numa-spotlight").get_by_role("button", name="Details", exact=True).click()
            info = page.get_by_role("dialog", name=book["title"], exact=True)
            expect(info).to_contain_text(book["description"])
            info.get_by_text("Read a sample").click()
            expect(info.locator("blockquote")).to_have_text(book["sample"])
            info.get_by_role("button", name="Close details").click()
            expect(info).to_have_count(0)
            assert banner.evaluate("el => el.isConnected"), "A dialog reset the selected teaser"
            swipe_preview(page)
            expect(slide).to_have_attribute("src", opening)
            expect(active.locator("h1")).to_have_text(book["title"])
            for action in (start, page.get_by_role("button", name="Start reading " + book["title"], exact=True)):
                action.click()
                dialog = page.get_by_role("dialog", name="Buy " + book["title"], exact=True)
                expect(dialog).to_be_visible()
                if "priceCents" in book:
                    expect(dialog.locator(".purchase-total")).to_have_text(f'\u20ac{book["priceCents"] / 100:.2f}')
                expect(dialog.locator("form")).to_have_count(0)
                dialog.get_by_role("button", name="Back to shop").click()
                expect(dialog).to_have_count(0)
                expect(page).to_have_url(base + "/catalogue")
            print("Verified", book["title"])
        page.goto(base + "/catalogue?title=" + listing["books"][0]["id"])
        expect(shelf).to_be_visible()
        expect(credit).to_have_text(listing["books"][0]["title"])
        expect(slide).to_have_attribute("src", f'/shop-art/{listing["books"][0]["id"]}/1')
        expect(photo).to_have_attribute("src", f'/shop-art/{listing["books"][0]["id"]}/1')
        previous = photo.get_attribute("src")
        page.mouse.move(0, 0)
        expect(photo).not_to_have_attribute("src", previous, timeout=rotation_timeout(photo, 32000))
        expect(photo).to_have_attribute("src", f'/shop-art/{listing["books"][0]["id"]}/2')
        expect(credit).to_have_text(listing["books"][0]["title"])
        expect(shelf.locator('.home-cover:has(img[src^="/shop-art/"]):not(:has(.book-lock))')).to_have_count(0)
        expect(page.locator(".book-extras-page")).to_have_count(0)
        expect(page.locator(".feature-frame:not([inert]) h1")).to_have_text(listing["books"][0]["title"])
        expect(page.locator("numa-spotlight button", has_text="×")).to_have_count(0)
        page.get_by_role("link", name="Shop", exact=True).click()
        expect(page.locator("numa-spotlight[aria-label='Featured books']")).to_be_visible()
        expect(page.locator("numa-backdrop-source")).to_have_count(0)
        if len(listing["books"]) > 1:
            expect(credit).not_to_have_text(listing["books"][0]["title"])
        browser.close()


if __name__ == "__main__":
    if len(sys.argv) != 3 or urlsplit(sys.argv[1]).hostname not in ("127.0.0.1", "localhost", "::1"):
        raise SystemExit("Pass a loopback reader origin and a preview package directory.")
    check(sys.argv[1].rstrip("/"), Path(sys.argv[2]))
