"""Private marks and named paths on a disposable offline reader with Nika."""
import os
import re
import sys
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from disposable_readers import DisposableReaders
from first_reader import LAPTOP, PHONE, VIEWPORTS, WIDE, activate, open_book_menu, open_more_tools, register_reader, shortcuts
from reading_tools import confirm_reading


def check_search_annotation(notes, phrase):
    """Keep the unsaved paragraph draft through a search annotation and a filtered edit."""
    def button(name):
        return notes.get_by_role("button", name=name, exact=True)

    editor = notes.locator(".personal-editor")
    body = editor.locator("textarea")
    body.fill("Unfinished page draft")
    button("Search reading").click()
    query = notes.get_by_label("Search read text")
    query.fill(phrase)
    button("Search passages").click()
    notes.locator(".personal-mark").first.get_by_role("button", name="Annotate match").click()
    expect(editor.locator("blockquote")).to_have_text(phrase)
    body.fill("Search annotation")
    button("Save note").click()
    expect(query).to_have_value(phrase)
    button("Saved notes").click()
    notes.get_by_label("Search notes").fill("annotation")
    button("Find notes").click()
    match = notes.locator(".personal-mark")
    expect(match).to_have_count(1)
    expect(match.locator("small")).to_contain_text("Chapter")
    expect(match.locator("small")).to_contain_text("Max")
    expect(match.locator("blockquote")).to_have_text(phrase)
    button("Read passage").click()
    expect(notes.locator(".personal-context mark")).to_have_text(phrase)
    button("Close passage").click()
    button("Edit").click()
    body.fill("Edited annotation")
    button("Save changes").click()
    expect(match).to_contain_text("Edited annotation")
    expect(notes.get_by_label("Search notes")).to_have_value("annotation")
    button("Delete").click()
    button("Remove").click()
    expect(notes).to_contain_text("No matching notes")
    button("Add note").click()
    expect(body).to_have_value("Unfinished page draft")


def run(base):
    with sync_playwright() as pw, pw.chromium.launch() as browser, DisposableReaders() as readers:
        # A wide initial page includes Karla's first linked mention alongside
        # the paragraph we will track through the later phone reflow.
        page = browser.new_page(viewport=WIDE, has_touch=True)
        page.set_default_timeout(20000)
        expect.set_options(timeout=12000)
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        notes = page.locator("dialog.personal-notes[open]")
        passage = page.locator("[data-paginate]")
        visible = page.locator("[data-page-text]")

        def button(name):
            return page.get_by_role("button", name=name, exact=True)

        def snap(label):
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), label
            if folder := os.getenv("NUMA_UI_SNAPSHOTS"):
                page.screenshot(path=Path(folder) / ("notes-" + label + ".png"))

        def close():
            button("Close personal notes").click()
            expect(notes).to_have_count(0)

        def highlighted():
            page.wait_for_function("() => CSS.highlights.get('numa-personal')?.size > 0")

        register_reader(page, base, "Annotations", readers)
        button("Start a new reading of Nika").click()
        confirm_reading(page)
        expect(page.locator(".reader-opening")).to_be_visible()
        activate(page, page.locator(".opening-lead"))
        expect(visible.locator(".prose-link").first).to_be_visible()
        original = page.url
        key = passage.get_attribute("data-page-key")
        words = visible.text_content()
        turns = page.locator("numa-sound").get_attribute("data-turn")
        # Mark the opening without replacing nested links in the displayed text.
        visible.locator("p").first.evaluate("""p => {
            const words = p.textContent;
            const start = words.indexOf("Max reached");
            const end = words.indexOf("house,") + "house,".length;
            const walker = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
            let offset = 0;
            const range = new Range();
            for (let node = walker.nextNode(); node; node = walker.nextNode()) {
                const next = offset + node.length;
                if (start >= offset && start < next) range.setStart(node, start - offset);
                if (end > offset && end <= next) range.setEnd(node, end - offset);
                offset = next;
            }
            document.getSelection().removeAllRanges();
            document.getSelection().addRange(range);
        }""")
        button("Highlight or add note").click()
        expect(notes.locator("blockquote")).to_have_text("Max reached the house,")
        button("Save highlight").click()
        expect(notes.locator(".personal-mark")).to_have_count(1)
        close()
        highlighted()
        assert visible.text_content() == words
        expect(visible.locator(".prose-link").first).to_be_visible()
        snap("highlight")
        page.reload()
        highlighted()
        open_more_tools(page)
        button("Personal notes").click()
        expect(notes).to_be_visible()
        for kind, subject, label in [
            ("Character", "Max Morrow", "Save note"),
            ("Object", "Map", "Save note"),
            ("Location", "Blackwater Point", "Save note"),
            ("Bookmark", "", "Bookmark paragraph"),
            ("Theory", "", "Save theory"),
        ]:
            button("Add note").click()
            editor = notes.locator(".personal-editor")
            editor.locator("select").last.select_option(kind)
            if subject:
                editor.locator("input").fill(subject)
            editor.locator("textarea").fill(f"Personal {kind} entry")
            button(label).click()
            expect(notes.locator(".personal-mark").first).to_contain_text(f"Personal {kind} entry")
        expect(notes.locator(".personal-mark")).to_have_count(6)
        snap("saved")
        close()
        expect(passage).to_have_attribute("data-page-key", key)
        expect(page.locator("numa-sound")).to_have_attribute("data-turn", turns)

        # These tools are available before the end of the passage. Recall
        # should open just the saved bookmarks, without leaking another note.
        open_book_menu(page)
        activate(page, button("Remember this page"))
        expect(notes.locator(".personal-mark")).to_have_count(7)
        close()
        for size in VIEWPORTS:
            page.set_viewport_size(size)
            highlighted()
            shortcuts(page)
            origin = button("Recall saved passages")
            activate(page, origin)
            dialog = page.get_by_role("dialog", name="Personal notes")
            expect(dialog).to_be_visible()
            expect(dialog.get_by_label("Filter notes")).to_have_value("Bookmark")
            expect(dialog.locator(".personal-mark")).to_have_count(2)
            expect(dialog).not_to_contain_text("Personal Theory entry")
            expect(button("Close personal notes")).to_be_focused()
            assert dialog.evaluate("node => node.scrollWidth <= node.clientWidth")
            if size == PHONE:
                activate(page, button("Close personal notes"))
            else:
                page.keyboard.press("Escape")
            expect(notes).to_have_count(0)
            expect(passage).to_have_attribute("data-page-key", key)
            expect(page.locator("numa-sound")).to_have_attribute("data-turn", turns)
        page.set_viewport_size(LAPTOP)

        open_more_tools(page)
        button("Personal notes").click()
        check_search_annotation(notes, "Max reached")
        close()
        open_book_menu(page)
        button("Journal").click()
        page.locator(".journal-filter").get_by_role("button", name="Search", exact=True).click()
        notes.get_by_label("Search read text").fill("max    REACHED")
        button("Search passages").click()
        expect(notes.locator("mark").first).to_have_text("Max reached")
        notes.locator(".personal-mark").first.get_by_role("button", name="Read passage").click()
        expect(notes.locator(".personal-context mark")).to_have_text("Max reached")
        button("Close passage").click()
        expect(notes.locator(".personal-mark mark").first).to_have_text("Max reached")
        expect(page.locator("numa-sound")).to_have_attribute("data-turn", turns)
        notes.get_by_label("Search read text").fill("The house hasn’t eaten me yet.")
        button("Search passages").click()
        expect(notes).to_contain_text("No matches")
        close()
        button("Paths").click()
        page.locator("#path-name").fill("A walk to the gate")
        button("Save name").click()
        expect(page.locator(".path-label").first).to_contain_text("A walk to the gate")
        page.goto(base + "/bookshelf")
        button("Expand readings for Nika").click()
        saved = page.locator(f'a.library-run[href="{urlsplit(original).path}"]')
        expect(saved).to_contain_text("A walk to the gate")
        saved.click()
        expect(page).to_have_url(original)
        page.set_viewport_size(PHONE)
        highlighted()
        open_book_menu(page)
        button("Journal").click()
        page.locator(".journal-filter").get_by_role("button", name="Notes", exact=True).click()
        expect(notes.locator(".personal-mark")).to_have_count(7)
        assert notes.evaluate("dialog => dialog.scrollWidth <= dialog.clientWidth")
        snap("phone")
        first = notes.locator(".personal-mark").filter(has_text=re.compile("Personal Theory entry|An edited theory"))
        first.get_by_role("button", name="Edit").click()
        notes.locator("textarea").fill("An edited theory")
        button("Save changes").click()
        expect(first).to_contain_text("An edited theory")
        first.get_by_role("button", name="Delete").click()
        button("Remove").click()
        expect(notes.locator(".personal-mark")).to_have_count(6)
        close()

        page.locator(".journal-summary").first.click()
        button("Start a new path").click()
        expect(page).not_to_have_url(original)
        expect(visible).to_be_visible()
        open_book_menu(page)
        button("Journal").click()
        page.locator(".journal-filter").get_by_role("button", name="Notes", exact=True).click()
        expect(notes).to_contain_text("No matching notes")
        expect(notes.locator(".personal-mark")).to_have_count(0)
        close()
        button("Paths").click()
        expect(page.locator("#path-name")).to_have_value("")
        expect(page.locator(".path-map")).to_contain_text("A walk to the gate")
        assert not errors, errors


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1]) if len(sys.argv) == 2 else None
    if not origin or origin.scheme not in {"http", "https"} or origin.hostname not in {"127.0.0.1", "localhost", "::1"}:
        raise SystemExit("Pass the origin of a disposable loopback Numa reader.")
    run(sys.argv[1].rstrip("/"))
    print("Private highlights, notes, paragraph bookmarks, search, named paths and fork isolation passed.")
