"""Playtest a local edition's profile with a disposable anonymous reading."""
import argparse
import re
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from chapter_jump import open_test_passage
from profile_session import local_reading
from first_reader import LAPTOP, PHONE, expect_centred, open_more_tools


def check(page, base, title, captures, wait_analysis=False):
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    page.set_default_timeout(20000)
    expect.set_options(timeout=20000)
    shelf = base + "/bookshelf"
    modal = page.locator("#character-timeline")
    fields = modal.locator(".timeline-fields")
    actor = modal.locator("#timeline-actor")
    target = modal.locator("#timeline-target")
    minute = modal.locator("#timeline-minute")
    value = modal.locator("#timeline-value")
    duration = modal.locator("#timeline-duration")
    destination = modal.locator("#timeline-level")
    sudden = modal.locator(".timeline-step input").first
    influence = modal.locator("#timeline-influence")
    status = modal.locator(".timeline-actions [role=status]")
    analysis = modal.locator(".timeline-analysis")
    graph_preview = None
    dimensions = ["emotionalDependence", "powerImbalance", "perceivedAuthority", "leverage", "vulnerability",
                  "familiarity", "predictability", "emotionalInvestment", "intimidation", "idealization",
                  "emotionalSafety", "dependencyAwareness"]

    def button(label):
        return modal.get_by_role("button", name=label, exact=True)

    def capture(name):
        modal.evaluate("d => d.scrollTop = 0")
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        assert modal.locator(".curve-grid span, .curve-tick:visible").evaluate_all(
            "labels => labels.every(el => el.offsetHeight <= Math.ceil(parseFloat(getComputedStyle(el).lineHeight)))")
        if captures:
            if name == "graph-phone":
                modal.locator(".profile-network").evaluate("el => el.scrollIntoView({block: 'start'})")
            page.screenshot(path=captures / (name + ".png"))

    def shortcut():
        open_test_passage(page)
        expect(page.locator("[data-character-timeline-trigger]")).to_be_enabled()
        page.keyboard.press("Control+Shift+P")
        expect(actor).to_be_enabled()
        expect(destination).to_have_value("reading")
        expect_centred(modal)

    def wait_for_estimates():
        if not wait_analysis:
            return
        expect(analysis).to_have_attribute("aria-busy", "false", timeout=120000)
        expect(analysis.locator("[role=status]")).not_to_be_empty()
        if analysis.locator(".timeline-estimate-key").count():
            expect(analysis.locator(".timeline-estimate-key")).to_contain_text("≈ Ollama estimate")
            expect(analysis.locator(".timeline-estimate-key")).to_contain_text("Saved automatically to the shared baseline")
            expect(modal.locator(".timeline-mobile select")).to_contain_text("≈")

    def select_actor(**choice):
        # A local select event precedes the server's acknowledgement.
        selected, = actor.select_option(**choice)
        expect(fields).to_have_attribute("data-actor", selected)
        expect(actor).to_be_enabled()
        expect(actor).to_have_value(selected)

    def scope(relationship):
        selected = button("Relationships" if relationship else "Personal")
        if selected.get_attribute("aria-pressed") == "false":
            selected.click()
        expect(selected).to_have_attribute("aria-pressed", "true")
        expect(actor).to_be_enabled()
        expect(target).to_have_count(1 if relationship else 0)
        if relationship:
            expect(target.locator('option[value=""]')).to_have_count(0)
            assert target.input_value() and target.input_value() != actor.input_value()
            expect(fields).to_have_attribute("data-target", target.input_value())
        for key in ["beauty", "femininity", "seductiveness", "quickTemper", "anger", "bodyFat",
                    "strength", "endurance", "intelligence", "carelessness", "promiscuity",
                    "courage", "deduction", "pride", "vanity", "selfControl", "mischief", "duty",
                    "greed", "recklessness"]:
            expect(modal.locator(f'[data-trait="{key}"]')).to_have_count(0 if relationship else 1)
        for key in ["authority", "coerciveness", "submissiveness", "domination", "trust", "contempt",
                    "forgiveness", "revenge", "deception", "prejudice", "protectiveness", *dimensions]:
            expect(modal.locator(f'[data-trait="{key}"]')).to_have_count(1 if relationship else 0)

    def at(offset):
        minute.fill(str(offset))
        minute.press("Tab")
        expect(modal.locator(".timeline-heading-row b")).to_contain_text(f"+{offset} min")

    def show_panel(label):
        tab = button(label)
        if tab.get_attribute("aria-pressed") != "true":
            tab.click()
        expect(tab).to_have_attribute("aria-pressed", "true")
        expect(actor).to_be_enabled()
        expect(fields).to_have_attribute("data-section", label)
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")

    def dashboard():
        nonlocal graph_preview
        show_panel("Emotions")
        expect(modal.locator('[data-trait="anger"]')).to_have_count(1)
        expect(modal.locator('[data-trait="strength"], [data-trait="trust"]')).to_have_count(0)
        expect(target).to_have_count(0)
        if has_pair:
            show_panel("Perceptions")
            expect(modal.get_by_role("region", name="Perceptions")).to_be_visible()
            expect(modal.get_by_role("region", name="Next encounter")).to_contain_text("expects from")
            expect(modal.locator('[data-pattern="expectations"] summary')).to_contain_text("Earlier predictions")
            assert actor.input_value() != target.input_value()
        show_panel("Motivations")
        expect(modal.locator(".profile-situation")).to_contain_text("Current situation")
        expect(modal.get_by_role("region", name="Motivations")).to_contain_text("Current priorities")
        expect(modal.locator('[data-pattern="intentions"] summary')).to_be_visible()
        show_panel("History")
        expect(modal.get_by_role("region", name="History")).to_contain_text("Turning points")
        for pattern in ["voice", "associations", "adaptations"]:
            group = modal.locator(f'[data-pattern="{pattern}"]')
            group.locator("summary").click()
            expect(group).to_have_attribute("open", "")
            assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
            group.locator("summary").click()
        show_panel("Comparison")
        plot = modal.get_by_role("region", name="Score comparison")
        expect(plot.locator("[data-series]")).to_have_count(5)
        expect(plot.locator("path[data-path]")).to_have_count(5)
        for key in ["manuscript", "author", "reading", "expressed", "perceived"]:
            toggle = plot.locator(f'[data-series="{key}"]')
            expect(toggle).to_have_attribute("aria-pressed", "true")
            toggle.click()
            expect(plot.locator(f'path[data-path="{key}"]')).to_have_count(0)
            toggle.click()
            expect(plot.locator(f'path[data-path="{key}"]')).to_have_count(1)
        expect(plot.locator("#profile-chart-trait")).to_be_enabled()
        capture("comparison-phone" if page.viewport_size == PHONE else "comparison")
        button("Several traits").click()
        expect(plot).to_have_attribute("data-view", "traits")
        add = plot.locator("#profile-chart-add")
        expect(add).to_be_enabled()
        prior = plot.locator("path[data-path]").count()
        add.select_option(index=1)
        expect(plot.locator("path[data-path]")).to_have_count(prior + 1)
        overlay = plot.get_by_role("checkbox", name="Overlay baselines")
        overlay.check()
        for key in ["manuscript", "author"]:
            expect(plot.locator(f'path[data-overlay="{key}"]')).to_have_count(prior + 1)
        capture("several-traits-phone" if page.viewport_size == PHONE else "several-traits")
        plot.locator(".plot-extras button").last.click()
        expect(plot.locator("path[data-path]")).to_have_count(prior)
        for source in ["author", "manuscript", "expressed", "perceived", "reading"]:
            plot.locator("#profile-chart-source").select_option(source)
            expect(plot).to_have_attribute("data-metric", source)
            expect(plot.locator("path[data-overlay]")).to_have_count(2 * prior if source == "reading" else 0)
        overlay.uncheck()
        if has_pair:
            plot.locator("#profile-chart-trait").select_option("directed:contempt")
            expect(plot).to_have_attribute("data-address", "directed:contempt")
            button("Both directions").click()
            expect(plot).to_have_attribute("data-view", "pair")
            table = plot.locator('table[data-comparison="directed:contempt"]')
            expect(table.locator("td")).to_have_count(10)
            expect(plot.locator("path[data-path]")).to_have_count(2)
            add.select_option("directed:trust")
            expect(plot.locator("path[data-path]")).to_have_count(4)
            expect(plot.locator('table[data-comparison="directed:trust"]')).to_be_visible()
            capture("two-directions-phone" if page.viewport_size == PHONE else "two-directions")
            button("Sources").click()
            expect(plot.locator("[data-series]")).to_have_count(5)
            show_panel("Graph")
            graph = modal.get_by_role("region", name="Relationship graph")
            expect(graph).to_have_attribute("data-focus", actor.input_value())
            expect(target).to_have_count(0)
            traits = graph.locator("#profile-graph-trait")
            if graph_preview is None:
                graph_preview = (actor.locator("option:checked").text_content(), traits.input_value(),
                                 graph.locator(".network-node").count())
            else:
                # The most recent edit may have changed the default actor on reopen.
                name, dimension, count = graph_preview
                if actor.locator("option:checked").text_content() != name:
                    select_actor(label=name)
                traits.select_option(dimension)
                expect(graph).to_have_attribute("data-dimension", dimension)
                expect(graph.locator(".network-node")).to_have_count(count)
            assert graph.locator(".network-node").count() <= 4
            assert graph.locator(".network-edge").count() <= 8
            assert set(dimensions).issubset(traits.locator("option").evaluate_all("items => items.map(i => i.value)"))
            capture("graph-phone" if page.viewport_size == PHONE else "graph")
            traits.select_option("powerImbalance")
            expect(graph).to_have_attribute("data-dimension", "powerImbalance")
            for metric in ("Manuscript", "Author", "Expressed", "Perceived", "Reading"):
                graph.locator("#profile-graph-source").select_option(metric)
                expect(graph).to_have_attribute("data-metric", metric)
            minute.fill("1")
            minute.press("Tab")
            expect(graph.locator("header")).to_contain_text("+1 min")
            button("Current moment").click()
            expect(minute).to_have_value("0")
            graph.locator("#profile-graph-search").fill("zzNoMatchingRolezz")
            expect(graph.locator(".profile-placeholder")).to_be_visible()
            expect(graph.locator(".network-edge")).to_have_count(0)
            button("Reset graph filters").click()
            expect(graph.locator("#profile-graph-search")).to_have_value("")
        scope(False)

    def edit(offset, amount, step, scope="UntilNextPoint"):
        at(offset)
        value.fill(str(amount))
        expect(modal.get_by_role("slider", name="Adjust percentage")).to_have_attribute("aria-valuetext", f"{amount}%")
        duration.select_option(scope)
        sudden.set_checked(step)
        button("Save point").click()
        expect(status).to_have_text("Point saved.")
        expect(value).to_have_value(str(amount))
        expect(button("Remove edit")).to_be_enabled()

    page.goto(shelf)
    page.get_by_role("button", name=f"Start a new reading of {title}", exact=True).click()
    page.wait_for_url("**/read/*")
    reading = urlsplit(page.url).path
    try:
        shortcut()
        expect(button("Personal")).to_have_attribute("aria-pressed", "true")
        scope(False)
        wait_for_estimates()
        capture("opening")
        button("Reasoning").click()
        expect(modal.get_by_role("region", name="Reading decisions")).to_be_visible()
        expect(modal).to_contain_text("No exchange recorded")
        expect(modal.locator(".timeline-fields")).to_have_count(0)
        scope(False)
        has_pair = actor.locator("option").count() > 1
        dashboard()
        wait_for_estimates()
        # A private point supersedes the shared score in just this reading.
        # Removing the private point restores the automatic estimate.
        estimate = modal.locator(".timeline-list button").filter(has_text=re.compile(r"≈\d+%$"))
        if wait_analysis and estimate.count():
            estimate.first.click()
            expect(estimate.first).to_have_attribute("aria-pressed", "true")
            if modal.locator(".curve-live b").text_content().startswith("≈"):
                shared = modal.locator(".curve-base b").text_content()
                expect(button("Save point")).to_be_enabled()
                value.fill("0")
                button("Save point").click()
                expect(status).to_have_text("Point saved.")
                expect(modal.locator(".curve-live b")).to_have_text("0%")
                expect(modal.locator(".curve-base b")).to_have_text(shared)
                button("Remove edit").click()
                expect(status).to_have_text("Edit removed.")
                expect(modal.locator(".curve-live b")).to_have_text(shared)
        unrated = modal.locator(".timeline-list details")
        if unrated.count() and modal.locator(".timeline-list strong").count():
            expect(unrated.locator("button").first).to_be_hidden()
            unrated.locator("summary").click()
            expect(unrated.locator("button").first).to_be_visible()
            unrated.locator("summary").click()
        if has_pair:
            scope(True)
            wait_for_estimates()
            capture("relationships")
            if target.locator("option").count() > 1:
                other, = target.select_option(index=1 if target.evaluate("e => e.selectedIndex === 0") else 0)
                expect(fields).to_have_attribute("data-target", other)
            select_actor(index=1 if actor.evaluate("e => e.selectedIndex === 0") else 0)
            scope(True)
            scope(False)
        who = actor.input_value()
        modal.locator("summary", has_text="Add a characteristic").click()
        modal.locator(".timeline-custom input").fill("Test steadiness")
        button("Select").click()
        expect(modal.locator(".timeline-detail .timeline-heading-row h3")).to_have_text("Test steadiness")
        expect(value).to_have_value("")
        expect(button("Save point")).to_be_disabled()
        value.fill("101")
        expect(button("Save point")).to_be_disabled()
        value.fill("0")
        expect(button("Save point")).to_be_enabled()
        if has_pair:
            button("Relationships").click()
            expect(modal.get_by_role("alert")).to_contain_text("Save the point")
            expect(value).to_have_value("0")
            expect(target).to_have_count(0)
            button("Discard changes").click()
            expect(value).to_have_value("")
        value.fill("-1")
        expect(button("Save point")).to_be_disabled()
        button("Discard changes").click()
        expect(value).to_have_value("")
        expect(button("Discard changes")).to_have_count(0)
        edit(0, 80, False)
        edit(15, 20, True)
        edit(45, 80, False, "FromHere")
        at(14)
        expect(value).to_have_value("80")
        at(30)
        expect(value).to_have_value("50")
        zoom = modal.get_by_role("button", name="Zoom into chapter")
        if zoom.is_visible():
            zoom.click()
        expect(modal.locator(".curve-axis")).to_contain_text("Minutes into chapter")
        expect(modal.locator(".curve-reading")).to_have_attribute("d", re.compile("H"))
        show_panel("Comparison")
        chart = modal.get_by_role("region", name="Score comparison")
        expect(chart.locator("#profile-chart-trait")).to_have_value("personal:testSteadiness")
        expect(chart.locator('[data-series="reading"] b')).to_have_text("50%")
        expect(chart.locator('[data-series="manuscript"] b')).to_have_text("Unknown")
        expect(chart.locator('[data-series="expressed"] b')).to_have_text("Unknown")
        expect(chart.locator('path[data-path="reading"]')).to_have_attribute("d", re.compile("H"))
        marker = chart.locator(".profile-marker").first
        marker.focus()
        marker.press("Enter")
        expect(minute).to_have_value("0")
        expect(chart.locator(".profile-chart-event")).to_contain_text("Private edit · 80%")
        button("Next event").click()
        expect(minute).to_have_value("15")
        expect(chart.locator(".profile-chart-event")).to_contain_text("Private edit · 20%")
        chart.locator("#profile-chart-events").select_option("edit")
        button("Focus this hour").click()
        expect(chart.get_by_role("slider", name="Select minute in chapter")).to_have_attribute("max", "59")
        button("Next event").click()
        expect(minute).to_have_value("45")
        expect(chart.locator('[data-series="reading"] b')).to_have_text("80%")
        button("Previous event").click()
        expect(minute).to_have_value("15")
        button("Whole chapter").click()
        capture("comparison-edit")
        scope(False)
        modal.locator('[data-trait="testSteadiness"]').click()
        at(30)
        expect(influence).to_be_checked()
        influence.uncheck()
        expect(status).to_have_text("Profile settings saved.")
        capture("curve")
        if has_pair:
            scope(True)
            expect(influence).to_be_checked()
            expect(modal.locator('[data-trait="testSteadiness"]')).to_have_count(0)
            scope(False)
            expect(influence).not_to_be_checked()
        page.keyboard.press("Escape")
        expect(modal).to_be_hidden()
        page.reload()
        shortcut()
        if actor.input_value() != who:
            select_actor(value=who)
        scope(False)
        expect(influence).not_to_be_checked()
        influence.check()
        expect(status).to_have_text("Profile settings saved.")
        modal.locator('[data-trait="testSteadiness"]').click()
        at(45)
        expect(duration).to_have_value("FromHere")
        duration.select_option("ChapterOnly")
        button("Save point").click()
        expect(status).to_have_text("Point saved.")
        expect(duration).to_have_value("ChapterOnly")
        at(15)
        expect(duration).to_have_value("UntilNextPoint")
        expect(value).to_have_value("20")
        expect(sudden).to_be_checked()
        # A private custom point must never prefill a shared author edit.
        # Verify the form on a live edition without saving an author value.
        if destination.locator('option[value="author"]').is_disabled():
            expect(modal).to_contain_text("Author baseline unavailable")
        else:
            destination.select_option("author")
            expect(button("Save author point")).to_be_disabled()
            expect(value).to_have_value("")
            expect(modal.locator(".timeline-warning")).to_contain_text("all readers")
            expect(influence).to_have_count(0)
            expect(modal.locator(".curve-edited")).to_have_count(0)
            value.fill("0")
            expect(button("Save author point")).to_be_enabled()
            button("Discard changes").click()
            expect(value).to_have_value("")
            destination.select_option("reading")
            expect(value).to_have_value("20")
        button("Remove edit").click()
        expect(status).to_have_text("Edit removed.")
        expect(value).to_have_value("80")
        page.keyboard.press("Escape")
        expect(modal).to_be_hidden()
        page.set_viewport_size(PHONE)
        open_more_tools(page).locator("[data-character-timeline-trigger]").click()
        expect(actor).to_be_enabled()
        expect_centred(modal)
        scope(False)
        dashboard()
        button("Reasoning").click()
        expect(modal.locator(".profile-inspector")).to_be_visible()
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        scope(False)
        compact = modal.locator(".timeline-mobile select")
        compact.select_option("greed")
        expect(modal.locator(".timeline-definition")).to_contain_text("wealth or possessions")
        compact.select_option("recklessness")
        expect(modal.locator(".timeline-definition")).to_contain_text("excessive risks")
        compact.select_option("deduction")
        expect(modal.locator(".timeline-definition")).to_contain_text("conclusions from clues")
        compact.select_option("anger")
        expect(modal.locator(".timeline-detail .timeline-heading-row h3")).to_have_text("Anger")
        capture("phone")
        if has_pair:
            scope(True)
            expect(compact.locator('option[value="beauty"]')).to_have_count(0)
            compact.select_option("revenge")
            expect(modal.locator(".timeline-detail .timeline-heading-row h3")).to_have_text("Desire for revenge")
            expect(modal.locator(".timeline-definition")).to_contain_text("this person")
            compact.select_option("contempt")
            expect(modal.locator(".timeline-detail .timeline-heading-row h3")).to_have_text("Contempt")
            capture("phone-relationships")
        page.set_viewport_size({"width": 320, "height": 720})
        scope(False)
        unrated_option = compact.locator('optgroup[label^="Unrated · "] option').first
        if unrated_option.count():
            key = unrated_option.get_attribute("value")
            label = unrated_option.text_content()
            compact.select_option(key)
            expect(modal.locator(".timeline-detail .timeline-heading-row h3")).to_have_text(label)
        capture("narrow")
        button("Close character profile").click()
        expect(modal).to_be_hidden()
        assert urlsplit(page.url).path == reading
        assert not errors, errors
    finally:
        page.goto(shelf)
        page.get_by_role("button", name=f"Expand readings for {title}", exact=True).click()
        row = page.locator(".reading-row").filter(has=page.locator(f'a[href^="{reading}"]'))
        expect(row).to_have_count(1)
        row.locator(".delete-reading").click()
        row.locator(".confirm-delete").click()
        expect(row).to_have_count(0)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("title")
    parser.add_argument("--base", default="http://127.0.0.1:5088")
    parser.add_argument("--captures", type=Path)
    parser.add_argument("--wait-analysis", action="store_true")
    args = parser.parse_args()
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        with local_reading(browser, args.base, LAPTOP) as page:
            check(page, args.base, args.title, args.captures, args.wait_analysis)
        browser.close()
        print("Passed profile access, personal and relationship scopes, interpolation, jumps, profile settings, reload, removal and mobile.")
