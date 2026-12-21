"""Check playable chapters against the local Tom Sawyer and War and Peace editions."""
import sys
from playwright.sync_api import expect, sync_playwright
from first_reader import show_cast


def open_picker(page, origin, title):
    page.goto(origin + "/bookshelf")
    book = page.locator("article.shelf-book", has_text=title).first
    book.locator('button[aria-label^="Start a new reading"]').click()
    page.locator(".persona-picker").wait_for()
    show_cast(page)


def check_picker(page, origin):
    open_picker(page, origin, "Tom Sawyer")
    rows = page.locator(".persona-picker .coverage-row")
    tom = rows.filter(has_text="Tom Sawyer")
    expect(tom).to_contain_text("34 of 36 chapters · 35 scenes")
    expect(tom.locator(".coverage-track > span")).to_have_count(2)
    expect(tom.locator(".coverage-detail")).to_have_text("Chapters 1–29, 31–35")
    page.locator("#persona-filter").fill("Ben Rogers")
    expect(rows).to_have_count(1)
    expect(rows).to_contain_text("1 of 36 chapters · 2 scenes")
    expect(rows.locator(".coverage-info small")).to_contain_text("whitewashed fence")
    rows.locator(".profile-name").click()
    profile = page.get_by_role("dialog", name="Ben Rogers")
    expect(profile).to_be_visible()
    expect(profile).to_contain_text("Mississippi steamboat")
    expect(profile.locator("img")).to_be_visible()
    profile.locator("img").evaluate("img => img.decode()")
    page.keyboard.press("Escape")
    expect(profile).to_have_count(0)
    expect(page.locator("#persona-filter")).to_have_value("Ben Rogers")
    page.get_by_label("Show chapter lists").first.check()
    expect(rows.locator(".coverage-detail")).to_have_text("Chapter 2")
    rows.locator(".coverage-choose").click()
    expect(page.locator(".persona-picker")).to_have_count(0)

    page.set_viewport_size({"width": 390, "height": 830})
    open_picker(page, origin, "War and Peace")
    expect(page.locator(".coverage-ruler > span").last).to_have_text("365")
    expect(rows.filter(has_text="Pierre Bezukhov")).to_contain_text("92 of 365 chapters")
    page.get_by_role("button", name="About Pierre Bezukhov").click()
    expect(page.get_by_role("dialog")).to_contain_text("friendship with Andrei")
    page.get_by_role("button", name="Close profile").click()
    page.get_by_text("More characters", exact=True).click()
    expect(rows).to_have_count(24)
    assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")

    page.goto(origin + "/together/start/tom-sawyer")
    page.locator(".shared-advanced summary").click()
    ben = page.get_by_role("button", name="Ben Rogers", exact=True)
    expect(ben).to_contain_text("1 of 36 chapters")
    page.get_by_role("button", name="About Ben Rogers").click()
    expect(page.locator(".coverage-choose[aria-pressed=true]")).to_have_attribute("aria-label", "Tom Sawyer")
    expect(page.get_by_role("dialog").locator("img")).to_be_visible()
    page.get_by_role("button", name="Choose Ben Rogers").click()
    expect(ben).to_have_attribute("aria-pressed", "true")
    page.locator(".shared-invitation summary").click()
    expect(page.locator(".shared-invitation dd").last).to_have_text("Tom Sawyer")
    assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        check_picker(browser.new_page(), sys.argv[1].rstrip("/"))
        browser.close()
