"""Compare two local previews on a throwaway reading without committing either."""
import argparse
import re
from pathlib import Path

from playwright.sync_api import expect, sync_playwright
from chapter_jump import open_test_passage
from first_reader import LAPTOP, PHONE, reach_scene
from profile_session import local_reading


def check(page, base, captures):
    modal = page.locator("#character-timeline")
    panel = modal.get_by_role("region", name="Author simulation")
    room = page.locator(".reading-room")

    def button(name):
        return modal.get_by_role("button", name=name, exact=True)

    def open_simulation():
        page.keyboard.press("Control+Shift+P")
        expect(modal.locator("#timeline-actor")).to_be_enabled()
        button("Simulation").click()
        expect(panel.locator("#simulation-contact")).to_be_enabled()
        expect(panel.locator("#simulation-contact option:checked")).to_have_text("Karla")
        expect(panel.locator("#simulation-actor")).to_have_value("listener")
        expect(panel.locator("#simulation-words")).to_have_value("")
        expect(panel.locator("#simulation-horizon")).to_have_value("1")
        expect(panel.locator("#simulation-current-strategy")).to_have_value("Ranked")
        expect(panel.locator("#simulation-trial-strategy")).to_have_value("Same")
        expect(panel.locator(".simulation-results")).to_have_count(0)

    def path(side, horizon):
        area = panel.locator(f'[data-route="{side}"]')
        stop = area.locator(".simulation-stop")
        expect(stop).to_be_visible()
        kind = stop.get_attribute("data-stop")
        assert kind in ("horizon", "ending", "uncertain", "unavailable", "bounded")
        expect(stop.locator("p")).not_to_be_empty()
        area.locator("summary").click()
        steps = area.locator(".simulation-step")
        expect(steps.first).to_be_visible()
        assert 1 <= steps.count() <= 2 * horizon + 2
        chapters = []
        for index, step in enumerate(steps.all()):
            expect(step).to_have_attribute("data-result", "opening" if index == 0 else "conditional")
            expect(step).to_have_attribute("data-step", str(index + 1))
            chapters.append(int(step.get_attribute("data-chapter")))
        assert chapters == sorted(chapters) and all(71 <= chapter <= 71 + horizon for chapter in chapters)
        if len(chapters) == 1:
            assert kind in ("uncertain", "unavailable"), "An unavailable follow-up needs a clear reason."
        return kind, chapters

    def capture(name):
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        if captures:
            if name.startswith("comparison"):
                panel.locator(".simulation-results").evaluate(
                    "e => e.closest('dialog').scrollTop += e.getBoundingClientRect().top - (innerWidth < 500 ? 246 : 170)")
            if name.startswith("paths"):
                panel.get_by_role("region", name="Simulated paths").evaluate(
                    "e => e.scrollIntoView({block: 'start'})")
            page.screenshot(path=captures / (name + ".png"))

    page.goto(base + "/bookshelf")
    page.get_by_role("button", name="Start a new reading of Nika", exact=True).click()
    open_test_passage(page)
    page.get_by_role("button", name=re.compile("^Live the story")).click()
    expect(page.locator(".chapter-number")).to_contain_text("Chapter 1 ")
    original = page.url
    try:
        page.keyboard.press("Control+Shift+J")
        page.locator("#jump-chapter").select_option("71")
        page.locator("#jump-viewpoint").select_option(label="Max")
        page.get_by_role("button", name="Start debug reading").click()
        expect(page).not_to_have_url(original)
        open_test_passage(page)
        reach_scene(page)
        saved = page.url
        revision = room.get_attribute("data-revision")
        assert revision
        open_simulation()
        run = button("Compare responses")
        traits = panel.locator(".simulation-trait")
        scores = panel.locator(".simulation-value")
        expect(run).to_be_disabled()
        panel.locator("#simulation-words").fill("What do you make of this?")
        expect(traits.first).to_have_value("contempt")
        expect(traits.first.locator('option[value="domination"]')).to_have_text("Domination")
        expect(traits.first.locator('option[value="femdom"]')).to_have_count(0)
        expect(scores.first).to_have_value("")
        scores.first.fill("101")
        expect(run).to_be_disabled()
        scores.first.fill("91")
        button("Add trait").click()
        expect(traits).to_have_count(2)
        expect(traits.last.locator('option[value="contempt"]')).to_have_js_property("disabled", True)
        traits.last.select_option("selfControl")
        scores.last.fill("0")
        horizon = panel.locator("#simulation-horizon")
        for invalid in ("0", "11"):
            horizon.fill(invalid)
            expect(run).to_be_disabled()
        horizon.fill("10")
        expect(run).to_be_enabled()
        horizon.fill("2")
        panel.locator("#simulation-current-strategy").select_option("Continue")
        expect(run).to_be_enabled()
        capture("simulation")
        run.click()
        expect(panel.locator(".simulation-branch")).to_have_count(2)
        for side in ("current", "trial"):
            result = panel.locator(f'[data-branch="{side}"]')
            expect(result.locator(".simulation-response blockquote")).to_be_visible()
            expect(result.locator(".simulation-insights")).to_contain_text("Karla")
            decision = result.locator(".profile-deliberation")
            if side == "trial":
                expect(decision).to_be_visible()
                decision.locator("summary").click()
                expect(decision.locator("li.chosen")).to_have_count(1)
                expect(decision).to_contain_text("Blocked")
                capture("tactics")
                decision.locator("summary").click()
            assert 0 < result.locator(".simulation-ranking li").count() <= 4
            result.locator("summary").filter(has_text="Next suggestions").click()
            assert result.locator("details ol li").count() <= 4
            # A local reply retired the early windows of the original passage.
            for label in ("Give Karla time to respond", "Add up the hours independently",
                          "Tell Karla why the total worries him"):
                expect(result.locator("details ol")).not_to_contain_text(label)
            stop, chapters = path(side, 2)
            assert stop == "horizon" and chapters == [71, 72, 73], (side, stop, chapters)
        expect(panel.locator(".simulation-difference")).to_be_visible()
        expect(room).to_have_attribute("data-revision", revision)
        capture("comparison")
        capture("paths")
        page.set_viewport_size(PHONE)
        expect(panel.locator(".simulation-results")).to_be_visible()
        capture("comparison-phone")
        capture("paths-phone")
        page.set_viewport_size(LAPTOP)

        carry = panel.locator("#simulation-carry")
        carry.check()
        horizon.fill("10")
        run.click()
        expect(panel.locator(".simulation-branch")).to_have_count(2)
        _, trail = path("trial", 10)
        values = panel.locator('[data-route="trial"] [data-projected-scores]')
        expect(values.first).to_contain_text("Contempt 91%")
        assert len(trail) >= 3
        expect(values.nth(1)).to_contain_text("Contempt 91%")
        print("Extended preview", trail, flush=True)
        expect(room).to_have_attribute("data-revision", revision)
        carry.uncheck()
        horizon.fill("2")

        # A new input immediately retires the previous draft and its transfer controls.
        scores.first.fill("92")
        expect(panel.locator(".simulation-results")).to_have_count(0)
        expect(panel.locator(".simulation-route")).to_have_count(0)
        expect(panel.locator("[data-review-trait]")).to_have_count(0)
        panel.locator("#simulation-current-strategy").select_option("Pause")
        panel.locator("#simulation-trial-strategy").select_option("Alternative")
        expect(panel).to_contain_text("different strategies")
        run.click()
        expect(panel.locator(".simulation-review")).to_be_visible()
        current_stop, current_steps = path("current", 2)
        trial_stop, trial_steps = path("trial", 2)
        assert current_stop == "uncertain" and trial_steps[-1] >= current_steps[-1], (current_stop, trial_stop)
        assert len(trial_steps) > 1
        expect(room).to_have_attribute("data-revision", revision)
        review = panel.locator('[data-review-trait="contempt"]')
        if review.count():
            review.click()
            expect(modal.locator("#timeline-level")).to_have_value("author")
            expect(modal.locator("#timeline-actor option:checked")).to_have_text("Karla")
            expect(modal.locator("#timeline-target option:checked")).to_have_text("Max")
            expect(modal.locator("#timeline-value")).to_have_value("92")
            expect(modal.locator("#timeline-duration")).to_have_value("ChapterOnly")
            expect(button("Save author point")).to_be_enabled()
            expect(modal.locator(".timeline-actions [role=status]")).to_contain_text("Simulation draft")
            # Never write an author value in a real edition.
            button("Discard changes").click()
        else:
            expect(panel.locator(".simulation-review")).to_contain_text("unavailable")

        page.keyboard.press("Escape")
        expect(modal).to_be_hidden()
        expect(page).to_have_url(saved)
        expect(room).to_have_attribute("data-revision", revision)
        page.reload()
        open_test_passage(page)
        reach_scene(page)
        expect(room).to_have_attribute("data-revision", revision)
        open_simulation()
        expect(scores.first).to_have_value("")
        panel.locator("#simulation-actor").select_option("viewpoint")
        expect(traits.first).to_have_value("curiosity")
        options = panel.locator('#simulation-action option:not([value=""])')
        if options.count():
            panel.locator("#simulation-action").select_option(options.first.get_attribute("value"))
            expect(panel.locator("#simulation-words")).to_have_count(0)
            scores.first.fill("79")
            run.click()
            expect(panel.locator(".simulation-branch")).to_have_count(2)
            button("Reset trial").click()
            expect(scores.first).to_have_value("")
            expect(panel.locator(".simulation-results")).to_have_count(0)
            expect(room).to_have_attribute("data-revision", revision)
        button("Reasoning").click()
        expect(modal.get_by_role("region", name="Reading decisions")).to_be_visible()
        expect(modal.locator(".profile-exchange")).to_have_count(0)
        page.keyboard.press("Escape")
        expect(modal).to_be_hidden()
    finally:
        page.set_viewport_size(LAPTOP)
        page.goto(base + "/bookshelf")
        page.get_by_role("button", name="Expand readings for Nika", exact=True).click()
        rows = page.get_by_role("region", name="Readings of Nika").locator(".reading-row")
        expect(rows.first).to_be_visible()
        for count in range(rows.count(), 0, -1):
            rows.first.locator(".delete-reading").click()
            rows.first.locator(".confirm-delete").click()
            expect(rows).to_have_count(count - 1)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", default="http://127.0.0.1:5088")
    parser.add_argument("--captures", type=Path)
    args = parser.parse_args()
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        expect.set_options(timeout=30000)
        with local_reading(browser, args.base, LAPTOP) as page:
            check(page, args.base, args.captures)
        browser.close()
        print("Passed isolated multi-turn paths, horizon and strategy checks, author review, mobile and unchanged reload.")
