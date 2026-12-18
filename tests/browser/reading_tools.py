"""Reader controls against the disposable offline development library."""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright
from reader_themes import credentials


def run(base):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 1440, "height": 900})
        page.set_default_timeout(12000)
        expect.set_options(timeout=12000)
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.on("console", lambda m: errors.append(m.text) if "circuit will be terminated" in m.text else None)

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        def snap(label):
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), label
            if folder := os.getenv("NUMA_UI_SNAPSHOTS"):
                page.screenshot(path=Path(folder) / ("tools-" + label + ".png"))

        page.goto(base + "/account/register")
        password = uuid4().hex
        page.get_by_label("First and last name").fill("Reading Modes")
        credentials(page, f"modes-{uuid4().hex}@example.test", password)
        page.get_by_label("Confirm password").fill(password)
        page.get_by_label("Country").select_option("FR")
        button("Create your account").click()
        expect(button("Manage account")).to_be_visible()
        if code := os.getenv("NUMA_THEME_TEST_PROMOTION_CODE"):
            page.goto(base + "/catalogue")
            page.get_by_role("button", name=re.compile(r"^View purchase options for Gold Rush\b")).click()
            page.get_by_label("Promotion code").fill(code)
            button("Redeem code").click()
            expect(page).to_have_url(re.compile(r"/bookshelf$"))
        page.goto(base + "/bookshelf")
        button("Start a new reading of Gold Rush").click()
        button("Max Morrow").click()
        text = page.locator("[data-page-text]")
        passage = page.locator("[data-paginate]")
        expect(text.locator(".chapter-start")).to_be_visible()
        key = passage.get_attribute("data-page-key")
        original = page.url
        heading = page.locator(".reader-heading h1")
        title = heading.inner_text()
        expect(page.locator(".story-clock")).to_contain_text("Day 1")
        weather = page.locator(".story-weather")
        expect(weather.locator("[data-weather-now]")).to_have_attribute("data-weather-now", "cloudy")
        expect(weather.locator(".weather-divider")).to_have_text("/")
        expect(weather.locator("[data-weather-tomorrow]")).to_have_attribute("data-weather-tomorrow", "storm")
        expect(weather).not_to_contain_text("Cloudy")
        weather.click()
        expect(page.locator("#weather-details")).to_contain_text("Thunderstorms")
        button("Close weather").click()
        for img in page.locator(".scene-rail img").all():
            img.evaluate("img => img.decode()")
        assert page.locator(".scene-plate").evaluate("""plate => {
            const image = plate.querySelector('img');
            return image.naturalWidth === 1024 && image.naturalHeight === 1536 &&
                Math.abs(plate.clientWidth - image.clientWidth) <= 1 &&
                Math.abs(plate.clientHeight - image.clientHeight) <= 1 &&
                Math.abs(image.clientWidth - image.clientHeight * 2/3) <= 1;
        }""")
        snap("opening")
        button("Illustration gallery").click()
        gallery = page.locator("dialog.reader-gallery[open]")
        expect(gallery.locator(".scene-gallery img").first).to_be_visible()
        button("Character appearances").click()
        expect(gallery.locator(".appearance-timeline")).to_contain_text("Max Morrow")
        snap("appearance-history")
        button("Close gallery").click()
        button("Previously…").click()
        expect(page.locator("#reading-recap")).to_contain_text("Where you left off")
        button("Return to reading").click()
        button("Reading text size").click()
        mode = page.locator("#reader-mode")
        for item in ["classic", "cinematic", "immersive", "accessible", "investigation", "interactive"]:
            mode.select_option(item)
            expect(page.locator("html")).to_have_attribute("data-reading-mode", item)
            if item == "classic":
                expect(page.locator(".scene-plate")).to_be_hidden()
                expect(weather).to_be_hidden()
            if item == "accessible":
                expect(page.locator(".text-size-panel output")).to_have_text("130%")
            if item == "investigation":
                expect(page.locator(".investigation-links")).to_be_visible()
        page.locator('[data-appearance="layout"]').select_option("spread")
        page.locator("#preset-name").fill("Evening")
        page.locator("[data-save-preset]").click()
        expect(mode).to_have_value("saved-0")
        snap("settings")
        page.keyboard.press("Escape")
        expect(text.locator(".book-leaf")).to_have_count(2)
        snap("spread")
        page.reload()
        expect(text.locator(".book-leaf")).to_have_count(2)
        button("Reading text size").click()
        expect(mode).to_have_value("saved-0")
        page.locator("[data-remove-preset]").click()
        page.locator("[data-reset-reading]").click()
        page.keyboard.press("Escape")
        expect(passage).to_have_attribute("data-page-key", key)
        button("Act").click()
        field = page.locator("#custom-action")
        expect(page.locator(".decision-duration").first).to_be_visible()
        field.fill("gate")
        expect(page.locator("#action-matches option").first).to_have_attribute("value", re.compile("gate"))
        field.press("1")
        expect(field).to_have_value("gate1")
        button("Live AI options").click()
        page.locator("#reader-ai-options input").check()
        page.keyboard.press("Escape")
        button("Review Live AI prompt").click()
        review = page.locator("dialog.decision-review[open]")
        expect(review).to_contain_text("gate1")
        expect(review).to_contain_text("€")
        page.keyboard.press("2")
        snap("prompt-confirmation")
        button("Cancel").click()
        expect(review).to_have_count(0)
        expect(button("Try action")).to_be_visible()
        expect(passage).to_have_attribute("data-page-key", key)
        page.reload()
        button("Resume draft").click()
        expect(field).to_have_value("gate1")
        expect(button("Try action")).to_be_visible()
        field.fill("")
        button("Act").click()
        expect(page.locator('[data-choice-key="1"]').first).to_be_in_viewport()
        page.keyboard.press("1")
        expect(passage).not_to_have_attribute("data-page-key", key)
        expect(heading).not_to_have_text(title)
        outcome = heading.inner_text()
        while page.locator("[data-before-arrival]").count():
            button("Next page").click()
        expect(button("What changed")).to_be_visible()
        button("What changed").click()
        expect(page.locator("#viewpoint-profile")).to_be_visible()
        snap("changes")
        button("Close character details").click()
        button("Journal").click()
        expect(page.locator(".chapter-checkpoints")).to_be_visible()
        button("Reconsider last decision").click()
        expect(page).not_to_have_url(original)
        expect(heading).to_have_text(title)
        page.goto(original)
        expect(heading).to_have_text(outcome)
        expect(button("Resume draft")).to_have_count(0)
        page.set_viewport_size({"width": 360, "height": 760})
        expect(weather).to_be_visible()
        snap("weather-phone")
        button("Menu").click()
        button("Illustration gallery").click()
        expect(gallery).to_be_visible()
        expect(page.locator(".navigation-toggle")).to_have_attribute("aria-expanded", "false")
        snap("gallery-phone")
        button("Close gallery").click()
        button("Menu").click()
        button("Reading text size").click()
        expect(mode).to_be_visible()
        snap("settings-phone")
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Supply a disposable local reader URL.")
    run(sys.argv[1].rstrip("/"))
    print("Reading modes, gallery, recap, drafts, prompt review, shortcuts and reconsideration passed.")
