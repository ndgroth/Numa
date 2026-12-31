"""Run against a disposable loopback reader with the startup profile picker enabled."""
import re
import sys
from urllib.parse import parse_qs, urlsplit

from playwright.sync_api import expect, sync_playwright

from disposable_readers import DisposableReaders
from first_reader import LAPTOP, expect_centred, fits, register_reader
from profile_layout import check_startup_brand


def picker(page, count, tv=False):
    profiles = page.locator("main.profile-picker")
    expect(profiles).to_be_visible(timeout=65000)
    expect(page.locator("body > [data-fullscreen-toggle]")).to_have_count(1)
    check_startup_brand(profiles)
    expect(profiles).to_have_accessible_name(re.compile(r"\S"))
    expect(page.locator("#startup-splash, input[type=password], .profile-guest, [value=guest]")).to_have_count(0)
    expect(profiles.get_by_role("button", name=re.compile("guest", re.I))).to_have_count(0)
    expect(profiles.locator("button.profile-tile .profile-name")).to_have_count(count)
    expect(profiles.locator(".profile-manage:visible")).to_have_count(int(count > 0))
    add = profiles.get_by_role("link", name="Add profile", exact=True)
    login = profiles.get_by_role("link", name="Sign in", exact=True)
    expect(add).to_be_visible()
    expect(login).to_be_visible()
    if tv:
        expect(page.locator("html")).to_have_attribute("data-tv", "")
        expect(add).to_have_attribute("href", "/account/register?next=tv")
        expect(login).to_have_attribute("href", "/account/sign-in?next=tv")
    fits(page)
    return profiles


def check_login_layout(page):
    dialog = page.locator(".login-dialog")
    expect(page.locator("body > [data-fullscreen-toggle]")).to_have_count(1)
    expect(dialog).to_be_in_viewport(ratio=1)
    expect(page.locator("body")).to_have_css("background-color", "rgb(0, 0, 0)")
    expect(dialog).to_have_css("background-color", "rgb(0, 0, 0)")
    assert dialog.evaluate("""d => d.scrollHeight <= d.clientHeight && d.scrollWidth <= d.clientWidth &&
        d.offsetWidth <= Math.max(400, innerWidth * .28)""")
    check_startup_brand(dialog)
    for control in dialog.locator("form :is(input:not([type=hidden]), select, button)").all():
        assert control.bounding_box()["height"] >= 44


def reopen(browser, page):
    # A persistent reader session must not mask a broken saved-profile grant.
    # Keep browser storage in memory and discard the active sign-in cookie.
    state = page.context.storage_state()
    state["cookies"] = [c for c in state["cookies"] if c["expires"] > 0
                        and c["name"] not in ("numa.reader", "__Host-numa.reader")]
    viewport = page.viewport_size
    page.context.close()
    return browser.new_page(viewport=viewport, storage_state=state)


def check_tab_switches(page):
    # Catch even a single render of a second splash during in-app navigation.
    expect(page.locator("#startup-splash")).to_have_count(0, timeout=30000)
    page.evaluate("""() => {
        window.splashMounts = 0;
        new MutationObserver(changes => {
            for (const change of changes) for (const node of change.addedNodes)
                if (node.matches?.(".splash") || node.querySelector?.(".splash")) window.splashMounts++;
        }).observe(document.body, {childList: true, subtree: true});
    }""")
    expect(page.locator(".destinations a[href], .masthead .brand[href]")).to_have_count(0)
    expect(page.locator(".destinations").get_by_role("link", name="Search", exact=True)).to_have_count(0)
    original = page.url
    shop = page.locator(".destinations").get_by_role("link", name="Shop", exact=True)
    history = page.evaluate("window.history.length")
    before = page.context.pages
    for options in (dict(modifiers=["Control"]), dict(modifiers=["Meta"]),
                    dict(modifiers=["Shift"]), dict(button="middle")):
        shop.click(**options)
    shop.focus()
    page.keyboard.press("Control+Enter")
    expect(page).to_have_url(original)
    assert page.context.pages == before
    for tab, target in [("Library", "#book-search"), ("Shop", ".catalogue-discovery"),
                        ("Together", "#book-search"), ("Home", ".home-shelf"),
                        ("My uploads", "input[name=pdf]")]:
        page.locator(".destinations").get_by_role("link", name=tab, exact=True).click()
        expect(page.locator(target)).to_be_visible()
        if tab == "Library":
            expect(page.locator(".library-page .page-heading a[href='/catalogue']")).to_have_count(0)
        if tab == "Home":
            expect(page.locator(".home-shelf .home-links, .home-shelf > a.button")).to_have_count(0)
        assert page.evaluate("window.splashMounts") == 0, tab
        assert page.evaluate("window.history.length") == history, tab
    assert page.context.pages == before


def check_scrolled_navigation(page):
    # Give even the fullscreen TV a scrollable page with an empty upload list.
    spacer = page.add_style_tag(content="main { min-height: 160vh }")
    expect(page.locator("html")).to_have_css("scrollbar-width", "none")
    page.mouse.move(160, 300)
    page.mouse.wheel(0, 480)
    page.wait_for_function("scrollY > 0")
    header = page.locator(".masthead")
    expect(header).to_be_in_viewport(ratio=1)
    assert header.bounding_box()["y"] == 0
    for button, target in [(".profile", "#numa-account:popover-open"),
                           ("[data-observe=settings]", "dialog.settings-dialog[open]")]:
        header.locator(".destinations " + button).click()
        panel = page.locator(target)
        expect_centred(panel)
        expect(panel).to_have_css("color-scheme", "dark")
        expect(panel).to_have_css("color", "rgb(245, 247, 250)")
        assert panel.evaluate("el => getComputedStyle(el, '::backdrop').backgroundColor") == "rgba(0, 0, 0, 0.6)"
        page.mouse.click(4, 4)
        expect(panel).to_have_count(0)
        assert page.evaluate("scrollY > 0")
    spacer.evaluate("el => el.remove()")


def check_connection_loss(page):
    # Exercise the reconnect layer while a modal is already open.
    page.locator(".destinations [data-observe=settings]").click()
    settings = page.locator("dialog.settings-dialog[open]")
    expect(settings).to_be_visible()
    panel = page.locator("#components-reconnect-modal")
    endpoint = "**/_numa/startup"
    page.route(endpoint, lambda route: route.abort())
    try:
        panel.evaluate("el => el.classList.add('components-reconnect-show')")
        expect(panel.locator("[data-message]")).to_have_text("Waiting for Numa to reconnect")
        expect(page.locator("dialog.reconnect-layer:modal")).to_be_visible()
        expect(panel).to_have_css("background-color", "rgba(0, 0, 0, 0.76)")
        expect(panel.locator("[data-message]")).to_have_css("color", "rgb(255, 255, 255)")
        reload = panel.locator("[data-reload]")
        reload.hover()
        expect(reload).to_have_css("color", "rgb(0, 0, 0)")
        expect(reload).to_have_css("background-color", "rgb(255, 255, 255)")
    finally:
        panel.evaluate("el => el.classList.remove('components-reconnect-show')")
        page.unroute(endpoint)
    expect(panel).to_be_hidden()
    expect(settings).to_be_visible()
    page.keyboard.press("Escape")
    expect(settings).to_have_count(0)


def pick_saved(page, profiles, name):
    tile = profiles.get_by_role("button", name=name, exact=True)
    tile.focus()
    with page.expect_response(lambda r: r.request.is_navigation_request() and r.request.method == "POST") as result:
        page.keyboard.press("Enter")
    response = result.value
    assert response.status in (302, 303)
    target = urlsplit(response.url)
    assert target.path == "/account/pick" and parse_qs(target.query).get("next") == ["tv"]
    fields = parse_qs(response.request.post_data or "")
    assert "__RequestVerificationToken" in fields and "password" not in fields and "email" not in fields
    assert len(fields["profile"]) == 1 and fields["profile"][0].isdigit()
    expect(page.locator(".home-shelf")).to_be_visible(timeout=30000)
    check_tab_switches(page)


def new_profile(browser, page, origin, readers):
    """Create a username through the picker, then reuse it without an active session."""
    page.goto(origin + "/?tv=1")
    picker(page, 0, tv=True).locator(".profile-add").click()
    check_login_layout(page)
    profile = readers.enter_context(DisposableReaders())
    username, password = profile.register(page, origin, "River", profile=True)
    expect(page.locator(".home-shelf")).to_be_visible(timeout=15000)
    page.get_by_role("button", name="Manage account", exact=True).click()
    page.get_by_role("link", name="Switch profile", exact=True).click()
    picker(page, 1)
    page = reopen(browser, page)
    page.goto(origin + "/?tv=1")
    pick_saved(page, picker(page, 1, tv=True), username)
    # A second browser sees only its own pairing and must sign in once.
    state = page.context.storage_state()
    state["cookies"] = [c for c in state["cookies"] if c["name"] == "__Host-numa.device"]
    state["origins"] = []
    second = browser.new_page(viewport=LAPTOP, storage_state=state)
    second.goto(origin + "/uploads")
    picker(second, 0).locator(".profile-sign-in").click()
    check_login_layout(second)
    second.get_by_label("Username or email", exact=True).fill(username)
    second.get_by_label("Password", exact=True).fill(password)
    second.get_by_role("button", name="Sign in", exact=True).click()
    expect(second.locator('input[name="pdf"]')).to_be_visible(timeout=15000)
    second = reopen(browser, second)
    second.goto(origin + "/?tv=1")
    pick_saved(second, picker(second, 1, tv=True), username)
    second.context.close()
    page.goto(origin + "/account/delete")
    page.locator('input[name="confirm"]').fill("DELETE")
    page.get_by_label("Password", exact=True).fill(password)
    page.get_by_role("button", name="Delete your account", exact=True).click()
    expect(page).to_have_url(origin + "/profiles")
    profile.pop_all()  # The test has already deleted this one profile.
    picker(page, 0)
    page.context.close()


def run(browser, origin, readers):
    tv = origin + "/?tv=1"
    switch = origin + "/profiles?next=tv"
    page = browser.new_page(viewport=LAPTOP)
    page.goto(origin + "/")
    picker(page, 0)
    email, password = register_reader(page, origin, "Aster", readers)
    page.goto(switch)
    profiles = picker(page, 1)
    name = profiles.locator("button.profile-tile .profile-name").inner_text()
    assert name.startswith("Aster") and "@" not in name
    page = reopen(browser, page)
    page.set_viewport_size({"width": 1920, "height": 1080})
    page.goto(tv)
    pick_saved(page, picker(page, 1, tv=True), name)
    check_scrolled_navigation(page)
    check_connection_loss(page)
    page.goto(switch)
    picker(page, 1, tv=True).locator(".profile-manage").click()
    page.locator("button.profile-forget").click()
    if page.locator(".profile-done").is_visible():
        page.locator(".profile-done").click()
    picker(page, 0)

    page = reopen(browser, page)
    page.goto(tv)
    profiles = picker(page, 0, tv=True)
    page.keyboard.press("ArrowDown")
    expect(profiles.locator(".profile-add")).to_be_focused()
    page.keyboard.press("Enter")
    expect(page).to_have_url(origin + "/account/register?next=tv")
    check_login_layout(page)
    expect(page.get_by_label("Username or email", exact=True)).to_be_visible()
    expect(page.get_by_role("button", name="Create profile")).to_be_visible()
    page.goto(tv)
    picker(page, 0, tv=True).get_by_role("link", name="Sign in", exact=True).click()
    check_login_layout(page)
    page.get_by_label("Username or email", exact=True).fill(email)
    page.keyboard.press("ArrowDown")
    secret = page.get_by_label("Password", exact=True)
    expect(secret).to_be_focused()
    secret.fill(password)
    page.keyboard.press("ArrowDown")
    expect(page.get_by_role("button", name="Sign in", exact=True)).to_be_focused()
    page.keyboard.press("Enter")
    expect(page.locator(".home-shelf")).to_be_visible()
    page = reopen(browser, page)
    page.goto(tv)
    pick_saved(page, picker(page, 1, tv=True), name)
    page.get_by_role("button", name="Manage account", exact=True).click()
    page.get_by_role("link", name="Sign out", exact=True).click()
    page.get_by_role("button", name="Sign out", exact=True).click()
    picker(page, 0)
    page.context.close()
    new_profile(browser, browser.new_page(viewport=LAPTOP), origin, readers)


if __name__ == "__main__":
    address = urlsplit(sys.argv[1] if len(sys.argv) == 2 else "")
    if (address.scheme not in ("http", "https") or address.hostname not in ("localhost", "127.0.0.1", "::1")
            or address.username is not None or address.path not in ("", "/") or address.query or address.fragment):
        raise SystemExit("Pass a disposable loopback reader origin with the profile picker enabled.")
    with sync_playwright() as pw, pw.chromium.launch() as engine, DisposableReaders() as readers:
        run(engine, f"{address.scheme}://{address.netloc}", readers)
    print("Account-only picker, TV login, credential-free profile reuse, uploads, forgetting and sign-out passed.")
