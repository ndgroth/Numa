"""Check the shared foundation offline, or pass disposable Web and Studio origins for Chromium."""
from pathlib import Path
import re
import sys
from urllib.parse import urlsplit

SRC = Path(__file__).resolve().parents[2] / "src"
CSS = SRC / "Numa.Web/wwwroot/numa.css"
LEGACY = re.compile(r"mudblazor|--mud-|\bMud(?:Theme|Popover|Dialog|Snackbar)Provider\b", re.I)


def check_sources():
    references = []
    for path in SRC.rglob("*"):
        if {"obj", "bin", "node_modules"}.intersection(path.parts) or path.suffix not in {
                ".cs", ".csproj", ".razor", ".cshtml", ".props", ".css", ".js", ".html"}:
            continue
        if LEGACY.search(path.read_text(encoding="utf-8-sig")):
            references.append(str(path.relative_to(SRC)))
    assert not references, references
    assert "--ink:" in CSS.read_text(encoding="utf-8")
    print("Source and host dependencies checked.")


def check_presentation(page):
    """The browser-only editor must never discard a revised file on validation failure."""
    import json
    from first_reader import expect_centred
    from playwright.sync_api import expect

    def choose(data):
        page.locator("#catalog-file").set_input_files({
            "name": "catalog.json", "mimeType": "application/json", "buffer": json.dumps(data).encode()
        })

    title = page.locator("#short-copy")
    choose({"tagline": "An evening at the theatre"})
    expect(title).to_have_value("An evening at the theatre")
    title.fill("The lights go down")
    choose({"tagline": "Another draft"})
    expect_centred(page.locator("#replace-catalog"))
    page.keyboard.press("Escape")
    expect(page.locator("#presentation-status")).to_contain_text("Kept your current draft")
    expect(title).to_have_value("The lights go down")
    choose({"presentation": {"version": 5}})
    expect(page.locator("#presentation-status")).to_contain_text("valid catalog.json")
    expect(title).to_have_value("The lights go down")
    choose({"tagline": "Next edition"})
    page.get_by_role("button", name="Open new file").click()
    expect(title).to_have_value("Next edition")
    title.fill("Opening night")
    with page.expect_download() as save:
        page.get_by_role("button", name="Download catalog.json").click()
    assert json.loads(save.value.path().read_text(encoding="utf-8"))["tagline"] == "Opening night"


def check_reconnect(browser, web):
    """Interrupt only this test tab. A restored circuit must leave Settings and focus intact."""
    from playwright.sync_api import expect

    sockets = []

    def connect(client):
        sockets.append((client, client.connect_to_server()))

    context = browser.new_context(reduced_motion="reduce")
    try:
        page = context.new_page()
        page.route_web_socket("**/_blazor*", connect)
        page.goto(web + "/bookshelf", wait_until="domcontentloaded")
        page.locator(".destinations [data-observe=settings]").click()
        settings = page.locator(".settings-dialog")
        expect(settings).to_be_visible()
        page.locator("#reader-country").focus()
        overlay = page.locator("#components-reconnect-modal")
        client, server = sockets[-1]
        context.set_offline(True)
        client.close(code=1001)
        server.close(code=1001)
        expect(overlay).to_be_visible(timeout=15000)
        expect(overlay.locator("[data-reload]")).to_be_visible()
        expect(page.locator("dialog:modal")).to_have_count(2)
        context.set_offline(False)
        expect(overlay).to_be_hidden(timeout=30000)
        assert len(sockets) >= 2
        expect(settings).to_be_visible()
        expect(settings.locator(":focus")).to_have_count(1)
        page.keyboard.press("Escape")
        expect(settings).to_be_hidden()
    finally:
        context.close()


def check_navigation(preview):
    """Selection stays visible while keyboard focus moves between tabs, rows and filters."""
    from playwright.sync_api import expect

    views = preview.get_by_role("group", name="Sample views")
    people = views.get_by_role("button", name="People")
    places = views.get_by_role("button", name="Places")
    expect(views.get_by_role("button", name="Notes")).to_be_disabled()
    expect(people).to_have_attribute("aria-pressed", "true")
    people.press("Tab")
    expect(places).to_be_focused()
    places.press("Enter")
    expect(people).to_have_attribute("aria-pressed", "false")
    expect(places).to_have_attribute("aria-pressed", "true")
    expect(places).to_have_css("font-weight", "650")
    expect(places).to_have_css("box-shadow", re.compile(r"-2px.*inset"))
    expect(places).to_have_css("outline-style", "solid")
    entries = preview.get_by_role("group", name="Sample entries")
    lighthouse = entries.get_by_role("button", name="Lighthouse")
    lighthouse.press("Space")
    expect(lighthouse).to_have_attribute("aria-pressed", "true")
    expect(lighthouse).to_have_css("box-shadow", re.compile(r"3px 0px.*inset"))
    chosen = preview.get_by_role("button", name="Show selected only")
    chosen.tap()
    expect(chosen).to_have_attribute("aria-pressed", "true")
    expect(entries.get_by_role("button")).to_have_count(1)
    expect(lighthouse).to_be_visible()
    chosen.tap()
    expect(entries.get_by_role("button")).to_have_count(2)


def check_experiences(preview, touch=False, empty=False, busy=False):
    """Use only the synthetic picker. No managed reading, playback or invite starts here."""
    from playwright.sync_api import expect
    panel = preview.locator("[data-experiences]")
    summary = panel.locator("summary")
    output = preview.locator("[data-sample-experience]")

    def activate(target):
        if touch:
            target.tap()
        else:
            target.press("Enter")

    activate(summary)
    expect(panel).to_have_attribute("open", "")
    expect(panel.locator("[data-experience]")).to_have_count(6)
    for mode in ("Read", "Explore", "Participate", "Live", "Listen", "Together"):
        control = panel.locator(f'[data-experience="{mode}"]')
        if busy or (empty and mode != "Read"):
            expect(control).to_be_disabled()
        elif mode == "Together":
            expect(control).to_have_attribute("href", "#sample-ai-heading")
        else:
            expect(control).to_be_enabled()
            activate(control)
            expect(output).to_have_text(mode)
    if empty:
        expect(panel).to_contain_text("No shared route")
        expect(panel).to_contain_text("Read-aloud is unavailable")
    assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(summary)
    expect(panel).not_to_have_attribute("open", "")


def check_reading_preferences(preview, touch=False):
    from playwright.sync_api import expect
    panel = preview.locator("[data-reading-preferences]")
    summary = panel.locator("summary")
    style = panel.get_by_role("combobox", name="Suggestion style")
    if touch:
        summary.tap()
    else:
        summary.press("Enter")
    expect(style).to_have_value("Standard")
    expect(panel).to_contain_text("turns off adaptation")
    expect(panel).to_contain_text("no AI or credits")
    assert summary.bounding_box()["height"] >= 44 and style.bounding_box()["height"] >= 44
    for mode, hint in (("Adaptive", "12 recent decisions"), ("Conversation", "conversations"),
                       ("Investigation", "following up on clues"), ("Journey", "between places"),
                       ("Quiet", "quiet actions"), ("Standard", "turns off adaptation")):
        style.select_option(mode)
        expect(summary).to_contain_text(mode)
        expect(panel.get_by_role("status")).to_contain_text(hint)
        expect(panel.get_by_role("alert")).to_have_count(0)
        if mode == "Adaptive":
            expect(panel.locator("dd")).to_have_text(["5", "4", "3", "7"])
        else:
            expect(panel.locator("dd")).to_have_count(0)
        assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    summary.press("Enter")
    expect(style).to_be_hidden()


def check_reading_models(preview):
    from playwright.sync_api import expect
    picker = preview.get_by_role("combobox", name="Writing model")
    prepare = preview.locator("#generation-prepare")
    review = preview.locator("#generation-review")
    profiles = preview.locator("#generation-profiles")
    reconcile = preview.get_by_role("checkbox", name="Keep later passages consistent")
    director = preview.get_by_role("checkbox", name="AI literary director", exact=True)
    journal = preview.get_by_role("checkbox", name="Character journal", exact=True)
    expect(picker).to_have_value("local")
    expect(prepare).to_be_checked()
    expect(review).not_to_be_checked()
    expect(profiles).not_to_be_checked()
    expect(reconcile).not_to_be_checked()
    expect(director).not_to_be_checked()
    expect(journal).not_to_be_checked()
    picker.press("Tab")
    expect(prepare).to_be_focused()
    prepare.press("Space")
    expect(prepare).not_to_be_checked()
    review.tap()
    expect(review).to_be_checked()
    expect(profiles).not_to_be_checked()
    profiles.press("Space")
    expect(profiles).to_be_checked()
    expect(reconcile).not_to_be_checked()
    reconcile.tap()
    expect(reconcile).to_be_checked()
    expect(preview.locator("#generation-profiles-cost")).to_contain_text("without credits")
    expect(preview.locator("#generation-reconcile-cost")).to_contain_text("without credits")
    director.press("Space")
    expect(director).to_be_checked()
    expect(journal).not_to_be_checked()
    journal.tap()
    expect(journal).to_be_checked()
    for key in ("director", "journal"):
        expect(preview.locator(f"#generation-{key}-cost")).to_contain_text("without credits")
    picker.select_option("sample/writer")
    expect(prepare).to_have_count(0)
    expect(review).not_to_be_checked()
    expect(profiles).not_to_be_checked()
    expect(reconcile).not_to_be_checked()
    expect(preview.locator("#generation-reconcile-help")).to_contain_text("before you see it")
    expect(preview.locator("#generation-reconcile-cost")).to_contain_text("turn and reading limits")
    expect(director).not_to_be_checked()
    expect(journal).not_to_be_checked()
    expect(preview.locator("#generation-director-help")).to_contain_text("foreshadow")
    expect(preview.locator("#generation-journal-help")).to_contain_text("first-person")
    for key in ("director", "journal"):
        expect(preview.locator(f"#generation-{key}-cost")).to_contain_text("turn and reading limits")
    director.tap()
    journal.press("Space")
    expect(director).to_be_checked()
    expect(journal).to_be_checked()
    reconcile.press("Space")
    expect(reconcile).to_be_checked()
    expect(profiles).not_to_be_checked()
    expect(preview.locator("#generation-profiles-cost")).to_contain_text("even if a result is rejected")
    expect(preview.locator("#generation-review-help")).to_contain_text("after a choice is saved")
    expect(preview.locator("#generation-review-help")).to_contain_text("credits within your limits")
    assert picker.evaluate("n => n.getBoundingClientRect().right <= n.parentNode.getBoundingClientRect().right + 1")
    profiles.tap()
    expect(profiles).to_be_checked()
    expect(review).not_to_be_checked()
    review.tap()
    expect(review).to_be_checked()
    picker.select_option("local")
    expect(prepare).to_be_checked()
    expect(director).not_to_be_checked()
    expect(journal).not_to_be_checked()
    expect(review).not_to_be_checked()
    expect(profiles).not_to_be_checked()
    expect(reconcile).not_to_be_checked()
    picker.select_option("")
    expect(profiles).to_have_count(0)
    expect(reconcile).to_have_count(0)
    expect(director).to_have_count(0)
    expect(journal).to_have_count(0)
    picker.select_option("local")
    expect(prepare).to_be_checked()


def check_reflections(preview):
    from playwright.sync_api import expect
    reflections = preview.get_by_role("region", name="Reflections", exact=True)
    entries = reflections.get_by_role("listitem")
    expect(entries).to_have_count(2)
    expect(entries.first).to_contain_text("AI-written in Ada’s voice")
    expect(entries.first).to_contain_text("Chapter 3")
    expect(entries.first).to_contain_text("I left the observatory key")
    recent = reflections.get_by_role("button", name="Revisit turn 12")
    earlier = reflections.get_by_role("button", name="Revisit turn 7")
    recent.tap()
    expect(preview).to_contain_text("Selected turn 12 in the sample timeline.")
    earlier.press("Enter")
    expect(preview).to_contain_text("Selected turn 7 in the sample timeline.")
    return reflections, entries, recent, earlier


def check_intentions(preview, *, touch=False, empty=False):
    from playwright.sync_api import expect
    panel = preview.locator("[data-intentions]")
    add = panel.get_by_role("button", name="Add intention")
    if empty:
        expect(panel.locator("[data-intention]")).to_have_count(0)
        expect(panel).to_contain_text("No intentions recorded")
        return
    for status in ("active", "completed", "suspended", "abandoned"):
        expect(panel.locator(f'[data-intention="{status}"]')).to_have_count(1)
    if touch:
        add.tap()
    else:
        add.press("Enter")
    goal = panel.get_by_label("What do you want to do?")
    expect(goal).to_be_focused()
    expect(panel.get_by_role("button", name="Save intention")).to_be_disabled()
    goal.fill("A" * 240)
    assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    panel.get_by_role("button", name="Cancel", exact=True).press("Enter")
    expect(panel.locator("h3").first).to_be_focused()
    active = panel.locator('[data-intention="active"]')
    active.get_by_role("button", name="Abandon", exact=True).click()
    cancel = active.get_by_role("button", name="Cancel", exact=True)
    expect(cancel).to_be_focused()
    cancel.press("Escape")
    expect(active.get_by_role("button", name="Abandon", exact=True)).to_be_visible()


def check_shared_observations(preview, *, touch=False, empty=False):
    from playwright.sync_api import expect
    sample = preview.locator("[data-sample-shared-history]")
    receipts = sample.locator("[data-shared-observations]")
    summary = receipts.locator("summary")
    expect(summary).to_contain_text(f"{0 if empty else 17} story minutes elapsed")
    if touch:
        summary.tap()
    else:
        summary.press("Enter")
    expect(receipts).to_have_attribute("open", "")
    if empty:
        expect(receipts).to_contain_text("No new observations for this role yet.")
    else:
        notes = receipts.locator("p")
        expect(notes).to_have_count(2)
        expect(notes.first).to_contain_text("Minute 17")
        expect(notes.first).to_contain_text("The gatekeeper collected my permit")
        expect(notes.last).to_contain_text("Minute 4")
        expect(notes.last).to_contain_text("A green stamp appeared on my permit.")
    assert sample.evaluate("node => node.scrollWidth <= node.clientWidth + 1")
    summary.press("Enter")
    expect(receipts).not_to_have_attribute("open", "")
    switch = sample.get_by_role("button", name="Search saved pages", exact=True)
    if touch:
        switch.tap()
    else:
        switch.press("Enter")
    expect(receipts).to_have_count(0)
    expect(sample).not_to_contain_text("The gatekeeper collected my permit")
    sample.get_by_role("button", name="Search my journal", exact=True).press("Enter")
    expect(summary).to_be_visible()
    if not empty:
        check_shared_permissions(preview, touch)


def check_shared_permissions(preview, touch):
    from playwright.sync_api import expect
    panel = preview.locator("[data-sample-shared-permissions]")

    def activate(control):
        # A keyboard press can race the Blazor render enabling the next
        # control after an input event. Exercise only an actionable control.
        expect(control).to_be_visible()
        expect(control).to_be_enabled()
        if touch:
            control.tap()
        else:
            control.press("Enter")

    def button(label):
        return panel.get_by_role("button", name=label, exact=True)

    current, ending = panel.locator("[data-shared-coordination] summary").all()
    activate(current)
    panel.get_by_label("Goal for Rin", exact=True).fill("Reach the far bank")
    activate(button("Save private goal"))
    expect(panel.get_by_role("status")).to_contain_text("Reach the far bank")
    expect(button("Allow this move once")).to_be_disabled()
    panel.get_by_role("combobox", name="Reader playing", exact=True).select_option("1")
    panel.get_by_role("combobox", name="My move", exact=True).select_option("0")
    activate(button("Allow this move once"))
    expect(panel).to_contain_text("Mara can confirm your move once")
    activate(button("Revoke permission"))
    expect(panel).not_to_contain_text("Mara can confirm your move once")
    activate(button("Clear goal"))
    expect(panel).not_to_contain_text("Reach the far bank")
    activate(current)
    activate(ending)
    activate(button("Join group review"))
    expect(panel).to_contain_text("17 story minutes together")
    expect(panel).not_to_contain_text("Reach the far bank")
    assert panel.evaluate("node => node.scrollWidth <= node.clientWidth + 1")
    activate(button("Withdraw my agreement"))
    expect(panel).not_to_contain_text("17 story minutes together")
    activate(ending)


def check_afterword(preview, epilogue, touch=False):
    from playwright.sync_api import expect
    panel = preview.locator("[data-afterword]")
    summary = panel.locator(":scope > summary")
    expect(summary).to_have_text("After the last page")
    expect(panel).not_to_have_attribute("open", "")
    if touch:
        summary.tap()
    else:
        summary.press("Enter")
    expect(panel).to_have_attribute("open", "")
    expect(panel.locator("[data-afterword-epilogue]")).to_have_count(1 if epilogue else 0)
    if epilogue:
        expect(panel.locator("[data-afterword-epilogue]")).to_contain_text("The brass key was warm")
        expect(panel.locator("[data-closing-material]")).to_contain_text("beside the charts")
        reply = panel.locator("[data-closing-reply]")
        reply.locator("summary").click()
        expect(reply.locator("blockquote")).to_contain_text("as we agreed")
        reply.locator("summary").click()
    moments = panel.locator("[data-afterword-decision]")
    expect(moments).to_have_count(2)
    expect(moments.first).to_contain_text("Chapter 2")
    expect(moments.last).to_contain_text("I left the observatory key with Eli.")
    expect(panel).to_contain_text("Eli agreed to take the evening watch.")
    expect(panel).to_contain_text("Who lit the lamp on the peninsula?")
    visit = panel.get_by_role("button", name="Open turn 7 in journal", exact=True)
    assert min(visit.bounding_box()["height"], summary.bounding_box()["height"]) >= 44
    if touch:
        visit.tap()
    else:
        visit.press("Enter")
    expect(preview).to_contain_text("Opened turn 7 from the ending.")
    assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    summary.press("Enter")
    expect(visit).to_be_hidden()


def check_agent_communication(dashboard, touch=False, cancelled=False):
    from playwright.sync_api import expect
    details = dashboard.locator("[data-ai-exchanges]")
    summary = details.locator("summary")
    expect(summary).to_contain_text("Agent communication")
    expect(summary).to_contain_text(("0" if cancelled else "1") + " waiting")
    expect(summary).to_contain_text("6 total")
    if touch:
        summary.tap()
    else:
        summary.press("Enter")
    expect(details).to_have_attribute("open", "")
    answered = details.locator('[data-ai-exchange][data-kind="Question"][data-status="Answered"]')
    expect(answered).to_contain_text("Memory asked Continuity editor")
    expect(answered.locator("[data-ai-reply]")).to_contain_text("Reply from Continuity editor to Memory")
    expect(answered.locator("[data-ai-parent]")).to_contain_text("Part of Check the latest reflection")
    expect(details.locator('[data-status="Declined"] [data-ai-reply]')).to_contain_text("declined")
    expect(details.locator('[data-status="Failed"]')).to_contain_text("Check earlier details")
    updates = details.locator('[data-ai-exchange][data-kind="Notification"][data-status="Delivered"]')
    expect(updates).to_have_count(2)
    for row, name in enumerate(("Literary director", "Prose writer")):
        expect(updates.nth(row)).to_contain_text(f"Orchestrator sent an update to {name}")
        expect(updates.nth(row)).to_contain_text("Chapter 6")
        expect(updates.nth(row)).to_contain_text("Chapter plan ready")
    expect(updates.locator("[data-ai-reply]")).to_have_count(0)
    if cancelled:
        expect(details.locator('[data-status="Cancelled"]')).to_contain_text("Check the latest reflection")
    else:
        expect(details.locator('[data-status="Waiting"]')).to_contain_text("Waiting for Memory to reply")
        expect(dashboard.locator("[data-ai-active] [data-ai-job-exchange]")).to_contain_text("Character journal to Memory")
    assert not re.search(r"\b[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\b", details.inner_text(), re.I)
    assert details.evaluate("node => node.scrollWidth <= node.clientWidth + 1")
    assert summary.bounding_box()["height"] >= 44
    return details


def check_character_observatory(details, activate, empty):
    from playwright.sync_api import expect

    panel = details.locator("[data-character-observatory]")
    summary = panel.locator(":scope > summary")
    activate(summary)
    expect(panel).to_have_attribute("open", "")
    assert summary.bounding_box()["height"] >= 44
    journey = panel.locator("[data-relationship-journey]")
    matrix = panel.get_by_role("table", name="Current knowledge", exact=True)
    if empty:
        expect(panel).to_contain_text("No character evidence available yet.")
        expect(journey).to_have_count(0)
        expect(matrix).to_have_count(0)
    else:
        picker = panel.get_by_role("combobox", name="Relationship", exact=True)
        expect(picker.locator("option")).to_have_text(["Ada toward Eli", "Eli toward Ada"])
        expect(journey).to_contain_text("support after a breach")
        expect(journey.get_by_role("img")).to_have_accessible_name("Relationship history from turn 2 to turn 12")
        points = journey.locator("svg circle")
        expect(points).to_have_count(4)
        xs = points.evaluate_all("nodes => nodes.map(n => Number(n.getAttribute('cx')))")
        assert xs == sorted(set(xs))
        expect(journey).to_contain_text("Recorded on turns 2, 7, 9, 12")
        path = panel.locator("[data-information-path]")
        expect(path.locator("li b")).to_have_text(["Another speaker to Eli", "Eli to Ada"])
        expect(path).to_contain_text("Different interpretation")
        projects = panel.locator("[data-personal-project]")
        expect(projects).to_have_count(2)
        expect(projects.first).to_contain_text("Honour commitment · active")
        expect(projects.first).to_contain_text("12 story minutes left")
        expect(projects.first.locator("dd")).to_have_text(["Turn 7", "Turn 12", "2", "Minute 120"])
        expect(projects.last).to_contain_text("Recover equipment")
        expect(matrix.get_by_role("rowheader")).to_have_text(["Ada", "Eli"])
        expect(matrix.locator("td")).to_have_text(["1", "0", "1", "0", "1", "0"])
        for value in ("unlisted-sender", "Withheld example", "observer", "keeper"):
            assert value not in panel.inner_html()
        overflow = panel.evaluate("""n=>Array.from(n.querySelectorAll("*")).filter(c=>c.getBoundingClientRect().right>n.getBoundingClientRect().right+1)
            .slice(0,8).map(c=>[c.tagName,c.className.toString(),c.clientWidth,c.scrollWidth,n.clientWidth])""")
        assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1"), overflow
        picker.select_option("1")
        expect(journey).to_contain_text("sustained support")
        expect(points).to_have_count(3)
        expect(path).to_have_count(0)
        expect(projects).to_have_count(0)
        expect(panel).to_contain_text("No verified exchanges leading to Eli.")
        picker.select_option("0")
        expect(path).to_have_count(1)
    activate(summary)


def check_evaluation_lab(details, activate, empty):
    """Only score synthetic gallery material. The order is deliberately unpredictable."""
    from playwright.sync_api import expect

    voices = details.locator("[data-voice-review]")
    activate(voices.locator(":scope > summary"))
    if empty:
        expect(voices).to_contain_text("Two identifiable speakers")
    else:
        activate(voices.get_by_role("button", name="Start voice review"))
        expect(details.locator("[data-inspect-evaluation]")).to_have_count(0)
        expect(voices).to_contain_text("Who said this?")
        expect(voices.locator("select")).to_have_count(9)
        voices.locator("select").nth(0).select_option(label="Eli")
        voices.locator("select").nth(1).select_option(label="AI")
        voices.locator("select").nth(2).select_option("4")
        activate(voices.get_by_role("button", name="Record judgment"))
        activate(voices.get_by_role("button", name="Reveal results"))
        expect(details.locator("[data-inspect-evaluation]")).to_have_count(1)
        expect(voices).to_contain_text("heard as Eli")
        expect(voices).to_contain_text("Emotional authenticity")
        activate(voices.get_by_role("button", name="Clear judgments"))
    activate(voices.locator(":scope > summary"))
    lab = details.locator("[data-inspect-evaluation]")
    summary = lab.locator(":scope > summary")
    activate(summary)
    expect(summary).to_contain_text("Comparisons · 0")
    start = lab.locator("[data-evaluation-start]")
    inputs = lab.locator("[data-evaluation-input]")
    source = lab.locator("#evaluation-source")
    if empty:
        expect(lab).to_contain_text("No saved revisions to compare")
        expect(source).to_have_value("-1")
        expect(inputs).to_have_count(2)
        activate(start)
        expect(lab.get_by_role("alert")).to_contain_text("Both fields are required")
        activate(summary)
        return

    def button(name):
        return lab.get_by_role("button", name=name, exact=True)

    passages = lab.locator("[data-evaluation-passage]")
    standings = lab.locator("[data-evaluation-scores] li")
    vote = lab.locator("[data-evaluation-vote]")
    choice = lab.locator("#evaluation-winner")

    def score(scores, preferred):
        expect(passages).to_have_count(len(scores))
        expect(details.locator("[data-inspect-prose], [data-inspect-quality], [data-inspect-health]")).to_have_count(0)
        expect(lab.locator("[data-evaluation-label], textarea, input, [data-evaluation-scores]")).to_have_count(0)
        expect(vote).to_be_disabled()
        expect(lab.get_by_role("heading", name="Blind review")).to_be_focused()
        for i, rating in enumerate(scores):
            fields = passages.nth(i).get_by_role("combobox")
            expect(fields).to_have_count(6)
            for j in range(6):
                fields.nth(j).select_option(str(rating))
        expect(vote).to_be_disabled()
        choice.select_option(str(preferred))
        expect(vote).to_be_enabled()
        assert lab.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
        activate(vote)
        expect(lab.locator("[data-evaluation-label]")).to_have_count(len(scores))
        expect(vote).to_have_count(0)
        expect(details.locator("[data-inspect-prose]")).to_have_count(1)

    expect(source).to_have_value("0")
    expect(inputs).to_have_count(0)
    activate(start)
    score([5, 2], 0)
    expect(standings).to_have_count(2)
    first = standings.first.locator("strong").inner_text()
    assert first in ("Original", "Saved reading")
    expect(passages.first.locator("[data-evaluation-label]")).to_contain_text(first)
    expect(standings.first.locator("dd")).to_have_text(["1", "1", "0", "5.00 / 5"])
    activate(button("Next comparison"))
    source.select_option("-1")
    lab.get_by_role("checkbox", name="Add a third passage").check()
    expect(inputs).to_have_count(3)
    for i, (name, text) in enumerate(((first, "The sky was pale."), ("Harbour", "The sun had risen."),
                                      ("Harbour", "Dawn broke above the cliffs."))):
        inputs.nth(i).locator("input").fill(name)
        inputs.nth(i).locator("textarea").fill(text)
    activate(start)
    expect(lab.get_by_role("alert")).to_contain_text("different label")
    inputs.last.locator("input").fill("Meridian")
    activate(start)
    expect(passages).to_have_count(3)
    assert all(label not in lab.inner_html() for label in (first, "Harbour", "Meridian"))
    score([3, 3, 3], -1)
    expect(summary).to_contain_text("Comparisons · 2")
    expect(standings).to_have_count(4)
    expect(standings.filter(has_text=first).locator("dd")).to_have_text(["2", "1", "1", "4.00 / 5"])
    activate(button("Clear session"))
    activate(button("Keep session"))
    expect(standings).to_have_count(4)
    activate(button("Clear session"))
    activate(button("Clear now"))
    expect(standings).to_have_count(0)
    expect(summary).to_contain_text("Comparisons · 0")
    expect(inputs.first.locator("textarea")).to_have_value("")
    import json
    timed = lab.locator("[data-writing-import]")
    activate(timed.locator("summary"))
    timed.locator("textarea").fill(json.dumps(dict(version=1, task="Journal", language="English", length="short",
        context="The lamp was lit.", candidates=[dict(label=name, text=text, measurement=dict(
            milliseconds=ms, inputTokens=77, outputTokens=13, resident=True))
            for name, text, ms in [("Amber", "I lit the lamp.", 212), ("Pine", "I struck a match.", 410)]])))
    activate(button("Review timed drafts"))
    expect(passages).to_have_count(2)
    assert "Amber" not in lab.inner_html() and "Pine" not in lab.inner_html()
    score([4, 5], 1)
    expect(passages.filter(has_text="Amber")).to_contain_text("212 ms")
    activate(button("Clear session"))
    activate(button("Clear now"))
    expect(standings).to_have_count(0)
    activate(summary)


def check_integration_health(details, activate, empty):
    """Developer-only reading snapshot with independent capability gates."""
    from playwright.sync_api import expect
    panel = details.locator("[data-inspect-health]")
    summary = panel.locator(":scope > summary")
    expect(summary).to_contain_text("Integration health")
    activate(summary)
    expect(panel).to_have_attribute("open", "")
    assert summary.bounding_box()["height"] >= 44
    alerts = panel.locator("[data-health-alerts]")
    routes = panel.locator("[data-agent-contacts]")
    activate(routes.locator("summary"))
    if empty:
        expect(routes).to_contain_text("No routing information")
    else:
        expect(routes).to_contain_text("Reflect on a confirmed decision")
        routes.get_by_role("combobox", name="Agent", exact=True).select_option(label="Media director")
        expect(routes).to_contain_text("Check cue placement and playback layers")
        expect(routes).to_contain_text("Assess the visible scene and inset anchors")
        expect(routes).to_contain_text("Answered · 2")
        routes.get_by_role("combobox", name="Direction", exact=True).select_option("in")
        expect(routes.locator("[data-agent-contact]")).to_have_count(1)
        expect(routes).to_contain_text("Plan media for the displayed words")
        assert routes.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(routes.locator("summary"))
    if empty:
        expect(alerts).to_contain_text("No operational alerts")
    else:
        expect(summary).to_contain_text("2 alerts")
        expect(alerts.locator("li")).to_have_count(2)
        expect(alerts).to_contain_text("Warning · Hosted credits")
    for key, no_data, evidence in [
        ("checkpoints", "No saved handoffs", "Turn 7 · Chapter 2 · Check a confirmed consequence"),
        ("reconciliation", "No hosted ledger", "remain unverified"),
        ("edition", "No edition measurements", "9 of 12 · 75%"),
    ]:
        area = panel.locator(f"[data-health-{key}]")
        heading = area.locator("summary")
        activate(heading)
        expect(area).to_contain_text(no_data if empty else evidence)
        if not empty and key == "reconciliation":
            expect(area.locator("dd")).to_have_text(["5", "1", "1", "€0.02"])
            expect(area).to_contain_text("zero-cost releases")
        if not empty and key == "edition":
            expect(area).to_contain_text("Not applicable")
        if not empty and key == "checkpoints":
            expect(area).to_contain_text("Memory → Continuity editor")
        assert area.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
        activate(heading)
    if empty:
        expect(panel).to_contain_text("No integration details")
        expect(panel.get_by_role("combobox")).to_have_count(0)
    else:
        matches = panel.locator("[data-health-item]")
        status = panel.get_by_role("status")
        reset = panel.get_by_role("button", name="Clear filters")

        def choose(label, value):
            field = panel.get_by_role("combobox", name=label, exact=True)
            assert field.bounding_box()["height"] >= 44
            field.select_option(value)

        expect(summary).to_contain_text("1 active · 9 total")
        expect(matches).to_have_count(8)
        activate(panel.get_by_role("button", name="Next", exact=True))
        expect(matches).to_have_count(1)
        expect(matches).to_contain_text("Continuity editor")
        assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
        for label, expected in (("Application availability", "Unavailable"), ("Book support", "Unsupported"),
                                ("Author permission", "Restricted"), ("Reader setting", "Disabled")):
            choose(label, "no")
            expect(matches).to_have_count(1)
            expect(matches).to_have_attribute("data-status", expected)
            activate(reset)
            expect(matches).to_have_count(8)

        choose("Runtime status", "Ready")
        expect(matches).to_have_count(2)
        choose("Recent evidence", "no")
        expect(matches).to_have_count(1)
        expect(matches).to_contain_text("Prose writer")
        expect(matches).to_contain_text("Depends on Memory, Continuity editor.")
        choose("Depends on", "Speech")
        expect(status).to_contain_text("No integrations match")
        expect(matches).to_have_count(0)
        activate(reset)
        choose("Depends on", "Memory")
        expect(matches).to_have_count(3)
        choose("Recent evidence", "yes")
        expect(matches).to_have_count(1)
        expect(matches).to_contain_text("Character journal")
        expect(matches.locator("dd")).to_have_text(["Available", "Supported", "Allowed", "Enabled", "2"])
        expect(panel).to_contain_text("may have run earlier")
        activate(reset)
        expect(matches).to_have_count(8)
        assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(summary)


def check_ai_dashboard(dashboard, touch=False, empty=False):
    """Use the production component with the Development gallery's synthetic data."""
    from playwright.sync_api import expect

    def activate(control):
        if touch:
            control.tap()
        else:
            control.press("Enter")

    def expand(area):
        summary = area.locator(":scope > summary")
        activate(summary)
        expect(area).to_have_attribute("open", "")
        assert summary.bounding_box()["height"] >= 44
        return summary

    def value(area, label, expected):
        name = area.locator("dt").filter(has_text=re.compile("^" + re.escape(label) + "$"))
        expect(name.locator("..").locator("dd")).to_have_text(expected)

    network = dashboard.locator("[data-ai-network]")
    fold = expand(network)
    if empty:
        expect(network).to_contain_text("No exchanges to connect")
    else:
        links = network.locator("[data-ai-link]")
        expect(links).to_have_count(6)
        expect(network.get_by_role("img")).to_have_accessible_name(re.compile("Memory to Continuity editor"))
        expect(network.locator("[data-ai-link][marker-start]")).to_have_count(1)
        focus = network.get_by_role("combobox", name="Focus on an agent")
        focus.select_option("Memory")
        expect(links).to_have_count(2)
        expect(network.get_by_role("img")).to_have_accessible_name(re.compile("Character journal to Memory"))
        focus.select_option("")
        expect(links).to_have_count(6)
        assert network.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(fold)
    timeline = dashboard.locator("[data-ai-timeline]")
    fold = expand(timeline)
    if empty:
        expect(timeline).to_contain_text("No model requests to time")
    else:
        expect(timeline.locator("[data-ai-timing]")).to_have_count(4)
        finished = timeline.locator('[data-ai-timing][data-status="Completed"]')
        expect(finished).to_contain_text("Queue 1 s")
        expect(finished).to_contain_text("Run 9 s")
        expect(finished.locator(".ai-inference-wait")).to_be_visible()
        expect(finished.locator(".ai-inference-run")).to_be_visible()
        expect(timeline.locator('[data-status="Running"] [data-ai-timeline-stop]')).to_have_count(0)
        assert timeline.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(fold)
    latency = dashboard.locator("[data-ai-turn-times]")
    fold = expand(latency)
    if empty:
        expect(latency).to_contain_text("No successful decisions")
    else:
        expect(latency.locator("[data-ai-turn-kind]")).to_have_count(4)
        value(latency.locator('[data-ai-turn-kind="All"]'), "Turns", "36")
        value(latency.locator('[data-ai-turn-kind="All"]'), "Median", "920 ms")
        value(latency.locator('[data-ai-turn-kind="Prepared"]'), "p95", "920 ms")
        value(latency.locator('[data-ai-turn-kind="Custom"]'), "p95", "16.4 s")
        assert latency.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(fold)
    media = dashboard.locator("[data-page-media]")
    fold = expand(media)
    if empty:
        expect(media).to_contain_text("Awaiting page")
    else:
        expect(media).to_contain_text("Words 121–280")
        expect(media.locator("[data-mix-cue]")).to_have_count(2)
        expect(media.locator("[data-mix-cue]").nth(1)).to_contain_text("0.95–1.04×")
        expect(media.locator("[data-mix-cue]").nth(1)).to_contain_text("Word 192")
        expect(media.locator("[data-photo-placement]")).to_have_count(2)
        expect(media.locator("[data-photo-placement]").nth(1)).to_contain_text("Word 222")
    assert media.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(fold)
    waits = dashboard.locator("[data-ai-goals]")
    fold = expand(waits)
    expect(waits).to_contain_text("Screen turn")
    expect(waits).to_contain_text("Cancellation acknowledged")
    expect(waits).to_contain_text("Unused run time")
    assert waits.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(fold)
    models = dashboard.locator("[data-ai-models]")
    fold = expand(models)
    if empty:
        expect(models).to_contain_text("No recent model measurements")
    else:
        expect(models.locator("[data-ai-model]")).to_have_count(3)
        completed = models.locator("[data-ai-model]").filter(has_text="Lighthouse")
        # A long route can also mention the lighthouse in its name.
        completed = completed.filter(has_text="5.3 tokens/s")
        for label, amount in (("Reported tokens", "776"), ("Reported cost", "€0.03"), ("Queue p95", "1 s"),
                              ("Run p95", "9 s"), ("Rejected drafts", "1")):
            value(completed, label, amount)
        queued = models.locator("[data-ai-model]").filter(has_text="Almanac")
        for label in ("Queue p95", "Run p95", "Output speed", "Reported cost", "Reported tokens"):
            value(queued, label, "—")
        assert models.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
    activate(fold)
    forecast = dashboard.locator("[data-ai-forecast]")
    fold = expand(forecast)
    if empty:
        expect(forecast).to_contain_text("No choice preparation estimate")
    else:
        expect(forecast).to_contain_text("Running on battery")
        value(forecast, "Choice limit", "1")
        value(forecast, "Time per draft", "12.5 s")
        value(forecast, "Time available", "42 s")
    activate(fold)

    tools = dashboard.locator("[data-ai-developer]")
    inspect = tools.locator("[data-ai-inspect]")
    details = tools.locator("[data-ai-inspection]")
    fold = expand(tools)
    expect(details).to_have_count(0)
    expect(inspect).to_have_attribute("aria-expanded", "false")
    activate(inspect)
    expect(inspect).to_have_attribute("aria-expanded", "true")
    expect(details).to_be_visible()
    value(details, "Reading isolation", "Verified")
    check_integration_health(details, activate, empty)
    rhythm = details.locator("[data-narrative-observatory]")
    section = expand(rhythm)
    if not empty:
        expect(rhythm).to_contain_text("Custody of the key changed")
        rhythm.locator("select").select_option("7")
        expect(rhythm.get_by_role("status")).to_contain_text("Turn 7")
    activate(section)
    for selector, text in [("working-edition", "34 scenes"), ("reading-economics", "Active experts")]:
        panel = details.locator(f"[data-{selector}]")
        section = expand(panel)
        if not empty:
            expect(panel).to_contain_text(text)
        activate(section)
    check_evaluation_lab(details, activate, empty)
    check_character_observatory(details, activate, empty)
    sections = {
        "resources": ("31.5%", "No device measurements"),
        "storage": ("77 KiB", "Storage measurements are unavailable"),
        "chapters": ("Chapter 6", "No prepared chapters"),
        "threads": ("Eli has the only spare.", "No recorded threads"),
        "omissions": ("Check the tide chart", "No recorded omissions"),
        "characters": ("Ada toward Eli", "No character evidence"),
        "causes": ("Custody of the key changed.", "No linked decisions"),
        "prose": ("I put my hand into an empty pocket.", "No saved changes"),
        "quality": ("Vary the next opening.", "No quality observations")
    }
    for kind, messages in sections.items():
        section = details.locator(f"[data-inspect-{kind}]")
        expect(section).not_to_have_attribute("open", "")
        heading = expand(section)
        expect(section).to_contain_text(messages[int(empty)])
        if kind == "storage" and not empty:
            value(section, "Theory history and position", "240 B")
            value(section, "Reading ratings", "80 B")
        if kind == "chapters":
            coverage = section.locator("[data-chapter-coverage]")
            if empty:
                expect(coverage).to_have_text("Unavailable")
                expect(section).to_contain_text("Chapter preparation status is unavailable")
            else:
                expect(coverage).to_have_text(re.compile("^(Complete|Partial)$"))
                if coverage.inner_text() == "Partial":
                    expect(section).to_contain_text("More passages can be checked")
                else:
                    expect(section).to_contain_text("finished checking eligible passages")
            changes = section.locator("[data-inspect-divergence]")
            expect(changes).to_contain_text("Divergence by area")
            if empty:
                expect(changes).to_contain_text("No recorded changes")
            else:
                expect(changes.locator("dt")).to_have_text(["Physical", "Relationships", "Knowledge"])
                expect(changes.locator("dd")).to_have_text(
                    ["3 turns", "Last on turn 12", "2 turns", "Last on turn 12", "1 turn", "Last on turn 7"])
        if not empty and kind == "omissions":
            expect(section).to_contain_text("Passed over repeatedly")
            expect(section).to_contain_text("Expired")
            expect(section).to_contain_text("Explicitly declined")
            expect(section.locator("li").first.locator("dd")).to_have_text(["2", "6", "9", "2"])
        if not empty and kind == "characters":
            person = section.locator(".ai-person").first
            expand(person)
            value(person, "Trust", "62")
            value(person, "Suspicion", "—")
            expect(person).to_contain_text("report · disputed")
            expect(person).to_contain_text("owed to me · due soon")
            emotions = person.locator("[data-inspect-emotions]")
            plans = person.locator("[data-inspect-plans]")
            expect(emotions).not_to_have_attribute("open", "")
            expect(plans).not_to_have_attribute("open", "")
            expand(emotions)
            expect(emotions).to_contain_text("gratitude · Not suppressed")
            expect(emotions).to_contain_text("resentment · Suppressed")
            expect(emotions.locator("li").last.locator("dd")).to_have_text(["47", "9", "92"])
            expand(plans)
            expect(plans).to_contain_text("compare account · pending")
            expect(plans).to_contain_text("Fallback · ask for clarification")
            expect(plans.locator("li").first.locator("dd")).to_have_text(["immediate", "81", "8"])
            expect(plans.locator("li").last.locator("dd")).to_have_text(["long term", "49", "—"])
        if not empty and kind == "prose":
            value(section, "Before", "The brass key lay in my pocket.")
        if kind == "quality":
            expect(section).to_contain_text("Scene, chapter and book")
            if not empty:
                expect(section.locator("li strong")).to_have_text(
                    ["Scene · Repeated phrasing", "Chapter · Repeated gestures", "Across chapters · Similar voices", "Book · Voice drift"])
        if not empty and kind == "resources":
            value(section, "VRAM free", "4 GiB")
        assert details.evaluate("n => n.scrollWidth <= n.clientWidth + 1"), kind
        activate(heading)
    activate(inspect)
    expect(details).to_have_count(0)
    activate(fold)


def gallery(web, studio):
    from playwright.sync_api import expect, sync_playwright
    for base in (web, studio):
        url = urlsplit(base)
        assert url.scheme in {"http", "https"} and url.hostname in {"127.0.0.1", "localhost", "::1"}
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(reduced_motion="reduce", has_touch=True)
        page.set_default_timeout(15000)
        failures = []
        page.on("pageerror", lambda error: failures.append(str(error)))
        page.on("request", lambda r: failures.append(r.url) if LEGACY.search(r.url) else None)
        page.on("response", lambda r: failures.append((r.status, r.url))
                if r.status >= 400 and r.request.resource_type in {"stylesheet", "script", "font", "image"} else None)
        for url in (studio + "/Presentation", web + "/_design"):
            page.goto(url, wait_until="domcontentloaded")
            expect(page.locator("main")).to_be_visible(timeout=45000)
            style_url = page.locator('link[rel="stylesheet"][href*="numa."]').first.evaluate("n => n.href")
            response = page.request.get(style_url)
            assert response.ok and response.text().replace("\r\n", "\n") == CSS.read_text(encoding="utf-8")
            assert not LEGACY.search(page.content())
            if url.endswith("/Presentation"):
                expect(page.locator(".studio-links [aria-current=page]")).to_have_css("box-shadow", re.compile(r"-2px.*inset"))
                check_presentation(page)

        preview = page.locator(".lab-preview")
        def select(name, value):
            page.get_by_role("combobox", name=name, exact=True).select_option(value)
        def fits():
            assert page.evaluate("document.documentElement.scrollWidth <= innerWidth + 1")
        decisions = preview.locator(".scene-decisions .choice")
        for size, density, width in [(1920, "tv", "wide"), (768, "compact", "tablet"), (375, "comfortable", "phone")]:
            page.set_viewport_size({"width": size, "height": 780})
            select("Density", density)
            select("Preview width", width)
            expect(preview).to_have_attribute("data-density", density)
            expect(preview).to_have_attribute("data-width", width)
            expect(decisions).to_have_count(2)
            expect(decisions.first).to_have_text("Check the signal", use_inner_text=True)
            expect(decisions.first).to_have_attribute("aria-description", re.compile(r"\d+ min"))
            assert decisions.evaluate_all("""rows => rows.every((button, index) =>
                button.innerText.trim() === button.getAttribute("aria-label") &&
                button.dataset.choiceKey === String(index + 1) &&
                button.getAttribute("aria-keyshortcuts") === button.dataset.choiceKey &&
                ["::before", "::after"].every(side => getComputedStyle(button, side).content === "none")
            )"""), width
            fits()
        select("Light", "night")
        select("Content", "Long")
        expect(preview).to_have_attribute("data-light", "night")
        expect(preview.locator("h2").first).to_contain_text("peninsula")
        expect(decisions.first).to_have_attribute("aria-pressed", "true")
        decisions.last.tap()
        expect(decisions.first).to_have_attribute("aria-pressed", "false")
        expect(decisions.last).to_have_attribute("aria-pressed", "true")
        decisions.last.focus()
        expect(decisions.last).to_be_focused()
        page.keyboard.press("Space")
        expect(decisions.last).to_have_attribute("aria-pressed", "false")
        expect(decisions.locator("input, svg")).to_have_count(0)
        check_navigation(preview)
        check_reading_preferences(preview)
        check_experiences(preview)
        check_reading_models(preview)
        reflections, entries, recent, earlier = check_reflections(preview)
        check_intentions(preview)
        check_shared_observations(preview)
        check_afterword(preview, epilogue=True)
        assert recent.bounding_box()["height"] >= 44
        monitor = preview.locator("[data-ai-activity-demo]")
        dashboard = page.locator("#ai-activity")
        monitor.press("Enter")
        check_ai_dashboard(dashboard)
        check_agent_communication(dashboard)
        page.keyboard.press("Escape")
        expect(dashboard).to_have_count(0)
        expect(monitor).to_be_focused()
        expect(preview.locator(".trait-curve svg").first).to_be_visible()
        history = preview.locator(".trait-curve").filter(has=page.locator(".curve-trend"))
        expect(history.locator(".curve-anchor")).to_have_count(3)
        expect(history.locator(".curve-base b")).to_have_text("Unknown")
        assert history.locator(".curve-trend").evaluate("""curve =>
            curve.getAttribute("d").split("C").length === 3 && curve.getTotalLength() > 0 &&
            getComputedStyle(curve).strokeDasharray !== "none" && getComputedStyle(curve).stroke !== "none"
        """)
        history.get_by_role("slider").press("ArrowRight")
        expect(history.locator(".curve-base b")).to_have_text("75%")
        history.get_by_role("slider").press("ArrowLeft")
        expect(history.locator(".curve-base b")).to_have_text("Unknown")
        progress = preview.locator(':scope > article > .numa-actions > button[aria-busy="true"]')
        expect(progress).to_have_count(3)
        expect(progress.locator("..").locator("[data-turn-pending]")).to_have_accessible_name("Next page")
        assert progress.evaluate_all("""items => items.every(button => {
            const icon = button.querySelector(".reader-icon");
            const spinner = getComputedStyle(icon || button, icon ? null : "::before");
            return spinner.borderTopStyle === "solid" && parseFloat(spinner.width) > 0;
        })""")
        opener = preview.get_by_role("button", name="Adjust levels")
        opener.focus()
        page.keyboard.press("Enter")
        panel = preview.locator("dialog")
        expect(panel).to_be_visible()
        close = panel.get_by_role("button", name="Close")
        close.focus()
        page.keyboard.press("Shift+Tab")
        expect(panel.get_by_role("button", name="Done")).to_be_focused()
        page.keyboard.press("Tab")
        expect(close).to_be_focused()
        select("Channel", "Dialogue")
        number = panel.get_by_role("spinbutton", name="Dialogue percent")
        slider = panel.get_by_role("slider", name="Dialogue")
        number.fill("71")
        number.press("Tab")
        expect(slider).to_have_value("71")
        slider.press("End")
        expect(number).to_have_value("100")
        number.select_text()
        number.press_sequentially("105")
        number.press("Tab")
        expect(number).to_have_value("100")
        for height in (740, 410):
            page.set_viewport_size({"width": 375, "height": height})
            box = panel.bounding_box()
            assert abs(2 * box["x"] + box["width"] - 375) < 3 and abs(2 * box["y"] + box["height"] - height) < 3
            assert panel.evaluate("n => n.scrollWidth <= n.clientWidth + 1")
        page.keyboard.press("Escape")
        expect(panel).to_be_hidden()
        expect(opener).to_be_focused()
        opener.tap()
        expect(panel).to_be_visible()
        page.touchscreen.tap(4, 4)
        expect(panel).to_be_hidden()
        page.get_by_role("button", name="Save passage").click()
        expect(page.get_by_role("button", name="Saved", exact=True)).to_have_attribute("aria-pressed", "true")
        rating = page.get_by_role("button", name="Rate The observatory 4 stars")
        expect(rating).to_have_attribute("aria-pressed", "false")
        rating.tap()
        expect(rating).to_have_attribute("aria-pressed", "true")
        expect(preview.locator(".rating-star[aria-pressed=true]")).to_have_count(1)
        select("Content", "Invalid")
        expect(recent).to_be_disabled()
        expect(preview.locator("#cue-help")).to_contain_text("Choose")
        expect(preview.locator("#generation-model-help")).to_contain_text("unavailable")
        expect(preview.locator("#generation-model")).to_have_value("local")
        select("Content", "Empty")
        expect(preview.locator("[data-afterword]")).to_have_count(0)
        expect(entries).to_have_count(0)
        expect(reflections).to_contain_text("No reflections yet")
        check_shared_observations(preview, empty=True)
        check_intentions(preview, empty=True)
        expect(preview).to_contain_text("No cues")
        expect(preview.locator("#generation-model")).to_be_disabled()
        select("Content", "Typical")
        offset = page.get_by_role("spinbutton", name="Offset in seconds")
        offset.fill("31")
        offset.press("Tab")
        expect(preview.locator("#cue-help")).to_contain_text("31 s")
        page.emulate_media(forced_colors="active")
        expect(preview.locator(".numa-tabs [aria-pressed=true]")).to_have_css("text-decoration-line", "underline")
        page.evaluate("document.documentElement.style.fontSize = '200%'")
        page.set_viewport_size({"width": 640, "height": 480})
        expect(earlier).to_be_enabled()
        assert reflections.evaluate("node => node.scrollWidth <= node.clientWidth + 1")
        earlier.focus()
        expect(earlier).to_be_focused()
        check_reading_preferences(preview, touch=True)
        check_experiences(preview, touch=True)
        check_shared_observations(preview, touch=True)
        check_intentions(preview, touch=True)
        check_afterword(preview, epilogue=False, touch=True)
        monitor.tap()
        check_ai_dashboard(dashboard, touch=True)
        check_agent_communication(dashboard, touch=True)
        page.keyboard.press("Escape")
        expect(dashboard).to_have_count(0)
        fits()
        assert not failures, failures
        check_reconnect(browser, web)
        browser.close()
        print("Both hosts, gallery controls, validation, focus, touch, layout and reconnect passed.")


if __name__ == "__main__":
    check_sources()
    if len(sys.argv) > 1:
        gallery(*(url.rstrip("/") for url in sys.argv[1:]))
