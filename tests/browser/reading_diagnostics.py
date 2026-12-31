"""Verify the journal with Playwright against the local development reader."""

import argparse
import json
import os
from pathlib import Path
import re

from playwright.sync_api import expect, sync_playwright
from disposable_readers import DisposableReaders
from first_reader import open_book_menu, reach_scene, show_actions, show_cast
from reading_tools import confirm_reading


def run(base, journal, promotion, main_viewpoint, alternate_viewpoint, edition):
    offset = journal.stat().st_size
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 1440, "height": 900})
        page.set_default_timeout(45000)
        expect.set_options(timeout=20000)
        # Keep this verification offline even when the reader has live models.
        page.route(re.compile(r"/readings/[^/]+/media/\d+/image"),
                   lambda route: route.fulfill(status=204, headers={"X-Numa-Image": "authored"}))
        page.route(re.compile(r"/readings/[^/]+/sound/\d+"), lambda route: route.fulfill(status=409))
        responses = []
        errors = []
        page.on("response", lambda r: responses.append(r.status) if "/_local/reading-diagnostics" in r.url else None)
        page.on("pageerror", lambda error: errors.append(str(error)))

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        def start(viewpoint):
            page.goto(base + "/bookshelf")
            button("Start a new reading of Nika").click()
            confirm_reading(page)
            show_cast(page)
            page.locator("#persona-filter").fill(viewpoint)
            button(viewpoint).click()
            expect(page.locator(".persona-picker")).to_have_count(0)
            expect(page.locator("[data-page-text]")).to_be_visible()
            return page.url.split("/")[-1]

        with DisposableReaders() as readers:
            email, password = readers.register(page, base, "Diagnostics", name="Diagnostics Smoke Test")
            marker = email.split("@")[0]
            expect(button("Manage account")).to_be_visible()
            expect(page.locator("#book-search")).to_be_visible()
            if promotion and not button("Start a new reading of Nika").is_visible():
                page.goto(base + "/catalogue")
                page.get_by_role("button", name=re.compile(r"^Start reading Nika\b")).click()
                page.get_by_label("Promotion code").fill(promotion)
                button("Redeem code").click()
                expect(page).to_have_url(re.compile(r"/bookshelf$"))

            reading = start(main_viewpoint)
            for target in ["Journal", "Explore", "Read", "Explore", "Read"]:
                open_book_menu(page)
                button(target).click()
                expect(page.locator(".reading-room")).to_have_attribute("data-panel", target)
            room = page.locator(".reading-room")
            observed_choices = set()
            for turn in range(3):
                reach_scene(page)
                show_actions(page)
                # Only the four numbered suggestions carry individual diagnostic
                # labels. Some can first become eligible partway through a scene.
                choice = page.locator('#reader-choices :is([data-choice-key="1"], [data-choice-key="2"], '
                                      '[data-choice-key="3"], [data-choice-key="4"]):visible').first
                forward = page.locator("[data-next-page]")
                for _ in range(100):
                    if choice.is_visible() or not forward.is_visible():
                        break
                    forward.click()
                expect(choice).to_be_visible()
                if turn == 0:
                    page.locator("#custom-action").fill(marker)
                revision = room.get_attribute("data-revision")
                observed_choices.add(("click", "choice-" + choice.get_attribute("data-choice-key")))
                choice.click()
                expect(choice).to_have_attribute("aria-pressed", "true")
                expect(room).to_have_attribute("data-revision", revision)
                page.locator("[data-action-next]").click()
                confirm = button("Confirm decision")
                expect(confirm.or_(page.locator(f'.reading-room:not([data-revision="{revision}"])'))).to_be_visible()
                if confirm.is_visible():
                    confirm.click()
                expect(room).not_to_have_attribute("data-revision", revision)
            page.evaluate("marker => setTimeout(() => { throw new Error(marker); }, 0)", marker)
            page.wait_for_timeout(2000)
            alternate = start(alternate_viewpoint)
            page.wait_for_timeout(2000)

            with journal.open("rb") as file:
                file.seek(offset)
                log = file.read().decode()
            rows = [json.loads(line) for line in log.splitlines()]
            assert responses and set(responses) == {204}, responses
            assert errors == [marker], errors
            assert marker not in log and password not in log
            events = [r["data"] for r in rows if r["kind"] == "browser" and r["data"].get("reading") == reading]
            observed = {(e["kind"], e["target"]) for e in events}
            assert {("click", "journal"), ("click", "explore"), ("view", "read"), ("fault", "script"),
                    ("wait", "turn-complete"), *observed_choices} <= observed, observed
            assert any(e["kind"] == "route" and e["target"] == "read" and e.get("ms", 0) > 0 for e in events), events
            turns = [r["data"]["tags"] for r in rows
                     if r["kind"] == "turn" and r["context"].get("reading") in (reading, alternate)]
            assert sum(t.get("outcome") == "committed" for t in turns) >= 5, turns
            assert len({t["edition"] for t in turns}) == 1, turns
            assert edition is None or all(t["edition"] == edition for t in turns), turns
            assert any(r["kind"] == "metric" and r["data"]["name"] == "numa.turn.stage.duration" for r in rows)
            print(f"Nika {turns[0]['edition']} passed diagnostics checks for two viewpoints and subsequent turns.")
        browser.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", default="http://127.0.0.1:5088")
    root = Path(__file__).resolve().parents[2]
    data = root / (os.environ.get("Numa__Data__Path") or root.with_name("NumaData"))
    parser.add_argument("--journal", type=Path, default=data / "local/reading-diagnostics/reader.jsonl")
    parser.add_argument("--promotion", help="Development promotion code for an edition with restricted access.")
    parser.add_argument("--main-viewpoint", default="Max Morrow")
    parser.add_argument("--alternate-viewpoint", default="Nina Da Lima")
    parser.add_argument("--edition", help="Expected published edition.")
    args = parser.parse_args()
    run(args.base, args.journal, args.promotion, args.main_viewpoint, args.alternate_viewpoint, args.edition)
