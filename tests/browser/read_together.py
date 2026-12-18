"""Use disposable loopback data. Default Tom Sawyer uses guests, --chapters tests Gold Rush accounts."""
import re
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from first_reader import LAPTOP, PHONE, WIDE, activate, register_reader, shortcuts


def click(page, name):
    activate(page, page.get_by_role("button", name=name, exact=True))


def check_chapters(browser, origin):
    host = browser.new_page(viewport=PHONE, is_mobile=True, has_touch=True)
    friend = browser.new_page(viewport=LAPTOP)
    for page in [host, friend]:
        register_reader(page, origin, "Shared")
    activate(host, host.locator("article.shelf-book", has_text="Gold Rush").locator(".read-together"))
    click(host, "Create invitation")
    click(host, "Invite a friend")
    link = host.get_by_role("dialog").locator("[data-book-url]").input_value()
    assert link.startswith(origin + "/together/")
    host.keyboard.press("Escape")
    friend.goto(link)
    activate(friend, friend.get_by_role("button", name=re.compile("^Join as ")).first)
    click(host, "Start reading")
    expect(host.locator(".pair-text")).to_be_visible()
    expect(friend.locator(".pair-text")).to_be_visible()
    mine, theirs = shortcuts(host), shortcuts(friend)
    original, other = mine.input_value(), theirs.input_value()
    assert original != other
    expect(mine.locator(f'option[value="{other}"]')).to_have_count(0)
    expect(theirs.locator(f'option[value="{original}"]')).to_have_count(0)
    progress = host.get_by_role("progressbar", name="Your page")
    position = progress.get_attribute("value")
    click(host, "Remember this page")
    expect(host.get_by_role("button", name="Remember this page")).to_be_disabled()
    next_role = mine.locator("option:not(:checked)").first.get_attribute("value")
    mine.select_option(value=next_role)
    expect(mine).to_have_value(next_role)
    expect(progress).to_have_attribute("value", position)
    expect(theirs.locator(f'option[value="{next_role}"]')).to_have_count(0)
    expect(theirs).to_have_value(other)
    friend.set_viewport_size(WIDE)
    for page, count in [(host, 1), (friend, 0)]:
        page.reload()
        expect(shortcuts(page)).to_have_value(next_role if page == host else other)
        click(page, "Recall saved passages")
        expect(page.get_by_role("heading", name="Saved passages")).to_be_visible()
        expect(page.locator(".pair-tools details")).to_have_count(count)
        page.close()
    print("Gold Rush role availability, position and private shared bookmarks passed.")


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
    tom.get_by_placeholder("Message your friend").fill("Wait for me")
    click(tom, "Send")
    ben.get_by_text("Friends’ chat", exact=False).click()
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
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        if "--chapters" in sys.argv:
            check_chapters(browser, sys.argv[1].rstrip("/"))
        else:
            for sync in (False, True):
                check_mode(browser, sys.argv[1].rstrip("/"), sync)
        browser.close()
