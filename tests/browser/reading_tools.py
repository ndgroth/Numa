"""Reader controls against the disposable offline development library."""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import expect_centred, open_book_menu, open_more_tools, reach_scene, register_reader, show_actions, show_cast


def confirm_reading(page):
    gate = page.locator(".reading-confirmation")
    expect(gate.or_(page.locator(".reading-room"))).to_be_visible()
    if gate.is_visible():
        expect(page.locator("[data-paginate], #generation-explicit")).to_have_count(0)
        gate.get_by_role("button", name=re.compile(r"or older and want to read$")).click()


def check_gallery_filters(gallery, actor):
    gallery.get_by_label("Chapter").select_option(index=1)
    gallery.get_by_label("Order").select_option("Reading")
    search = gallery.locator("input[type=search]")
    search.fill(" ".join(reversed(actor.upper().split())))
    appearance = gallery.locator(".appearance-timeline")
    expect(appearance).to_contain_text(actor)
    search.fill("No such portrait in this scene")
    expect(gallery).to_contain_text("No loaded illustrations")
    gallery.get_by_role("button", name="Clear filters").click()
    photo = appearance.locator("img").first
    expect(photo).to_be_visible()
    url = photo.get_attribute("src")
    photo.dispatch_event("error")
    gallery.get_by_role("button", name=re.compile("^Retry image for")).click()
    expect(photo).to_have_attribute("src", url)
    photo.evaluate("img => img.decode()")


def check_generation(page, button, snap):
    """Only save preferences. Never submit an action with automatic AI enabled."""
    passage = page.locator("[data-paginate]")
    turn = passage.get_attribute("data-page-turn")
    field = page.locator("#custom-action")
    active = page.locator(".generation-active")
    panel = page.locator("#reader-ai-options")
    mode = panel.locator("#generation-mode")
    per_turn = panel.get_by_label("Per turn (€)")
    whole = panel.get_by_label("Whole reading (€)")

    open_more_tools(page)
    button("Live AI options").click()
    expect(mode).to_have_value("Authored")
    mode.select_option(label="Hybrid")
    expect(panel).to_contain_text("€0.00 spent or reserved")
    per_turn.fill("0")
    expect(button("Enable Hybrid")).to_be_disabled()
    per_turn.fill("0.25")
    whole.fill("100.01")
    expect(button("Enable Hybrid")).to_be_disabled()
    whole.fill("2.50")
    expect(button("Enable Hybrid")).to_be_enabled()
    page.keyboard.press("Escape")
    expect(active).to_have_count(0)
    open_more_tools(page)
    button("Live AI options").click()
    expect(mode).to_have_value("Authored")
    mode.select_option(label="Hybrid")
    per_turn.fill("0.25")
    whole.fill("2.50")
    button("Enable Hybrid").click()
    expect(active).to_contain_text("Hybrid · up to €0.25")
    expect(field).to_have_value("draft1")
    expect(passage).to_have_attribute("data-page-turn", turn)
    page.reload()
    confirm_reading(page)
    expect(active).to_contain_text("Hybrid · up to €0.25")
    active.click()
    expect(mode).to_have_value("Hybrid")
    expect(whole).to_have_value("2.50")
    mode.select_option(label="Fully dynamic")
    expect(panel).to_contain_text("without asking again")
    snap("dynamic")
    button("Enable Fully dynamic").click()
    expect(active).to_contain_text("Fully dynamic")
    page.set_viewport_size({"width": 360, "height": 760})
    button("Menu").click()
    open_more_tools(page)
    button("Live AI options").click()
    expect(mode).to_have_value("FullyDynamic")
    expect(panel.get_by_role("checkbox")).to_have_count(2)
    explicit = panel.get_by_role("switch", name="Explicit", exact=True)
    expect(explicit).not_to_be_checked()
    if not explicit.is_enabled():
        expect(panel.locator("#expansion-help")).to_contain_text("no passages approved")
    expect(button("Save spending limits")).to_be_disabled()
    whole.fill("1.50")
    expect(button("Save spending limits")).to_be_enabled()
    snap("generation-phone")
    key = passage.get_attribute("data-page-key")
    button("Save spending limits").click()
    expect(passage).not_to_have_attribute("data-page-key", key)
    expect(panel).to_be_hidden()
    active.click()
    expect(whole).to_have_value("1.50")
    button("Switch to Authored").click()
    expect(active).to_have_count(0)
    page.set_viewport_size({"width": 1440, "height": 900})
    page.reload()
    confirm_reading(page)
    expect(passage).to_have_attribute("data-page-turn", turn)
    open_more_tools(page)
    button("Live AI options").click()
    expect(mode).to_have_value("Authored")
    expect(panel.get_by_role("checkbox")).not_to_be_checked()
    page.keyboard.press("Escape")
    button("Resume draft").click()
    expect(field).to_have_value("draft1")


def run(base, generation_only=False):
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

        register_reader(page, base, "Modes")
        button("Start a new reading of Nika").click()
        confirm_reading(page)
        # The latest edition lists both Max and Max Morrow. The first is
        # the linked chapter route with the chapter plate and full narration.
        expect(page.locator(".persona-picker")).to_be_visible()
        show_cast(page)
        actor = "Max" if button("Max").count() else "Max Morrow"
        button(actor).click()
        if generation_only:
            show_actions(page)
            page.locator("#custom-action").fill("draft1")
            check_generation(page, button, snap)
            assert not errors, errors
            browser.close()
            return
        text = page.locator("[data-page-text]")
        passage = page.locator("[data-paginate]")
        expect(text.locator(".chapter-start")).to_be_visible()
        key = passage.get_attribute("data-page-key")
        original = page.url
        heading = page.locator(".reader-heading h1")
        title = heading.inner_text()
        expect(page.locator(".scene-details[open]")).to_have_count(0)
        expect(page.locator(".story-moment .time-of-day")).to_be_visible()
        expect(page.locator(".story-weather")).to_be_visible()
        expect(page.locator(".story-clock")).not_to_contain_text("00:00")
        expect(page.locator(".story-clock numa-story-time")).to_have_text(re.compile(r"^(Calendar|Day 1 · 12:30)$"))
        weather = page.locator(".story-weather")
        expect(weather.locator("[data-weather-now]")).to_have_attribute("data-weather-now", re.compile("^(cloudy|windy-clouds)$"))
        expect(weather.locator(".weather-divider")).to_have_text("/")
        expect(weather.locator("[data-weather-tomorrow]")).to_have_attribute("data-weather-tomorrow", "storm")
        expect(weather).not_to_contain_text("Cloudy")
        expect(weather).to_have_role("img")
        expect(weather).to_have_accessible_name(re.compile(r"Tomorrow · Thunderstorms"))
        weather.click()
        expect(page.locator("#weather-details")).to_have_count(0)
        assert passage.get_attribute("data-page-key") == key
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
        open_more_tools(page)
        button("Illustration gallery").click()
        gallery = page.locator("dialog.reader-gallery[open]")
        expect(gallery.locator(".scene-gallery img").first).to_be_visible()
        expect_centred(gallery)
        button("Character appearances").click()
        expect(gallery.locator(".appearance-timeline")).to_contain_text(actor)
        check_gallery_filters(gallery, actor)
        snap("appearance-history")
        page.mouse.click(4, 4)
        expect(gallery).to_have_count(0)
        open_book_menu(page)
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
                expect(page.locator("html")).to_have_attribute("data-shortcuts", "true")
        page.locator('[data-appearance="layout"]').select_option("spread")
        page.locator("#preset-name").fill("Evening")
        page.locator("[data-save-preset]").click()
        expect(mode).to_have_value("saved-0")
        snap("settings")
        page.keyboard.press("Escape")
        expect(text.locator(".book-leaf")).to_have_count(2)
        snap("spread")
        page.reload()
        confirm_reading(page)
        expect(text.locator(".book-leaf")).to_have_count(2)
        button("Reading text size").click()
        expect(mode).to_have_value("saved-0")
        page.locator("[data-remove-preset]").click()
        page.locator("[data-reset-reading]").click()
        page.keyboard.press("Escape")
        expect(passage).to_have_attribute("data-page-key", key)
        field = page.locator("#custom-action")
        show_actions(page)
        # A timed choice may be disclosed much later in a chapter.
        while not page.locator(".decision-duration:visible").count() and page.locator("[data-next-page]").is_visible():
            page.locator("[data-close-choices]").click()
            expect(page.locator("[data-show-choices]")).to_be_visible()
            page.locator("[data-next-page]").click()
            show_actions(page)
        expect(page.locator(".decision-duration:visible").first).to_be_visible()
        match = "Karla" if actor == "Max" else "gate"
        field.fill(match)
        expect(page.locator("#action-matches option").first).to_have_attribute("value", re.compile(match))
        field.fill("draft")
        field.press("1")
        expect(field).to_have_value("draft1")
        open_more_tools(page)
        button("Live AI options").click()
        page.locator("#reader-ai-options input").check()
        page.keyboard.press("Escape")
        button("Review Live AI prompt").click()
        review = page.locator("dialog.decision-review[open]")
        expect(review).to_contain_text("draft1")
        expect(review).to_contain_text("€")
        page.keyboard.press("2")
        snap("prompt-confirmation")
        expect_centred(review)
        page.mouse.click(4, 4)
        expect(review).to_have_count(0)
        expect(field).to_have_value("draft1")
        expect(button("Try action")).to_be_visible()
        expect(passage).to_have_attribute("data-page-key", key)
        check_generation(page, button, snap)
        key = passage.get_attribute("data-page-key")
        expect(button("Try action")).to_be_visible()
        field.fill("")
        # Number shortcuts require a visible choice and focus outside the input.
        # Select a timed action, as an ordinary continuation need not change
        # anything observable in the character profile.
        first = page.locator("#reader-choices .choice[data-choice-key]:visible:has(.decision-duration)").first
        previous_turn = int(passage.get_attribute("data-page-turn"))
        before = text.text_content()
        first.focus()
        expect(first).to_be_in_viewport()
        page.keyboard.press(first.get_attribute("data-choice-key"))
        expect(passage).not_to_have_attribute("data-page-key", key)
        # A decision within a chapter can keep the title unchanged.
        expect(passage).to_have_attribute("data-page-turn", str(previous_turn + 1))
        reach_scene(page)
        expect(text).not_to_have_text(before)
        outcome = heading.inner_text()
        expect(button("What changed")).to_be_visible()
        button("What changed").click()
        expect(page.locator("#viewpoint-profile")).to_be_visible()
        snap("changes")
        button("Close character details").click()
        open_book_menu(page)
        button("Journal").click()
        expect(page.locator(".chapter-checkpoints")).to_be_visible()
        open_more_tools(page)
        button("Reconsider last decision").click()
        expect(page).not_to_have_url(original)
        confirm_reading(page)
        expect(heading).to_have_text(title)
        page.goto(original)
        confirm_reading(page)
        expect(heading).to_have_text(outcome, use_inner_text=True)
        expect(button("Resume draft")).to_have_count(0)
        page.set_viewport_size({"width": 360, "height": 760})
        expect(page.locator(".story-moment .time-of-day")).to_be_visible()
        expect(weather).to_be_visible()
        snap("weather-phone")
        button("Menu").click()
        open_more_tools(page)
        button("Illustration gallery").click()
        expect(gallery).to_be_visible()
        expect(page.locator(".navigation-toggle")).to_have_attribute("aria-expanded", "false")
        snap("gallery-phone")
        button("Close gallery").click()
        button("Reading text size").click()
        expect(mode).to_be_visible()
        snap("settings-phone")
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    generation_only = len(sys.argv) == 3 and sys.argv[2] == "--generation"
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 or generation_only else None
    if not origin or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Supply a disposable local reader URL and optionally --generation.")
    run(sys.argv[1].rstrip("/"), generation_only)
    print("Generation settings and draft retention passed." if generation_only else
          "Reading modes, generation, gallery, recap, drafts, prompt review, shortcuts and reconsideration passed.")
