"""Use disposable loopback data. Default Tom Sawyer uses guests, --chapters tests Nika accounts."""
import re
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from disposable_readers import DisposableReaders
from first_reader import LAPTOP, PHONE, WIDE, activate, register_reader, shortcuts
from reading_tools import skip_reading_intro


def click(page, name):
    activate(page, page.get_by_role("button", name=name, exact=True))


def start_shared_reading(host):
    click(host, "Start reading")
    expect(host.locator(".pair-text")).to_be_visible()
    skip_reading_intro(host)


def confirm_shared_reading(page, *, group=False):
    """Exercise the individual and group notices on the adult test edition."""
    gate = page.locator(".reading-confirmation")
    expect(gate).to_be_visible()
    expect(page.locator(".pair-text, .shared-roles, .pair-actions, .screen-stage")).to_have_count(0)
    prompt = r"^Everyone here is \d+ or older$" if group else r"^I[’']m \d+ or older and want to read$"
    activate(page, gate.get_by_role("button", name=re.compile(prompt)))
    expect(gate).to_have_count(0)


def check_tv_pages(page):
    click(page, "Menu")
    page.locator("#book-menu [data-tv-toggle]").click()
    page.keyboard.press("Escape")
    root = page.locator("numa-shared-page")
    article = root.locator(".pair-text")
    expect(root.locator(".pair-screens")).to_be_visible()
    full = article.inner_text()
    count = root.evaluate("el => el.screen.count")
    assert 1 < count < 60
    article.focus()
    page.keyboard.press("ArrowRight")
    expect(root.locator("[data-screen-number]")).to_contain_text("Screen 2 ")
    page.keyboard.press("ArrowLeft")
    screens = []
    for index in range(count):
        state = root.evaluate("el => el.screen")
        assert state["index"] == index and state["text"]
        screens.append(state["text"])
        expect(page.get_by_role("progressbar", name="Your page")).to_have_attribute("value", "1")
        assert article.evaluate("""el => {
            const rect = el.getBoundingClientRect();
            const page = document.documentElement;
            return rect.top >= 0 && rect.bottom <= innerHeight &&
                page.scrollHeight <= innerHeight && page.scrollWidth <= innerWidth;
        }""")
        if index + 1 < count:
            expect(root.locator(".pair-turn")).to_be_hidden()
            page.keyboard.press("ArrowRight")
    # A hyphenated word may span the gutter. Ignore whitespace but preserve
    # every character and its order, including words inside speech highlights.
    assert "".join("".join(screens).split()) == "".join(full.split())
    expect(root.locator(".pair-turn")).to_be_visible()


def check_chapters(browser, origin, readers):
    host = browser.new_page(viewport=PHONE, is_mobile=True, has_touch=True)
    friend = browser.new_page(viewport=LAPTOP)
    for page in [host, friend]:
        register_reader(page, origin, "Shared", readers)
    activate(host, host.locator("article.shelf-book", has_text="Nika").locator(".read-together"))
    confirm_shared_reading(host)
    expect(host.locator(".shared-advanced input[type=search]")).to_be_hidden()
    expect(host.locator(".shared-roles button").first).to_be_in_viewport()
    for role in ("Max", "Karla"):
        portrait = host.locator(".shared-roles").get_by_role("button", name=role, exact=True).locator("img")
        expect(portrait).to_be_visible()
        portrait.evaluate("img => img.decode()")
        assert portrait.evaluate("img => img.naturalWidth > 0 && img.naturalHeight > 0")
    expect(host.locator(".story-moment .time-of-day")).to_be_visible()
    opening_time = host.locator(".story-phase").inner_text().strip()
    expect(host.locator("[data-weather-now]")).to_be_visible()
    expect(host.locator("[data-weather-tomorrow]")).to_be_visible()
    expect(host.get_by_role("button", name="Create invitation")).to_be_in_viewport()
    expect(host.locator(".shared-invitation dl")).to_be_hidden()
    click(host, "Create invitation")
    confirm_shared_reading(host)
    click(host, "Invite a friend")
    link = host.get_by_role("dialog").locator("[data-book-url]").input_value()
    assert link.startswith(origin + "/together/")
    host.keyboard.press("Escape")
    friend.goto(link)
    confirm_shared_reading(friend)
    activate(friend, friend.get_by_role("button", name=re.compile("^Join as ")).first)
    start_shared_reading(host)
    expect(friend.locator(".pair-text")).to_be_visible()
    for reader in (host, friend):
        expect(reader.locator(".time-of-day")).to_be_visible()
        expect(reader.locator(".story-weather:visible")).to_have_count(1)
        expect(reader.locator("numa-story-time")).not_to_contain_text("00:00")
        if opening_time != "At the start":
            expect(reader.locator("numa-story-time")).to_have_text(opening_time)
    mine, theirs = shortcuts(host), shortcuts(friend)
    original, other = mine.input_value(), theirs.input_value()
    assert original != other
    expect(mine.locator(f'option[value="{other}"]')).to_have_count(0)
    expect(theirs.locator(f'option[value="{original}"]')).to_have_count(0)
    progress = host.get_by_role("progressbar", name="Your page")
    position = progress.get_attribute("value")
    click(host, "Remember this page")
    click(host, "Forget this page")
    click(host, "Remember this page")
    expect(host.get_by_role("button", name="Forget this page")).to_be_enabled()
    next_role = mine.locator("option:not(:checked)").first.get_attribute("value")
    mine.select_option(value=next_role)
    expect(mine).to_have_value(next_role)
    expect(progress).to_have_attribute("value", position)
    expect(theirs.locator(f'option[value="{next_role}"]')).to_have_count(0)
    expect(theirs).to_have_value(other)
    friend.set_viewport_size(WIDE)
    for page, count in [(host, 1), (friend, 0)]:
        page.reload()
        confirm_shared_reading(page)
        expect(shortcuts(page)).to_have_value(next_role if page == host else other)
        click(page, "Recall saved passages")
        expect(page.get_by_role("heading", name="Saved passages")).to_be_visible()
        expect(page.locator(".pair-tools details")).to_have_count(count)
        if page == host:
            page.get_by_role("searchbox", name="Find a saved page").fill("Page 1")
            click(page, "Find")
            expect(page.locator(".shared-history summary mark").first).to_have_text("Page 1")
            activate(page, page.locator(".shared-history summary").first)
            click(page, "Remove saved page")
            expect(page.locator(".shared-history")).to_contain_text("0 of 200 pages saved privately")
            expect(progress).to_have_attribute("value", position)
        else:
            expect(page.get_by_role("searchbox", name="Find a saved page")).to_have_count(0)
        click(page, "↑ Back to story")
    click(host, "Next page →")
    expect(progress).to_have_attribute("value", "2")
    expect(host.locator(".pair-text")).to_be_focused()
    expect(host.locator(".pair-text p").first).to_be_in_viewport()
    check_tv_pages(friend)
    friend.keyboard.press("ArrowRight")
    expect(friend.get_by_role("progressbar", name="Your page")).to_have_attribute("value", "2")
    expect(friend.locator("[data-screen-number]")).to_contain_text("Screen 1 ")
    # Follow the host's chapter while the partner stays on page two.
    for number in range(3, int(progress.get_attribute("max")) + 1):
        click(host, "Next page →")
        expect(progress).to_have_attribute("value", str(number))
        if "That afternoon" in host.locator(".pair-text").inner_text():
            expect(host.locator("numa-story-time")).to_have_attribute("data-phase", "Afternoon")
            expect(host.locator(".time-sun")).to_be_visible()
    expect(host.locator("numa-story-time")).to_have_attribute("data-phase", "Before dawn")
    expect(host.locator(".time-moon")).to_be_visible()
    expect(host.locator(".story-weather:visible")).to_have_accessible_name(re.compile(r"Now · Rain"))
    expect(friend.locator("numa-story-time")).not_to_have_attribute("data-phase", "Before dawn")
    host.close()
    friend.close()
    print("Nika role availability, page starts, private bookmarks and local TV screens passed.")


def check_mode(browser, origin, synchronized):
    host = browser.new_page(viewport=PHONE, is_mobile=True, has_touch=True)
    friend = browser.new_page(viewport=LAPTOP)
    third = browser.new_page(viewport=WIDE)
    for page in [host, friend, third]:
        page.set_default_timeout(9000)
    host.goto(origin + "/bookshelf")
    book = host.locator("article", has_text="Tom Sawyer")
    expect(book.locator(".new-reading > svg")).to_be_visible()
    together = book.locator('a[title="Read together"]')
    expect(together.locator("svg")).to_be_visible()
    activate(host, together)
    host.get_by_text("Who will you play?").wait_for()
    if synchronized:
        click(host, "Ben Rogers")
        host.get_by_role("button", name="In sync").click()
    click(host, "Create invitation")
    click(host, "Invite a friend")
    dialog = host.get_by_role("dialog")
    link = dialog.locator("[data-book-url]").input_value()
    assert link.startswith(origin + "/together/")
    assert dialog.locator("img").get_attribute("src").startswith("data:image/png")
    for option in ["WhatsApp", "Facebook", "Email"]:
        expect(dialog.get_by_text(option, exact=True)).to_be_visible()
    host.keyboard.press("Escape")
    friend.goto(link)
    click(friend, "Join as " + ("Tom Sawyer" if synchronized else "Ben Rogers"))
    tom, ben = (friend, host) if synchronized else (host, friend)
    expect(tom.locator(".pair-text")).to_contain_text("counted the boards")
    expect(ben.locator(".pair-text")).to_contain_text("steamer Big Missouri")
    expect(ben.locator("body")).not_to_contain_text("counted the boards")
    for page, role in [(tom, "Tom Sawyer"), (ben, "Ben Rogers")]:
        picker = shortcuts(page)
        expect(picker).to_be_disabled()
        expect(picker.locator("option")).to_have_count(1)
        expect(picker.locator("option:checked")).to_have_text(role)
        expect(page.get_by_role("progressbar", name="Your page")).to_have_attribute("value", "1")
    third.goto(link)
    expect(third.locator("body")).to_contain_text("Reading unavailable")
    expect(third.locator(".pair-text")).to_have_count(0)
    tom.get_by_text("Friends’ chat", exact=False).click()
    tom.get_by_placeholder("Message the group").fill("Wait for me")
    click(tom, "Send")
    ben.get_by_text("Friends’ chat", exact=False).click()
    expect(ben.locator(".pair-line")).to_contain_text("Wait for me")
    ben.get_by_text("Search messages", exact=True).click()
    ben.get_by_role("searchbox", name="Words or phrase").fill("wait")
    expect(ben.locator(".pair-line mark")).to_have_text("Wait")
    ben.get_by_label("Only mine").check()
    expect(ben.locator(".pair-line")).to_have_count(0)
    click(ben, "Clear filters")
    expect(ben.locator(".pair-line")).to_contain_text("Wait for me")
    ben.get_by_text("Character dialogue", exact=False).click()
    ben.get_by_placeholder("Speak as Ben Rogers").fill("Going swimming?")
    click(ben, "Say")
    tom.get_by_text("Character dialogue", exact=False).click()
    expect(tom.locator(".pair-line")).to_contain_text("Going swimming?")
    expect(tom.locator(".pair-line")).not_to_contain_text("Wait for me")
    turn = "Ready to turn →" if synchronized else "Next page →"
    click(tom, turn)
    if synchronized:
        expect(tom.locator(".pair-text")).to_contain_text("counted the boards")
        click(tom, "Keep reading")
        click(tom, turn)
    else:
        expect(tom.locator(".pair-text")).to_contain_text("top rail")
        expect(ben.locator(".pair-text")).to_contain_text("steamer Big Missouri")
    click(ben, turn)
    for page in [tom, ben]:
        expect(page.locator(".pair-actions")).to_be_visible()
        expect(page.locator(".pair-text")).to_be_focused()
        page.keyboard.press("ArrowDown")
        expect(page.locator(".pair-actions button").first).to_be_focused()
        expect(page.locator(".pair-card[role=status]")).to_have_count(0)
    activate(tom, tom.locator(".pair-actions button").first)
    expect(ben.locator("body")).not_to_contain_text("Study the stroke")
    tom.set_viewport_size(WIDE)
    tom.reload()
    click(tom, "Change my choice")
    expect(shortcuts(tom)).to_be_disabled()
    tom.locator(".pair-actions button").first.click()
    ben.locator(".pair-actions button").last.click()
    for page in [host, friend]:
        expect(page.locator("h1")).to_have_text("The brush")
        assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")
        click(page, turn)
    tom.locator(".pair-actions button").first.click()
    ben.locator(".pair-actions button").first.click()
    for page in [host, friend]:
        expect(page.locator("h1")).to_have_text("An apple in the shade")
        click(page, "My journal")
        expect(page.locator(".pair-tools details")).to_have_count(2)
        page.get_by_label("Only scenes where I made a choice").check()
        page.get_by_role("searchbox", name="Find a scene, passage or choice").fill("brush")
        click(page, "Find")
        expect(page.locator(".shared-history summary mark").first).to_have_text(re.compile("brush", re.I))
        click(page, "Clear filters")
        expect(page.locator(".pair-tools details")).to_have_count(2)
        expect(page.locator("h1")).to_have_text("An apple in the shade")
        page.goto(origin + "/bookshelf")
        book = page.locator("article", has_text="Tom Sawyer")
        expect(book.locator(".book-information .shelf-excerpt")).to_be_visible()
        expect(book.locator(".new-reading > svg")).to_be_visible()
        expect(book.locator(".read-together > svg")).to_be_visible()
        book.locator('[data-observe="reading-list"]').click()
        book.locator("a.shared-resume").first.click()
        expect(page.locator("h1")).to_have_text("An apple in the shade")
    expect(tom.locator("body")).not_to_contain_text("steamer Big Missouri")
    for page in [host, friend, third]:
        page.close()
    print("Passed", "in sync" if synchronized else "at your pace")


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) in (2, 3) else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"} or (
        len(sys.argv) == 3 and sys.argv[2] != "--chapters"
    ):
        raise SystemExit("Pass a disposable loopback Numa origin, optionally followed by --chapters.")
    with sync_playwright() as pw, pw.chromium.launch() as browser, DisposableReaders() as readers:
        if "--chapters" in sys.argv:
            check_chapters(browser, sys.argv[1].rstrip("/"), readers)
        else:
            for sync in (False, True):
                check_mode(browser, sys.argv[1].rstrip("/"), sync)
