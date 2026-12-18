"""Run with a disposable loopback Numa reader seeded with Gold Rush and Playwright Chromium installed.

Usage: python tests/browser/reader_themes.py http://127.0.0.1:16684
The check creates one fixture account and one reading in the test database.
Set NUMA_THEME_TEST_PROMOTION_CODE if the seeded edition requires a promotion code.
"""

import os
import re
import sys
from urllib.parse import urlsplit
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright
from first_reader import LAPTOP, PHONE, VIEWPORTS, activate, credentials, fits


THEMES = {
    "light": "Light",
    "dark": "Dark",
    "intimate-dark": "Intimate dark",
    "low-light": "Low light",
    "erotic": "Erotic novels",
    "dark-femdom": "Dark femdom",
}


def radio(page, theme):
    return page.locator(".theme-option").filter(
        has=page.get_by_text(THEMES[theme], exact=True)
    ).get_by_role("radio")


def expect_theme(page, theme):
    expect(page.locator("html")).to_have_attribute("data-theme", theme)


def select_theme(page, theme, saved_to):
    option = radio(page, theme)
    expect(option).to_be_enabled()
    option.press("Space")
    expect(page.get_by_text(f"Theme saved {saved_to}.", exact=True)).to_be_visible()
    expect(option).to_be_checked()
    expect_theme(page, theme)


def check_popup_themes(page):
    initial = page.evaluate("numaTheme.get()")
    colours = {}
    try:
        for theme in THEMES:
            page.evaluate("theme => numaTheme.apply(theme, false)", theme)
            page.get_by_role("button", name=re.compile(r"^About Max(?: Morrow)?$")).first.click()
            profile = page.locator("dialog.character-profile")
            expect(profile).to_be_visible()
            backdrop = "node => getComputedStyle(node, '::backdrop').backgroundColor"
            colours[theme] = profile.evaluate(backdrop)
            page.keyboard.press("Escape")
            expect(profile).to_have_count(0)
            page.get_by_role("button", name="Reading text size", exact=True).click()
            panel = page.locator("#reading-text-size:popover-open")
            expect(panel).to_be_visible()
            assert panel.evaluate(backdrop) == colours[theme], theme
            page.keyboard.press("Escape")
            expect(panel).to_have_count(0)
        assert len(set(colours.values())) == len(THEMES), colours
    finally:
        page.evaluate("theme => numaTheme.apply(theme, false)", initial)


def check_map_navigation(page):
    canvas = page.locator(".geography-canvas")
    canvas.scroll_into_view_if_needed()
    bounds = canvas.bounding_box()
    here = canvas.locator('.geography-marker[data-state="here"]')
    destination = canvas.get_by_role("button", name=re.compile(r"^East Head granite posts,"))
    destination.hover()
    expect(canvas.get_by_role("tooltip", name=re.compile(r"^East Head granite posts · landmark"))).to_be_visible()
    expect(page.get_by_label("Destination")).to_have_value("reich-estate")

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
    expect(page.get_by_label("Destination")).to_have_value("reich-estate")
    expect(page.locator(".geography-trip")).to_have_count(0)


def check_map_themes(page):
    page.route("https://tile.openstreetmap.org/**", lambda route: route.abort())
    page.get_by_role("button", name="Map", exact=True).click()
    tile_pane = page.locator(".geography-canvas .leaflet-tile-pane")
    expect(tile_pane).to_be_attached()
    revision = page.locator(".reading-room").get_attribute("data-revision")
    check_unknown_marker(page)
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
    page.get_by_label("Destination").select_option("granite-posts")
    route = page.locator(".geography-route")
    expect(route).to_have_attribute("d", re.compile(r"^M.+L"))
    marker = page.locator('.geography-marker[data-state="here"]')
    map_element = page.locator(".geography-canvas").element_handle()
    filters, route_colours, marker_colours = set(), set(), set()
    initial = page.evaluate("numaTheme.get()")
    try:
        for theme in THEMES:
            page.evaluate("theme => numaTheme.apply(theme, false)", theme)
            filters.add(tile_pane.evaluate("node => getComputedStyle(node).filter"))
            route_colours.add(route.evaluate("node => getComputedStyle(node).stroke"))
            marker_colours.add(marker.evaluate("node => getComputedStyle(node).backgroundColor"))
        assert len(filters) == len(route_colours) == len(marker_colours) == len(THEMES)
        assert "none" not in filters
        assert map_element.evaluate("node => node === document.querySelector('.geography-canvas')")
        expect(page.locator(".reading-room")).to_have_attribute("data-revision", revision)
        expect(page.get_by_label("Destination")).to_have_value("granite-posts")
    finally:
        page.evaluate("theme => numaTheme.apply(theme, false)", initial)
    page.get_by_role("button", name="Read", exact=True).click()


def check_map_return(page):
    root = page.locator("[data-paginate]")
    key = root.get_attribute("data-page-key")
    initial = page.evaluate("numaTheme.get()")
    navigation = page.get_by_role("navigation", name="Reading tools")
    for size, theme in zip(VIEWPORTS, ("light", "low-light", "dark-femdom")):
        page.set_viewport_size(size)
        next_page = page.get_by_role("button", name="Next page", exact=True)
        activate(page, next_page)
        expect(root).not_to_have_attribute("data-sound-start", "0")
        word = int(root.get_attribute("data-sound-start"))
        activate(page, navigation.get_by_role("button", name="Map", exact=True))
        geography = page.get_by_role("region", name="Story geography")
        expect(geography).to_be_visible()
        destination = geography.get_by_role("combobox", name="Destination")
        expect(destination).to_have_value("reich-estate")
        assert 'combobox "Destination"' in geography.aria_snapshot()
        page.evaluate("theme => numaTheme.apply(theme, false)", theme)
        expect_theme(page, theme)
        fits(page)
        activate(page, navigation.get_by_role("button", name="Read", exact=True))
        expect(root.locator("[data-page-text]")).to_be_visible()
        expect(root).to_have_attribute("data-page-key", key)
        assert int(root.get_attribute("data-sound-start")) <= word < int(root.get_attribute("data-sound-end")), size
        activate(page, page.get_by_role("button", name="Previous page", exact=True))
        expect(root).to_have_attribute("data-sound-start", "0")
    page.evaluate("theme => numaTheme.apply(theme, false)", initial)
    page.set_viewport_size(LAPTOP)


def run(base):
    email = f"theme-{uuid4().hex}@example.test"
    password = uuid4().hex
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        first = browser.new_page(viewport=LAPTOP, has_touch=True)
        errors = []
        first.on("pageerror", lambda error: errors.append(str(error)))
        first.goto(f"{base}/settings")
        expect(radio(first, "light")).to_be_checked()
        expect_theme(first, "light")
        backgrounds = {first.locator("body").evaluate("node => getComputedStyle(node).backgroundColor")}
        for theme in tuple(THEMES)[1:]:
            select_theme(first, theme, "in this browser")
            backgrounds.add(first.locator("body").evaluate("node => getComputedStyle(node).backgroundColor"))
        assert len(backgrounds) == len(THEMES), backgrounds
        first.reload()
        expect(radio(first, "dark-femdom")).to_be_checked()
        expect_theme(first, "dark-femdom")
        expect(first.locator("html")).to_have_css("color-scheme", "dark")
        expect(first.locator('[data-theme-preview="dark-femdom"]')).to_have_css(
            "background-color", first.locator("body").evaluate("node => getComputedStyle(node).backgroundColor")
        )
        first.get_by_role("link", name="Bookshelf", exact=True).click()
        expect(first.get_by_role("heading", name="Your bookshelf")).to_be_visible()
        expect_theme(first, "dark-femdom")
        first.get_by_role("link", name="Settings").click()
        select_theme(first, "erotic", "in this browser")

        first.goto(f"{base}/account/register")
        first.get_by_label("First and last name").fill("Theme Regression")
        credentials(first, email, password)
        first.get_by_label("Confirm password").fill(password)
        first.get_by_label("Country").select_option("FR")
        first.get_by_role("button", name="Create your account").click()
        first.get_by_role("button", name="Manage account").click()
        first.get_by_role("link", name="Appearance settings").click()
        expect(radio(first, "light")).to_be_checked()
        select_theme(first, "intimate-dark", "to your account")

        second = browser.new_page(viewport=PHONE, is_mobile=True,
                                  has_touch=True, device_scale_factor=1)
        second.on("pageerror", lambda error: errors.append(str(error)))
        second.goto(f"{base}/settings")
        second.evaluate("localStorage.setItem('numa.theme', 'obsolete-theme')")
        second.reload()
        expect(radio(second, "light")).to_be_checked()
        expect_theme(second, "light")
        second.goto(f"{base}/account/sign-in")
        credentials(second, email, password)
        second.get_by_role("button", name="Sign in", exact=True).click()
        second.get_by_role("link", name="Settings").click()
        expect(radio(second, "intimate-dark")).to_be_checked()
        expect_theme(second, "intimate-dark")
        assert second.evaluate("document.documentElement.scrollWidth <= window.innerWidth")
        select_theme(second, "dark-femdom", "to your account")

        first.reload()
        expect(radio(first, "dark-femdom")).to_be_checked()
        first.goto(f"{base}/bookshelf")
        if promotion_code := os.environ.get("NUMA_THEME_TEST_PROMOTION_CODE"):
            first.goto(f"{base}/catalogue")
            first.get_by_role("button", name=re.compile(r"^View purchase options for Gold Rush\b")).click()
            first.get_by_label("Promotion code").fill(promotion_code)
            first.get_by_role("button", name="Redeem code").click()
            expect(first).to_have_url(re.compile(r"/bookshelf$"))
        first.get_by_role("button", name="Start a new reading of Gold Rush", exact=True).click()
        expect(first.get_by_role("article", name="Story text")).to_be_visible()
        expect_theme(first, "dark-femdom")
        expect(first.locator(".reader-heading")).to_contain_text("Gold Rush")
        check_popup_themes(first)
        activate(first, first.locator(".opening-lead"))
        expect(first.locator(".persona-picker")).to_have_count(0)
        # Recent editions can illustrate the chapter with an inset alone.
        expect(first.locator(".scene-plate, [data-page-text] .passage-inset").first).to_be_visible()
        if first.locator(".scene-plate").is_visible():
            expect(first.locator(".scene-plate")).to_have_css("border-inline-start-width", "3px")
        check_map_themes(first)
        check_map_return(first)
        sign_out = first.request.get(f"{base}/account/sign-out")
        assert sign_out.ok and 'data-theme="dark-femdom"' in sign_out.text()
        first.get_by_role("button", name="Manage account").click()
        first.get_by_role("link", name="Sign out", exact=True).click()
        expect_theme(first, "dark-femdom")
        first.get_by_role("button", name="Sign out", exact=True).click()
        expect(first.get_by_role("heading", name="Your bookshelf")).to_be_visible()
        expect_theme(first, "erotic")
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Reader themes updated the page, survived reload, followed the account across browsers, and reached Gold Rush.")
