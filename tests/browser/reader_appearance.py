"""Run with a disposable loopback Numa reader seeded with Nika and Playwright Chromium installed.

Usage: python tests/browser/reader_appearance.py http://127.0.0.1:16684
The check creates one fixture account and one reading in the test database.
Set NUMA_TEST_PROMOTION_CODE if the seeded edition requires a promotion code.
"""

import re
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from reading_tools import confirm_reading
from disposable_readers import DisposableReaders
from first_reader import (LAPTOP, PHONE, VIEWPORTS, activate, check_reading_settings, credentials, expect_centred, expect_light, fits,
                          open_book_menu, register_reader, show_cast)


def check_settings(page):
    dialog = page.get_by_role("dialog", name="Settings", exact=True)
    expect_centred(dialog)
    expect(dialog).to_have_css("color-scheme", "dark")
    expect(page.get_by_role("heading", name="Settings", exact=True)).to_be_visible()
    expect(page.get_by_role("button", name="Reading appearance", exact=True)).to_be_visible()
    expect(page.locator("#reader-country")).to_be_enabled()
    expect(page.get_by_text("Colour theme", exact=True)).to_have_count(0)
    expect(page.locator('[name="reader-theme"], .theme-options')).to_have_count(0)
    expect_light(page)
    fits(page)


def check_settings_popup(page):
    original = page.url
    settings = page.get_by_role("button", name="Settings", exact=True)
    popup = page.get_by_role("dialog", name="Settings", exact=True)
    for action in ("close", "backdrop", "appearance"):
        activate(page, settings)
        check_settings(page)
        expect(page).to_have_url(original)
        if action == "close":
            popup.get_by_role("button", name="Close settings").click()
        elif action == "backdrop":
            page.touchscreen.tap(4, 4)
        else:
            activate(page, popup.get_by_role("button", name="Reading appearance"))
            expect_centred(page.locator("#reading-text-size"))
            expect(page.locator("#reader-mode")).to_be_focused()
            widths = page.locator(".appearance-group").evaluate_all("groups => groups.map(e => e.offsetLeft)")
            assert len(widths) == 2 and (widths[0] != widths[1]) == (page.viewport_size["width"] >= 800)
            assert page.locator("#reading-text-size").evaluate("panel => panel.scrollWidth <= panel.clientWidth")
            page.keyboard.press("Escape")
        expect(popup).to_have_count(0)
        expect(page).to_have_url(original)


def check_uploads(page, signed_in=False):
    original = page.url
    history = page.evaluate("window.history.length")
    menu = page.locator("#numa-account")
    for from_profile in [False, True]:
        if from_profile:
            page.get_by_role("button", name="Manage account").click()
        container = menu if from_profile else page.locator(".destinations")
        uploads = container.get_by_role("link", name="My uploads", exact=True)
        if from_profile and page.viewport_size == LAPTOP:
            before = page.context.pages
            uploads.click(modifiers=["Control"])
            uploads.click(button="middle")
            for event in ("contextmenu", "dragstart"):
                assert uploads.evaluate("""(link, type) => !link.dispatchEvent(
                    new MouseEvent(type, {bubbles:true, cancelable:true}))""", event)
            expect(page).to_have_url(original)
            assert page.context.pages == before
            expect(menu).to_be_visible()
        activate(page, uploads)
        expect(menu).to_be_hidden()
        expect(page.get_by_role("heading", name="My uploads", exact=True)).to_be_visible()
        expect(page.locator("main")).to_have_css("background-color", "rgba(0, 0, 0, 0)")
        if signed_in:
            expect(page.get_by_role("button", name="Browse free books")).to_be_visible()
            expect(page.locator('input[name="pdf"]')).to_be_visible()
            manuscript = page.get_by_role("region", name="Add a manuscript")
            assets = page.get_by_role("region", name="Cast and artwork")
            for panel in (manuscript, assets):
                expect(panel).to_be_visible()
                expect(panel).to_have_css("color-scheme", "dark")
            # Keep the manuscript first when the two panels stack on a phone.
            if page.viewport_size == PHONE:
                assert assets.bounding_box()["y"] >= manuscript.bounding_box()["y"] + manuscript.bounding_box()["height"]
            else:
                assert assets.bounding_box()["y"] == manuscript.bounding_box()["y"]
            if not from_profile:
                title = page.locator('input[name="title"]')
                title.fill("The crossing")
                activate(page, page.get_by_role("button", name="Browse free books"))
                expect(page.locator('.free-books input[type=search]').first).to_be_visible()
                expect(manuscript).to_be_hidden()
                activate(page, page.get_by_role("button", name="My PDF"))
                expect(title).to_have_value("The crossing")
                title.clear()
        else:
            expect(page.get_by_role("link", name="Sign in", exact=True)).to_have_attribute("href", "/account/sign-in?next=uploads")
            expect(page.locator('input[name="pdf"]')).to_have_count(0)
        fits(page)
        if not from_profile:
            activate(page, page.get_by_role("button", name="Settings", exact=True))
            check_settings(page)
            page.keyboard.press("Escape")
            expect(page.locator("dialog.settings-dialog")).to_have_count(0)
        assert page.evaluate("window.history.length") == history
        activate(page, page.locator(".destinations").get_by_role("link", name="Library", exact=True))
        expect(page).to_have_url(original)
        assert page.evaluate("window.history.length") == history
        expect(page.get_by_role("dialog", name="Settings", exact=True)).to_have_count(0)
        fits(page)


def check_profile(page, signed_in=False):
    original = page.url
    profile = page.get_by_role("button", name="Manage account", exact=True)
    menu = page.locator("#numa-account")
    panel = page.locator("#reading-text-size")
    settings = page.get_by_role("button", name="Settings", exact=True)
    account = page.get_by_role("dialog", name="Your account")
    box = settings.bounding_box()
    over_settings = (box["x"] + box["width"] / 2, box["y"] + box["height"] / 2)

    # Tapping the dimmed Settings button must only dismiss the menu.
    profile.click()
    expect_centred(menu)
    expect(menu).to_have_css("color-scheme", "dark")
    page.touchscreen.tap(*over_settings)
    expect(menu).to_be_hidden()
    expect(page.get_by_role("dialog", name="Settings", exact=True)).to_have_count(0)
    expect(page).to_have_url(original)

    for from_details in ([False, True] if signed_in else [False]):
        activate(page, profile)
        expect_centred(menu)
        if from_details:
            menu.get_by_role("button", name="Account details").click()
            expect_centred(account)
            expect(account).to_have_css("color-scheme", "dark")
        activate(page, page.get_by_role("button", name="Appearance settings", exact=True))
        expect_centred(panel)
        expect(panel).to_have_css("color-scheme", "dark")
        expect(menu).to_be_hidden()
        expect(account).to_have_count(0)
        expect(panel.locator("#reader-mode")).to_be_focused()
        # On narrow layouts the second row of tabs is under the wider appearance panel.
        if page.viewport_size["width"] < 1000:
            page.touchscreen.tap(4, 4)
        else:
            page.mouse.click(*over_settings)
        expect(panel).to_be_hidden()
        expect(page).to_have_url(original)

    profile.click()
    menu.get_by_role("button", name="Give feedback on Numa").click()
    feedback = page.get_by_role("dialog", name="Feedback on Numa")
    expect_centred(feedback)
    expect(feedback).to_have_css("color-scheme", "dark")
    feedback.locator("textarea").fill("Unsaved feedback")
    feedback.get_by_role("heading").click()
    expect(feedback).to_be_visible()
    page.touchscreen.tap(4, 4)
    expect(feedback).to_have_count(0)
    expect(page).to_have_url(original)
    profile.click()
    menu.get_by_role("button", name="Give feedback on Numa").click()
    expect(feedback.locator("textarea")).to_have_value("")
    feedback.get_by_role("button", name="Cancel", exact=True).click()
    expect(feedback).to_have_count(0)


def check_popup_backdrops(page):
    page.get_by_role("button", name=re.compile(r"^About Max(?: Morrow)?$")).first.click()
    profile = page.locator("dialog.character-profile")
    expect_centred(profile)
    backdrop = "node => getComputedStyle(node, '::backdrop').backgroundColor"
    colour = profile.evaluate(backdrop)
    assert colour != "rgba(0, 0, 0, 0)"
    page.mouse.click(4, 4)
    expect(profile).to_have_count(0)
    expect(page.locator("dialog.viewpoint-entry")).to_be_visible()


def check_reading_panel(page):
    page.get_by_role("button", name="Reading text size", exact=True).click()
    panel = page.locator("#reading-text-size:popover-open")
    expect(panel).to_be_visible()
    assert panel.evaluate("""node => {
        const rect = node.getBoundingClientRect();
        return getComputedStyle(node, '::backdrop').backgroundColor !== 'rgba(0, 0, 0, 0)' &&
            rect.left >= 0 && rect.top >= 0 && rect.right <= innerWidth && rect.bottom <= innerHeight;
    }""")
    page.keyboard.press("Escape")
    expect(panel).to_have_count(0)


def check_map_navigation(page):
    canvas = page.locator(".geography-canvas")
    canvas.scroll_into_view_if_needed()
    bounds = canvas.bounding_box()
    here = canvas.locator('.geography-marker[data-state="here"]')
    destination = canvas.get_by_role("button", name=re.compile(r"^East Head granite posts,"))
    destination.hover()
    expect(canvas.get_by_role("tooltip", name=re.compile(r"^East Head granite posts · landmark"))).to_be_visible()
    expect(page.get_by_role("combobox", name="Destination", exact=True)).to_have_value("reich-estate")

    x = bounds["x"] + bounds["width"] * .25
    top = bounds["y"] + bounds["height"] * .15
    bottom = bounds["y"] + bounds["height"] * .85
    expect(here).to_be_in_viewport()
    for start, finish, visible in [(top, bottom, False), (bottom, top, True)]:
        page.mouse.move(x, start)
        page.mouse.down()
        page.mouse.move(x, finish, steps=12)
        # A pause before release lets the drag settle without a fling.
        page.wait_for_timeout(120)
        page.mouse.up()
        if visible:
            expect(here).to_be_in_viewport()
        else:
            expect(here).not_to_be_in_viewport()
    here.hover()
    expect(canvas.get_by_role("tooltip", name=re.compile(r"^Reich mansion gates · estate"))).to_be_visible()

    tile = canvas.locator(".leaflet-tile").first
    zoom = int(tile.get_attribute("src").split("/")[-3])
    page.mouse.wheel(0, -120)
    expect(canvas.locator(f'.leaflet-tile[src*="tile.openstreetmap.org/{zoom + 1}/"]').first).to_be_attached()
    # Leaflet requests new tiles before its animated zoom has settled.
    expect(canvas.locator(".leaflet-map-pane")).not_to_have_class(re.compile(r"\bleaflet-zoom-anim\b"))


def check_unknown_marker(page):
    canvas = page.locator(".geography-canvas")
    canvas.scroll_into_view_if_needed()
    markers = canvas.get_by_role("button", name="Unknown", exact=True)
    expect(markers.first).to_be_attached()
    index = markers.evaluate_all("""markers => {
        const map = markers[0].closest('.geography-canvas').getBoundingClientRect();
        return markers.findIndex(marker => {
            const box = marker.getBoundingClientRect();
            const x = box.left + box.width / 2;
            const y = box.top + box.height / 2;
            return x > map.left && x < map.right && y > map.top && y < map.bottom &&
                marker.contains(document.elementFromPoint(x, y));
        });
    }""")
    assert index >= 0
    unknown = markers.nth(index)
    expect(unknown).to_have_text("?")
    unknown.hover()
    expect(canvas.get_by_role("tooltip", name="Unknown", exact=True)).to_be_visible()
    unknown.click()
    expect(page.get_by_role("combobox", name="Destination", exact=True)).to_have_value("reich-estate")
    expect(page.locator(".geography-trip")).to_have_count(0)
    expect(canvas.locator(".leaflet-popup-content")).to_contain_text("Undiscovered place")
    canvas.locator(".leaflet-popup-close-button").click()


def check_map(page):
    page.route("https://tile.openstreetmap.org/**", lambda route: route.abort())
    open_book_menu(page)
    page.get_by_role("button", name="Map", exact=True).click()
    expect(page.locator(".reading-room")).to_have_attribute("data-panel", "Map")
    expect(page.get_by_role("dialog", name="Story map")).to_be_visible()
    expect(page.get_by_role("region", name="Story geography")).to_be_visible()
    tile_pane = page.locator(".geography-canvas .leaflet-tile-pane")
    expect(tile_pane).to_be_attached()
    expect(tile_pane).not_to_have_css("filter", "none")
    revision = page.locator(".reading-room").get_attribute("data-revision")
    map_url = page.url
    check_unknown_marker(page)
    expect(page).to_have_url(map_url)
    canvas = page.locator(".geography-canvas")
    named_paths = {
        canvas.get_by_role("button", name=re.compile(f"^{name},")).locator("svg path").get_attribute("d")
        for name in ("East Head granite posts", "Breakwater view", "Harbour wharf and ice house")
    }
    assert len(named_paths) == 3
    states = ("here", "available", "no-route")
    state_colours = {
        canvas.locator(f'.geography-marker[data-state="{state}"]').first.evaluate(
            "node => getComputedStyle(node).backgroundColor"
        ) for state in states
    }
    assert len(state_colours) == len(states)
    check_map_navigation(page)
    page.get_by_role("combobox", name="Destination", exact=True).select_option("granite-posts")
    route = page.locator(".geography-route")
    expect(route).to_have_attribute("d", re.compile(r"^M.+L"))
    expect(route).not_to_have_css("stroke", "none")
    expect(page.locator(".reading-room")).to_have_attribute("data-revision", revision)
    expect(page.get_by_role("combobox", name="Destination", exact=True)).to_have_value("granite-posts")
    page.get_by_role("button", name="Close map", exact=True).click()
    expect(page.locator(".reading-room")).to_have_attribute("data-panel", "Read")


def check_map_return(page):
    root = page.locator("[data-paginate]")
    key = root.get_attribute("data-page-key")
    navigation = page.get_by_role("navigation", name="Reading tools")
    for size in VIEWPORTS:
        page.set_viewport_size(size)
        next_page = page.get_by_role("button", name="Next page", exact=True)
        activate(page, next_page)
        expect(root).not_to_have_attribute("data-sound-start", "0")
        word = int(root.get_attribute("data-sound-start"))
        check_reading_settings(page)
        # Navigation popovers follow their rail trigger. Only the map itself centres.
        menu = open_book_menu(page)
        expect(menu).to_have_attribute("data-anchored", "")
        assert menu.evaluate("""node => {
            const panel = node.getBoundingClientRect();
            const trigger = document.querySelector("[data-book-menu]").getBoundingClientRect();
            return panel.top >= trigger.bottom && panel.left >= 0 && panel.right <= innerWidth &&
                panel.bottom <= innerHeight;
        }""")
        activate(page, navigation.get_by_role("button", name="Map", exact=True))
        geography = page.get_by_role("region", name="Story geography")
        expect(page.locator(".reading-room")).to_have_attribute("data-panel", "Map")
        expect(geography).to_be_visible()
        destination = geography.get_by_role("combobox", name="Destination", exact=True)
        expect(destination).to_have_value("reich-estate")
        assert 'combobox "Destination"' in geography.aria_snapshot()
        fits(page)
        expect_centred(page.get_by_role("dialog", name="Story map"))
        if size == PHONE:
            page.touchscreen.tap(4, 4)
        else:
            page.keyboard.press("Escape")
        expect(page.locator(".reading-room")).to_have_attribute("data-panel", "Read")
        expect(root.locator("[data-page-text]")).to_be_visible()
        expect(root).to_have_attribute("data-page-key", key)
        assert int(root.get_attribute("data-sound-start")) <= word < int(root.get_attribute("data-sound-end")), size
        activate(page, page.get_by_role("button", name="Previous page", exact=True))
        expect(root).to_have_attribute("data-sound-start", "0")
    page.set_viewport_size(LAPTOP)


def run(base):
    with sync_playwright() as pw, pw.chromium.launch() as browser, DisposableReaders() as readers:
        first = browser.new_page(viewport=LAPTOP, has_touch=True, color_scheme="dark")
        errors = []
        first.on("pageerror", lambda error: errors.append(str(error)))
        first.goto(f"{base}/settings")
        check_settings(first)
        # A retired preference and the device's dark mode must not affect the shell.
        first.evaluate("localStorage.setItem('numa.theme', 'dark')")
        first.reload()
        check_settings(first)
        first.keyboard.press("Escape")
        expect(first).to_have_url(f"{base}/bookshelf")
        expect(first.locator("dialog.settings-dialog")).to_have_count(0)
        expect(first.get_by_role("heading", name="Your bookshelf")).to_be_visible()
        expect_light(first)
        # In a fresh tab, leaving direct Settings and using the navigation
        # bar or account menu must retain a single reader history entry.
        assert not first.evaluate("navigation.canGoBack || navigation.canGoForward")
        first.locator("#book-search").fill("Nika")
        check_settings_popup(first)
        expect(first.locator("#book-search")).to_have_value("Nika")
        check_uploads(first)
        assert not first.evaluate("navigation.canGoBack || navigation.canGoForward")
        check_profile(first)

        email, password = register_reader(first, base, "Appearance", readers)
        check_profile(first, signed_in=True)
        check_uploads(first, signed_in=True)
        first.get_by_role("button", name="Settings", exact=True).click()
        check_settings(first)
        expect(first.locator("#reader-country")).to_have_value("FR")
        first.locator("#reader-country").select_option("US")
        expect(first.get_by_role("status").filter(has_text="Country saved to your account.")).to_be_visible()
        first.keyboard.press("Escape")
        expect(first.get_by_role("article", name="Nika", exact=True).locator(".cover-age.us")).to_be_visible()

        second = browser.new_page(viewport=PHONE, is_mobile=True, has_touch=True)
        second.on("pageerror", lambda error: errors.append(str(error)))
        second.goto(f"{base}/settings")
        check_settings(second)
        second.evaluate("localStorage.setItem('numa.theme', 'low-light')")
        second.keyboard.press("Escape")
        expect(second).to_have_url(f"{base}/bookshelf")
        expect(second.locator("dialog.settings-dialog")).to_have_count(0)
        second.get_by_role("link", name="My uploads", exact=True).tap()
        second.get_by_role("link", name="Sign in", exact=True).tap()
        expect_light(second)
        credentials(second, email, password)
        second.get_by_role("button", name="Sign in", exact=True).click()
        expect(second).to_have_url(f"{base}/uploads")
        expect(second.locator('input[name="pdf"]')).to_be_visible()
        second.get_by_role("link", name="Library", exact=True).tap()
        expect(second).to_have_url(f"{base}/bookshelf")
        check_profile(second, signed_in=True)
        check_settings_popup(second)
        check_uploads(second, signed_in=True)
        second.get_by_role("button", name="Settings", exact=True).click()
        check_settings(second)
        expect(second.locator("#reader-country")).to_have_value("US")

        first.goto(f"{base}/bookshelf")
        history = first.evaluate("window.history.length")
        first.get_by_role("button", name="Start a new reading of Nika", exact=True).click()
        confirm_reading(first)
        assert first.evaluate("window.history.length") == history
        expect(first.get_by_role("article", name="Story text")).to_be_visible()
        expect(first.locator(".reader-heading")).to_contain_text("Nika")
        show_cast(first)
        check_popup_backdrops(first)
        activate(first, first.locator(".opening-lead"))
        expect(first.locator(".persona-picker")).to_have_count(0)
        check_reading_panel(first)
        passage_url = first.url
        for key in ("BrowserBack", "BrowserForward"):
            assert first.evaluate("""key => !document.activeElement.dispatchEvent(new KeyboardEvent(
                "keydown", {key, bubbles:true, cancelable:true}))""", key)
        first.keyboard.press("Alt+ArrowLeft")
        first.keyboard.press("Alt+ArrowRight")
        expect(first).to_have_url(passage_url)
        # Recent editions can illustrate the chapter with an inset alone.
        expect(first.locator(".scene-plate, [data-page-text] .passage-inset").first).to_be_visible()
        if first.locator(".scene-plate").is_visible():
            expect(first.locator(".scene-plate")).to_have_css("border-style", "none")
            expect(first.locator(".scene-plate img")).not_to_have_css("box-shadow", "none")
        check_map(first)
        check_map_return(first)
        open_book_menu(first)
        first.get_by_role("button", name="Manage account").click()
        first.get_by_role("link", name="Sign out", exact=True).click()
        expect(first.get_by_role("heading", name="Sign out", exact=True)).to_be_visible()
        expect_light(first)
        first.get_by_role("button", name="Sign out", exact=True).click()
        expect(first.get_by_role("heading", name="Your bookshelf")).to_be_visible()
        expect_light(first)
        assert not errors, errors


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Passed standard light appearance, account settings, popups and Nika map navigation.")
