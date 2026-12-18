"""Verify the local Studio preview from both Gold Rush openings."""

import re
import sys
from urllib.parse import urljoin

from playwright.sync_api import expect, sync_playwright


def choose(page, action):
    revision = page.locator('.reset input[name="revision"]')
    after = str(int(revision.input_value()) + 1)
    url = page.url.split("?", 1)[0]
    with page.expect_response(lambda response: response.request.method == "POST" and response.url == url) as submission:
        page.locator(f'button[name="action"][value="{action}"]').click()
    assert submission.value.status == 302, f"Studio rejected {action}: {submission.value.status}"
    expect(revision).to_have_value(after)


def verify(browser, studio, reader):
    context = browser.new_context()
    page = context.new_page()
    page.goto(f"{studio}/manuscripts/gold-rush/play")
    for action in ("follow-protagonist", "examine-eight-keys", "open-gate", "call-gardener-from-hall"):
        choose(page, action)

    # The reader issues its anonymous browser-profile cookie while the Studio form is open.
    shelf = context.new_page()
    shelf.goto(reader)
    assert any(cookie["name"] == "numa.reader" for cookie in context.cookies())
    choose(page, "do-round")
    expect(page.get_by_role("heading", level=1)).to_have_text("Where the rain goes")

    page.locator('select[name="scenario"]').select_option("as-source-narrator")
    with page.expect_navigation():
        page.get_by_role("button", name="Start again").click()
    for chapter in range(1, 90):
        expect(page.locator(".intro .kicker")).to_have_text(f"Gold Rush · Chapter {chapter}")
        if chapter in (1, 89):
            page.get_by_text("Act here", exact=True).click()
            choose(page, "remember-hotel-map" if chapter == 1 else "recall-hotel-map")
        if chapter == 45:
            page.reload()
            expect(page.locator(".intro .kicker")).to_have_text("Gold Rush · Chapter 45")
        choose(page, "continue-manuscript")
    expect(page.get_by_text("End of this route.", exact=True)).to_be_visible()
    expect(page.locator("section.reader")).to_contain_text("Karla turned her hand toward the table. Max went in.")
    context.close()


def sound_plan(page):
    plan = page.locator("numa-sound").get_attribute("data-plan")
    token = page.locator('.reset input[name="__RequestVerificationToken"]').input_value()
    response = page.request.post(urljoin(page.url, plan), headers={
        "X-Numa-Sound": "1", "X-Numa-Local": "1", "RequestVerificationToken": token,
    })
    assert response.ok, f"The local sound plan returned HTTP {response.status}"
    return response.json()


def check_effect(page, cue):
    plan = sound_plan(page)
    assert plan["music"] is not None, "The scene has no score"
    layer = next(layer for layer in plan["layers"] if layer["key"].split(":", 1)[0] == cue)
    clip = page.request.get(urljoin(page.url, layer["files"][0]))
    assert clip.ok and clip.headers["content-type"].startswith("audio/"), f"The bundled {cue} recording was unavailable"


def verify_interactive(browser, studio):
    context = browser.new_context()
    page = context.new_page()
    page.goto(f"{studio}/manuscripts/gold-rush/play")
    choose(page, "follow-protagonist")
    expect(page.locator("section.reader")).to_contain_text("By the time Max reached the house")
    check_effect(page, "keys")
    for action in ("open-gate", "take-room", "send-arrival", "reach-thursday", "read-letter", "turn-globe", "open-globe",
                   "search-shelves", "use-dark-key", "listen"):
        choose(page, action)
    check_effect(page, "machine")
    choose(page, "take-key-back")
    choose(page, "open-the-ledger")
    interludes = {34: "silk-blouse-1", 46: "julian-coat-1", 59: "the-weekend-1", 64: "leave-collar-followup",
                  74: "the-appointment-card-1"}
    for chapter in range(4, 90):
        expect(page.locator(".intro .kicker")).to_have_text(f"Gold Rush · Chapter {chapter}")
        if chapter == 74:
            expect(page.locator("section.reader")).not_to_contain_text("Come in, Max.")
        elif chapter == 85:
            check_effect(page, "thunder")
        choose(page, f"act-{chapter:02}")
        if chapter == 45:
            expect(page.locator("img.studio-scene-art")).to_have_attribute("src", re.compile(r"chapter-45\.jpg"))
        elif chapter == 62:
            choose(page, "case17-date")
        elif chapter == 74:
            expect(page.locator("section.reader")).to_contain_text("Come in, Max.")
        if chapter < 89:
            choose(page, f"continue-{chapter:02}")
        if chapter in interludes:
            choose(page, interludes[chapter])
    check_effect(page, "thunder")
    choose(page, "finish-89")
    expect(page.get_by_text("End of this route.", exact=True)).to_be_visible()
    expect(page.locator("section.reader")).to_contain_text("Karla turned her hand toward the table. Max went in.")
    context.close()


if __name__ == "__main__":
    with sync_playwright() as pw:
        chromium = pw.chromium.launch()
        verify(chromium, sys.argv[1].rstrip("/"), sys.argv[2].rstrip("/"))
        if "--interactive" in sys.argv[3:]:
            verify_interactive(chromium, sys.argv[1].rstrip("/"))
        chromium.close()
    print("Passed the two-tab Studio regression and all 89 chapters through the ending.")
