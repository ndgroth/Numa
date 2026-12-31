"""Check a natural exchange before editing, then a separate same-minute change."""
import re
import sys

from playwright.sync_api import expect, sync_playwright
from chapter_jump import open_test_passage
from profile_session import local_reading
from first_reader import LAPTOP, PHONE, reach_scene, show_actions


def check(page, base):
    shelf = base + "/bookshelf"
    modal = page.locator("#character-timeline")
    room = page.locator(".reading-room")
    question = "What do you make of this?"

    def button(label):
        return page.get_by_role("button", name=label, exact=True)

    def profile():
        page.keyboard.press("Control+Shift+P")
        expect(modal.locator("#timeline-actor")).to_be_enabled()
        expect(modal.locator("#timeline-actor option:checked")).to_have_text("Max")
        expect(modal.locator("#timeline-level")).to_have_value("reading")

    def curiosity():
        profile()
        trait = modal.locator('[data-trait="curiosity"]')
        if not trait.is_visible():
            trait.locator("xpath=ancestor::details[1]").locator("summary").click()
        trait.click()
        expect(trait).to_have_attribute("aria-pressed", "true")
        expect(modal.locator("#timeline-influence")).to_be_checked()
        expect(modal.locator("#timeline-minute")).to_have_value("0")

    def open_chapter(chapter):
        page.keyboard.press("Control+Shift+J")
        page.locator("#jump-chapter").select_option(str(chapter))
        page.locator("#jump-viewpoint").select_option(label="Max")
        button("Start debug reading").click()
        expect(page).not_to_have_url(original)
        open_test_passage(page)
        reach_scene(page)
        expect(page.locator(".chapter-number:visible")).to_contain_text(f"Chapter {chapter} ")

    def discard_debug_reading():
        page.keyboard.press("Control+Shift+J")
        button("Discard debug reading").click()
        button("Discard and return").click()
        expect(page).to_have_url(original)
        open_test_passage(page)
        expect(page.locator("#jump-chapter")).to_have_count(0)

    def inspect_action(chapter, label, kind):
        open_chapter(chapter)
        passage = page.locator("[data-paginate]")
        for _ in range(55):
            if passage.get_attribute("data-more-pages") is None:
                break
            passage.locator("[data-next-page]").click()
        show_actions(page)
        start = room.get_attribute("data-revision")
        page.locator("#reader-choices [data-choice-key]").filter(has_text=label).click()
        page.locator("[data-action-next]").click()
        changed = page.locator(f'.reading-room:not([data-revision="{start}"])')
        expect(button("Confirm decision").or_(changed)).to_be_attached()
        if button("Confirm decision").is_visible():
            button("Confirm decision").click()
        expect(room).not_to_have_attribute("data-revision", start)
        page.reload()
        open_test_passage(page)
        reach_scene(page)
        profile()
        button("Reasoning").click()
        receipt = modal.get_by_role("region", name="Recent evidence").locator(".profile-assessment").first
        expect(receipt).to_have_attribute("data-kind", kind)
        expect(receipt).to_contain_text(f"Ch. {chapter}")
        if receipt.get_attribute("open") is None:
            receipt.locator("summary").click()
        status = receipt.get_attribute("data-status")
        assert status in ("rated", "unavailable", "insufficient")
        citations = receipt.locator(".profile-citation").all_text_contents()
        assert bool(citations) == (status == "rated")
        assert all(4 <= len(text) <= 180 and "\n" not in text for text in citations)
        page.set_viewport_size(PHONE)
        expect(receipt).to_be_visible()
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        page.set_viewport_size(LAPTOP)
        page.keyboard.press("Escape")
        discard_debug_reading()

    def ask_and_reload():
        show_actions(page)
        targets = page.locator(".action-targets")
        if targets.get_attribute("open") is None:
            targets.locator("summary").click()
        page.locator(".reader-contact").filter(has_text="Karla").first.click()
        prompt = page.locator("#custom-action")
        expect(prompt).to_have_attribute("data-target", re.compile(".+"))
        listener = prompt.get_attribute("data-target")
        prior = room.get_attribute("data-revision")
        prompt.fill(question)
        page.locator(".custom-prompt button[type=submit]").click()
        expect(room).not_to_have_attribute("data-revision", prior)
        page.reload()
        open_test_passage(page)
        reach_scene(page)
        return listener

    def impressions(panel, speaker, observer):
        # A local inference can produce no scores or any supported subset.
        # Keep all evidence, including any extras inside the collapsed group.
        extra = panel.locator(".profile-more-cues:not([data-pattern])")
        if extra.count() and extra.get_attribute("open") is None:
            extra.locator("summary").click()
        expect(panel.locator(".profile-samples").filter(has_text="Familiarity")).to_have_count(0)
        expect(panel.locator('[data-pattern="dynamics"] [data-dimension]')).to_have_count(12)
        rows = {}
        previous = None
        compact = False
        for row in panel.locator("[data-comparison]").all():
            key = row.get_attribute("data-comparison")
            assert key and key not in rows
            title = row.locator("h4, h5")
            if row.get_attribute("data-scope") == "personal":
                expect(title).to_contain_text(f"{speaker} (personal)")
                expect(title).not_to_contain_text(f"toward {observer}")
            else:
                expect(title).to_contain_text(f"toward {observer}")
            citation = row.locator(".profile-citation")
            samples = row.locator(".profile-samples")
            if not row.locator('[data-rating="expressed"]').count():
                compact = True
                assert key in ("contempt", "dismissiveness")
                expect(panel.get_by_role("region", name="No current estimates")).to_be_visible()
                expect(row.locator('[data-rating="actual"]')).to_be_visible()
                expect(row.locator('[data-rating="perceived"]')).to_have_count(0)
                expect(citation).to_have_count(0)
                expect(samples).to_have_count(0)
                rows[key] = None
            else:
                assert not compact, "Observations should precede scores without a current estimate."
                expect(row).to_contain_text(f"How {observer} read it")
                expressed = row.locator('[data-rating="expressed"]').text_content()
                perceived = row.locator('[data-rating="perceived"]').text_content()
                assert all(re.fullmatch(r"≈(?:100|[1-9]?\d)%", score) for score in (expressed, perceived))
                expect(citation).to_be_visible()
                signal = row.locator(".profile-signal")
                kind = signal.get_attribute("data-kind")
                assert kind in ("dialogue", "witnessed", "heard")
                revision = int(re.search(r"Turn (\d+)", signal.locator("b").text_content()).group(1))
                assert previous is None or revision <= previous
                previous = revision
                expect(samples).to_contain_text(re.compile(r"[1-9]\d* direct cue"))
                expect(samples).to_contain_text("Estimated confidence ≈")
                excerpt = citation.text_content()
                assert excerpt.strip()
                rows[key] = (kind, revision, excerpt, expressed, perceived, samples.text_content())
        assert {"contempt", "dismissiveness"}.issubset(rows)
        return rows

    def evidence(panel, turn, reply):
        recent = panel.get_by_role("region", name="Recent evidence")
        expect(recent).to_be_visible()
        receipts = recent.locator(".profile-assessment")
        assert 1 <= receipts.count() <= 8
        revisions = [int(item.get_attribute("data-revision")) for item in receipts.all()]
        assert revisions == sorted(revisions, reverse=True)
        current = recent.locator(f'[data-kind="dialogue"][data-revision="{turn}"]')
        expect(current.first).to_be_visible()
        for item in current.all():
            status = item.get_attribute("data-status")
            summary = item.locator("summary")
            expect(summary).to_contain_text("Heard words")
            if item.get_attribute("open") is None:
                summary.click()
            citations = item.locator(".profile-citation")
            if status == "rated":
                assert 1 <= citations.count() <= 4
                expect(item).to_contain_text("Estimated confidence ≈")
                assert all(quote and (quote in question or quote in reply) for quote in citations.all_text_contents())
            else:
                assert status in ("insufficient", "unavailable")
                expect(summary).to_contain_text("Insufficient evidence" if status == "insufficient" else "Analysis unavailable")
                expect(citations).to_have_count(0)
                expect(item).not_to_contain_text("%")

    page.goto(shelf)
    button("Start a new reading of Nika").click()
    try:
        open_test_passage(page)
        page.get_by_role("button", name=re.compile("^Live the story")).click()
        expect(page.locator(".chapter-number")).to_contain_text("Chapter 1 ")
        original = page.url
        # Addressing a local contact must leave the published choice to
        # reveal a name available. Follow the actual route and reload it.
        page.keyboard.press("Control+Shift+J")
        page.locator("#jump-chapter").select_option("84")
        page.locator("#jump-viewpoint").select_option(label="Karla Reich")
        button("Start debug reading").click()
        expect(page).not_to_have_url(original)
        open_test_passage(page)
        reach_scene(page)
        expect(page.locator(".chapter-number:visible")).to_contain_text("Chapter 84 ")
        show_actions(page)
        prior = room.get_attribute("data-revision")
        page.locator("#reader-choices [data-choice-key]").filter(has_text="Call him Max").click()
        page.locator("[data-action-next]").click()
        changed = page.locator(f'.reading-room:not([data-revision="{prior}"])')
        expect(button("Confirm decision").or_(changed)).to_be_attached()
        if button("Confirm decision").is_visible():
            button("Confirm decision").click()
        expect(room).not_to_have_attribute("data-revision", prior)
        page.reload()
        open_test_passage(page)
        reach_scene(page)
        expect(page.locator(".chapter-number:visible")).to_contain_text("Chapter 85 ")
        discard_debug_reading()

        # A reviewed contact must survive a fresh read of the saved row.
        # The local address can be used without revealing the catalog ID.
        page.keyboard.press("Control+Shift+J")
        page.locator("#jump-chapter").select_option("35")
        page.locator("#jump-viewpoint").select_option(label="Max")
        button("Start debug reading").click()
        expect(page).not_to_have_url(original)
        open_test_passage(page)
        reach_scene(page)
        page.reload()
        open_test_passage(page)
        reach_scene(page)
        show_actions(page)
        targets = page.locator(".action-targets")
        if targets.get_attribute("open") is None:
            targets.locator("summary").click()
        page.locator(".reader-contact").filter(has_text="Karla").first.click()
        prompt = page.locator("#custom-action")
        expect(prompt).to_have_attribute("data-target", re.compile("^alias:"))
        start = room.get_attribute("data-revision")
        prompt.fill("What do you mean?")
        page.locator(".custom-prompt button[type=submit]").click()
        expect(room).not_to_have_attribute("data-revision", start)
        page.reload()
        open_test_passage(page)
        reach_scene(page)
        discard_debug_reading()

        # Record the observed cue before changing any private score.
        inspect_action(19, "Compare the two keys", "decision")
        inspect_action(90, "Stay bent over the scales", "witnessed")
        open_chapter(71)
        listener = ask_and_reload()
        profile()
        expect(modal.locator(".profile-relationship")).to_have_count(0)
        actor = modal.locator("#timeline-actor").input_value()
        button("Relationships").click()
        toward = modal.locator("#timeline-target")
        expect(toward).to_be_enabled()
        if toward.input_value() != listener:
            toward.select_option(listener)
        fields = modal.locator(".timeline-fields")
        expect(fields).to_have_attribute("data-target", listener)
        modal.locator(".profile-relationship > summary").click()
        pair = modal.get_by_role("region", name="Current relationship")
        expect(pair.locator("h3")).to_have_text("Max → Karla")
        expect(pair.locator(".profile-memory").first).to_contain_text("declined")
        opening = impressions(pair, "Max", "Karla")
        button("Swap direction").click()
        expect(fields).to_have_attribute("data-actor", listener)
        expect(fields).to_have_attribute("data-target", actor)
        expect(pair.locator("h3")).to_have_text("Karla → Max")
        source = pair.locator('[data-comparison="contempt"] .profile-score-source')
        expect(source).not_to_contain_text("Private override")
        dismissal = pair.locator('[data-comparison="dismissiveness"]')
        expect(dismissal.locator(".profile-score-source")).not_to_contain_text("Private override")
        expect(dismissal.locator('[data-rating="actual"]')).to_have_text(re.compile(r"^(?:(?:100|[1-9]?\d)%|Unknown)$"))
        event = pair.locator(".profile-observation")
        expect(event).to_contain_text("Observed by Max")
        expect(event).to_contain_text("declined")
        before = impressions(pair, "Karla", "Max")
        original_event = event.text_content()
        cue_turn = re.search(r"Turn (\d+)", original_event).group(1)
        assert all(row[2] in question for row in opening.values()
                   if row and row[:2] == ("dialogue", int(cue_turn)))
        page.set_viewport_size(PHONE)
        expect(pair).to_be_visible()
        assert impressions(pair, "Karla", "Max") == before
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        page.set_viewport_size(LAPTOP)

        # Editing the actor after delivery must leave the recorded exchange intact.
        contempt = modal.locator('[data-trait="contempt"]')
        if not contempt.is_visible():
            contempt.locator("xpath=ancestor::details[1]").locator("summary").click()
        contempt.click()
        expect(contempt).to_have_attribute("aria-pressed", "true")
        modal.locator("#timeline-value").fill("91")
        button("Save point").click()
        expect(modal.locator(".timeline-actions [role=status]")).to_have_text("Point saved.")
        expect(pair.locator('[data-contempt="actual"]')).to_have_text("91%")
        expect(source).to_have_text(f"Private override · after turn {cue_turn}")
        expect(event).to_have_text(original_event)
        assert impressions(pair, "Karla", "Max") == before
        expect(pair).to_contain_text("Current objectives")
        page.set_viewport_size(PHONE)
        expect(pair).to_be_visible()
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        page.set_viewport_size(LAPTOP)
        button("Reasoning").click()
        panel = modal.get_by_role("region", name="Reading decisions")
        reply = panel.locator(".profile-exchange blockquote").first
        expect(reply).to_be_visible()
        recorded = panel.locator(".profile-deliberation").first
        recorded.locator("summary").click()
        expect(recorded.locator("li.chosen")).to_have_count(1)
        expect(recorded).to_contain_text("Blocked")
        spoken = reply.text_content()
        assert all(row[2] in spoken for row in before.values()
                   if row and row[:2] == ("dialogue", int(cue_turn)))
        evidence(panel, cue_turn, spoken)
        page.set_viewport_size(PHONE)
        evidence(panel, cue_turn, spoken)
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        button("Perceptions").click()
        perception = modal.get_by_role("region", name="Perceptions")
        expect(perception).to_contain_text("How Max sees Karla")
        if any(before.values()):
            expect(perception.locator(".profile-perception").first).to_be_visible()
            perception.locator(".profile-history-row").first.click()
            plot = modal.get_by_role("region", name="Score comparison")
            expect(plot.locator("[data-series]")).to_have_count(5)
            expect(plot.locator(".profile-chart-event").first).to_be_visible()
            plot.locator("#profile-chart-events").select_option("observation")
            expect(plot.locator('.profile-chart-event[data-kind="observation"]').first).to_contain_text("Story minute")
            expect(plot.locator('[data-series="expressed"] b')).to_have_text(re.compile(r"≈\d+%"))
        else:
            expect(perception).to_contain_text("No current estimate")
        button("Motivations").click()
        expect(modal.locator(".profile-situation")).to_be_visible()
        button("History").click()
        expect(modal.get_by_role("region", name="History")).to_contain_text("Typical behavior")
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        button("Graph").click()
        graph = modal.get_by_role("region", name="Relationship graph")
        expect(graph).to_have_attribute("data-focus", listener)
        # The same person has a role label and a longer cast name. Searching
        # the latter must still reach a single node and both directions.
        chapter = modal.locator("#timeline-chapter")
        if chapter.evaluate("el => el.tagName === 'SELECT'"):
            chapter.select_option("1")
        else:
            chapter.fill("1")
            chapter.press("Tab")
        expect(graph.locator("header")).to_contain_text("Ch. 1 ·")
        graph.locator("#profile-graph-source").select_option("Manuscript")
        expect(graph).to_have_attribute("data-metric", "Manuscript")
        # The source calls this specific relationship "Femdom interest".
        # The shared graph presents its level under Domination.
        graph.locator("#profile-graph-trait").select_option("domination")
        expect(graph).to_have_attribute("data-dimension", "domination")
        expect(graph.locator('#profile-graph-trait option[value="femdom"]')).to_have_count(0)
        graph.locator("#profile-graph-search").fill("Max Morrow")
        expect(graph.locator(".network-results button").filter(has_text="Focus Max")).to_have_count(1)
        expect(graph.locator(".network-node")).to_have_count(1)
        expect(graph.locator(".network-node")).to_have_text("Max")
        expect(graph.locator('.network-edge[data-direction="from"]')).to_have_count(1)
        expect(graph.locator('.network-edge[data-direction="from"]')).to_contain_text("50%")
        # Confirm the reverse direction using an actually supported
        # measurement from the new edition, independently of affection.
        graph.locator("#profile-graph-trait").select_option("familiarity")
        expect(graph).to_have_attribute("data-dimension", "familiarity")
        expect(graph.locator(".network-node")).to_have_count(1)
        expect(graph.locator('.network-edge[data-direction="to"]')).to_have_count(1)
        button("Current moment").click()
        expect(graph.locator("header")).to_contain_text("Ch. 71 ·")
        graph.locator("#profile-graph-source").select_option("Reading")
        expect(graph).to_have_attribute("data-metric", "Reading")
        graph.locator("#profile-graph-trait").select_option("contempt")
        expect(graph).to_have_attribute("data-dimension", "contempt")
        graph.locator("#profile-graph-direction").select_option("from")
        expect(graph).to_have_attribute("data-direction", "from")
        edge = graph.get_by_role("button", name=re.compile(r"^Karla toward Max, Contempt, 91%$"))
        edge.focus()
        edge.press("Enter")
        expect(edge).to_have_attribute("aria-pressed", "true")
        detail = graph.get_by_role("region", name="Selected connection")
        expect(detail.locator("h4")).to_have_text("Karla → Max")
        expect(detail.locator('[data-score="Reading"]')).to_have_text("91%")
        expect(detail.locator('[data-score="Manuscript"]')).not_to_have_text("91%")
        expect(detail.locator('[data-score="Expressed"]')).to_have_text(before["contempt"][3] if before["contempt"] else "Unknown")
        expect(detail.locator('[data-score="Perceived"]')).to_have_text(before["contempt"][4] if before["contempt"] else "Unknown")
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        graph.locator(".network-tools summary").click()
        threshold = graph.locator("#profile-graph-minimum")
        threshold.fill("92")
        threshold.press("Tab")
        expect(edge).to_have_count(0)
        button("Clear filters").click()
        graph.locator("#profile-graph-search").fill("Max")
        expect(edge).to_be_visible()
        graph.locator(".network-node").filter(has_text=re.compile("^Max$")).click()
        expect(graph).to_have_attribute("data-focus", actor)
        graph.locator("#profile-graph-search").fill("Karla")
        graph.locator("#profile-graph-direction").select_option("to")
        expect(graph).to_have_attribute("data-direction", "to")
        expect(graph.locator('.network-edge[data-direction="from"]')).to_have_count(0)
        edge.click()
        expect(detail.locator("h4")).to_have_text("Karla → Max")
        page.set_viewport_size(LAPTOP)
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        button("Compare over time").click()
        expect(modal.locator("#profile-chart-trait")).to_have_value("directed:contempt")
        expect(modal.locator('[data-series="reading"] b')).to_have_text("91%")
        button("Both directions").click()
        table = modal.locator('table[data-comparison="directed:contempt"]')
        expect(table.locator("thead th")).to_have_text(["Measure", "Karla → Max", "Max → Karla"])
        expect(table.locator('tr[data-measure="reading"] td').first).to_have_text("91%")
        expect(table.locator('tr[data-measure="manuscript"] td').first).not_to_have_text("91%")
        expect(modal.locator('[data-series="series-0"] b')).to_have_text("91%")
        expect(modal.locator('[data-series="series-1"] b')).to_have_text(
            table.locator('tr[data-measure="reading"] td').last.inner_text())
        page.set_viewport_size(PHONE)
        expect(table).to_be_visible()
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        page.set_viewport_size(LAPTOP)
        page.keyboard.press("Escape")
        expect(modal).to_be_hidden()
        discard_debug_reading()

        # Use a fresh path for the same-minute adjustment before an exchange.
        open_chapter(71)
        curiosity()
        baseline = modal.locator(".curve-base b").text_content()
        modal.locator("#timeline-value").fill("60")
        expect(modal.get_by_role("slider", name="Adjust percentage")).to_have_attribute("aria-valuetext", "60%")
        button("Save point").click()
        expect(modal.locator(".timeline-actions [role=status]")).to_have_text("Point saved.")
        expect(modal.locator(".curve-live b")).to_have_text("60%")
        page.keyboard.press("Escape")
        expect(modal).to_be_hidden()
        ask_and_reload()
        curiosity()
        expect(modal.locator(".curve-base b")).to_have_text(baseline)
        expect(modal.locator(".curve-live b")).to_have_text("62%")
        button("Reasoning").click()
        panel = modal.get_by_role("region", name="Reading decisions")
        reply = panel.locator(".profile-exchange").first
        expect(reply).to_contain_text("Karla")
        expect(reply).to_contain_text("Refusal")
        expect(reply).to_contain_text("%")
        expect(panel.locator(".profile-effect").filter(has_text="Curiosity")).to_contain_text("60% → 62%")
        assert panel.locator(".profile-suggestion").count() <= 4
        page.set_viewport_size(PHONE)
        expect(panel).to_be_visible()
        assert modal.evaluate("d => d.scrollWidth <= d.clientWidth + 1")
        page.keyboard.press("Escape")
        expect(modal).to_be_hidden()
        expect(room).not_to_contain_text("Why did they react this way?")
    finally:
        # The browser context is new and has only these two temporary readings.
        page.set_viewport_size(LAPTOP)
        page.goto(shelf)
        button("Expand readings for Nika").click()
        rows = page.get_by_role("region", name="Readings of Nika").locator(".reading-row")
        expect(rows.first).to_be_visible()
        for count in range(rows.count(), 0, -1):
            rows.first.locator(".delete-reading").click()
            rows.first.locator(".confirm-delete").click()
            expect(rows).to_have_count(count - 1)


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        expect.set_options(timeout=20000)
        base = sys.argv[1] if len(sys.argv) > 1 else "http://127.0.0.1:5088"
        with local_reading(browser, base, LAPTOP) as page:
            check(page, base)
        browser.close()
        print("Passed decision evidence, witnessed actions, same-minute edits, relationship direction, reload and mobile inspection.")
