"""Reader controls against the disposable offline development library."""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from disposable_readers import DisposableReaders
from first_reader import expect_centred, open_book_menu, open_more_tools, reach_scene, register_reader, show_actions, show_cast


def skip_reading_intro(page):
    # The reader is mounted underneath. Check and click in one step in case
    # the last teaser finishes while the test is waiting for the reader.
    intro = page.locator("dialog.reading-intro[open]")
    intro.get_by_role("button", name="Skip", exact=True).evaluate_all("buttons => buttons[0]?.click()")
    expect(intro).to_have_count(0)


def confirm_reading(page, *, expect_intro=None):
    gate = page.locator(".reading-confirmation")
    expect(gate.or_(page.locator(".reading-room"))).to_be_visible()
    if gate.is_visible():
        expect(page.locator("[data-paginate], #generation-explicit, dialog.reading-intro[open]")).to_have_count(0)
        gate.get_by_role("button", name=re.compile(r"or older and want to read$")).click()
        expect(gate).to_have_count(0, timeout=15000)
        # A new reading now starts the fade over the original shelf. Wait for
        # that handoff before trying to skip a film that hasn't opened yet.
        page.wait_for_url("**/read/*", timeout=15000)
    if expect_intro is not None:
        expect(page.locator("dialog.reading-intro[open]")).to_have_count(int(expect_intro))
    skip_reading_intro(page)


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

    menu = open_book_menu(page)
    menu.get_by_role("button", name="Settings", exact=True).click()
    settings = page.get_by_role("dialog", name="Settings", exact=True)
    settings.get_by_role("button", name="Live AI options").press("Enter")
    expect(settings).to_be_hidden()
    expect_centred(panel)
    expect(mode).to_have_value("Authored")
    mode.select_option(label="Hybrid")
    expect(panel).to_contain_text("€0.00 spent or reserved")
    models = panel.get_by_role("combobox", name="Writing model")
    expect(models).to_have_value("")
    expect(panel.locator("#generation-review, #generation-prepare, #generation-profiles, #generation-reconcile")).to_have_count(0)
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
    expect(models).to_be_enabled()
    if models.locator('option[value="local"]:enabled').count():
        models.select_option("local")
        expect(panel.locator("#generation-prepare")).to_be_checked()
        expect(panel.locator("#generation-review")).not_to_be_checked()
        expect(panel.locator("#generation-reconcile")).not_to_be_checked()
        expect(panel.locator("#generation-explicit, .generation-limits")).to_have_count(0)
        panel.locator("#generation-prepare").uncheck()
        button("Save Live AI settings").click()
        expect(active).to_contain_text("Local · no credits")
        page.reload()
        confirm_reading(page)
        active.click()
        expect(models).to_have_value("local")
        expect(panel.locator("#generation-prepare")).not_to_be_checked()
        expect(panel.locator("#generation-review")).not_to_be_checked()
    button("Switch to Authored").click()
    expect(active).to_have_count(0)
    page.set_viewport_size({"width": 1440, "height": 900})
    page.reload()
    confirm_reading(page)
    expect(passage).to_have_attribute("data-page-turn", turn)
    expect(page.locator("[data-action-next]")).to_be_hidden()
    open_more_tools(page)
    button("Live AI options").click()
    expect(mode).to_have_value("Authored")
    expect(panel.get_by_role("checkbox")).not_to_be_checked()
    page.keyboard.press("Escape")
    open_book_menu(page)
    button("Resume draft").click()
    expect(field).to_have_value("draft1")


def run(base, generation_only=False):
    with sync_playwright() as pw, pw.chromium.launch() as browser, DisposableReaders() as readers:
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

        register_reader(page, base, "Modes", readers)
        button("Start a new reading of Nika").click()
        confirm_reading(page)
        # The latest edition lists both Max and Max Morrow. The first is
        # the linked chapter route with the chapter plate and full narration.
        expect(page.locator(".persona-picker")).to_be_visible()
        show_cast(page)
        actor = "Max"
        button(actor).click()
        if generation_only:
            show_actions(page)
            page.locator("#custom-action").fill("draft1")
            check_generation(page, button, snap)
            assert not errors, errors
            return
        text = page.locator("[data-page-text]")
        passage = page.locator("[data-paginate]")
        expect(text.locator(".chapter-start")).to_be_visible()
        key = passage.get_attribute("data-page-key")
        original = page.url
        heading = page.locator(".reader-heading h1")
        title = heading.inner_text()
        context = page.locator(".viewpoint-context")
        expect(context.locator(".viewpoint-name")).to_have_text(actor)
        expect(context.locator(".scene-details, .scene-location, .story-clock details")).to_have_count(0)
        expect(context.locator(".story-moment .time-of-day")).to_be_visible()
        clock = context.locator(".story-clock numa-story-time")
        expect(clock).to_be_visible()
        expect(clock).to_have_text("Day 1 · 12:30")
        weather = context.locator(".story-weather:visible")
        expect(weather).to_be_visible()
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
        next_action = page.locator("[data-action-next]")
        field.fill("draft")
        field.press("1")
        field.press("Enter")
        expect(field).to_have_value("draft1")
        expect(field).to_have_attribute("data-action-selected", "true")
        expect(next_action).to_be_visible()
        expect(passage).to_have_attribute("data-page-key", key)
        open_more_tools(page)
        button("Live AI options").click()
        page.locator("#reader-ai-options .generation-once input").check()
        page.keyboard.press("Escape")
        next_action.click()
        review = page.locator("dialog.decision-review[open]")
        expect(review).to_contain_text("draft1")
        expect(review).to_contain_text("€")
        page.keyboard.press("2")
        snap("prompt-confirmation")
        expect_centred(review)
        page.mouse.click(4, 4)
        expect(review).to_have_count(0)
        expect(field).to_have_value("draft1")
        expect(next_action).to_be_enabled()
        expect(passage).to_have_attribute("data-page-key", key)
        check_generation(page, button, snap)
        key = passage.get_attribute("data-page-key")
        expect(next_action).to_be_enabled()
        field.fill("")
        expect(next_action).to_be_hidden()
        # Number shortcuts require a visible choice and focus outside the input.
        # Select a timed action, as an ordinary continuation need not change
        # anything observable in the character profile.
        first = page.locator('#reader-choices .choice[data-choice-key][aria-keyshortcuts][aria-description*=" min"]:visible').first
        previous_turn = int(passage.get_attribute("data-page-turn"))
        # A timed choice may be disclosed much later in a chapter.
        for _ in range(80):
            if first.is_visible() or not page.locator("[data-next-page]").is_visible():
                break
            position = page.locator("[data-page-position]")
            previous_page = position.inner_text()
            page.locator("[data-next-page]").click()
            expect(position).not_to_have_text(previous_page)
            show_actions(page)
        before = text.text_content()
        first.scroll_into_view_if_needed()
        first.focus()
        expect(first).to_be_in_viewport()
        shortcut = first.get_attribute("data-choice-key")
        expect(first).to_have_attribute("aria-keyshortcuts", shortcut)
        expect(first).to_have_text(first.get_attribute("aria-label"), use_inner_text=True)
        page.keyboard.press(shortcut)
        expect(first).to_have_attribute("aria-pressed", "true")
        expect(field).to_have_attribute("data-action-selected", "false")
        expect(passage).to_have_attribute("data-page-turn", str(previous_turn))
        next_action.click()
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


if __name__ == "__main__":
    generation_only = len(sys.argv) == 3 and sys.argv[2] == "--generation"
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 or generation_only else None
    if not origin or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Supply a disposable local reader URL and optionally --generation.")
    run(sys.argv[1].rstrip("/"), generation_only)
    print("Generation settings and draft retention passed." if generation_only else
          "Reading modes, generation, gallery, recap, drafts, prompt review, shortcuts and reconsideration passed.")
