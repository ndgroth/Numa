"""Use the disposable, in-memory --expansion-display server only."""
import sys
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright


def run(base):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        try:
            page = browser.new_page(viewport={"width": 1366, "height": 855})
            page.set_default_timeout(10000)
            errors = []
            page.on("pageerror", lambda e: errors.append(str(e)))
            page.on("console", lambda m: errors.append(m.text) if "circuit will be terminated" in m.text else None)
            page.route("**/*", lambda route: route.continue_() if route.request.url.startswith(base + "/") else route.abort())
            page.goto(base + "/expansion-display")

            def button(name):
                return page.get_by_role("button", name=name, exact=True)

            def confirm_age():
                expect(page.locator(".reading-confirmation")).to_be_visible()
                expect(page.locator("[data-paginate], #generation-explicit")).to_have_count(0)
                expect(page.locator("body")).not_to_contain_text("uneven rhythm")
                button("I’m 18 or older and want to read").click()

            confirm_age()
            column = page.locator("[data-paginate]")
            original = page.locator("[data-passage]")
            expect(column).to_have_attribute("data-page-turn", "1")
            expect(original).to_contain_text("They held each other")
            initial = original.text_content()

            def choices():
                page.locator("[data-show-choices]").click()
                buttons = page.locator("[data-choice-key]")
                expect(buttons.first).to_be_attached()
                labels = buttons.evaluate_all("nodes => nodes.map(n => n.getAttribute('aria-label'))")
                page.locator("[data-close-choices]").click()
                expect(page.locator("[data-show-choices]")).to_be_attached()
                return labels

            labels = choices()
            assert "Open the window" in labels
            button("Explore this moment").click()
            button("Sensory detail · Subtle").click()
            expect(column).to_have_attribute("data-alternate-passage", "sensory-1")
            expect(original).to_contain_text("A loose shutter")
            assert choices() == labels
            expect(page.locator("numa-sound, numa-read-aloud")).to_have_count(0)
            page.locator(".treatment-picker summary").click()
            page.locator(".treatment-levels").get_by_label("Psychological depth").select_option("2")
            button("Use these preferences").click()
            expect(original).to_contain_text("the first to ask")
            expect(original).not_to_contain_text("A loose shutter")
            page.reload()
            confirm_age()
            expect(original).to_contain_text("the first to ask")
            button("Explore this moment").click()
            page.locator(".treatment-picker summary").click()
            button("Original on every passage").click()
            expect(original).not_to_contain_text("the first to ask")
            expect(column).to_have_attribute("data-page-turn", "1")
            page.locator(".treatment-picker").get_by_role("button", name="Close", exact=True).click()
            button("Live AI options").click()
            mode = page.locator("#generation-mode")
            switch = page.get_by_role("switch", name="Explicit", exact=True)
            mode.select_option("Hybrid")
            expect(switch).to_have_count(0)
            mode.select_option("FullyDynamic")
            expect(switch).not_to_be_checked()
            switch.check()
            mode.select_option("Hybrid")
            mode.select_option("FullyDynamic")
            expect(switch).not_to_be_checked()
            switch.check()
            page.get_by_label("Per turn (€)").fill("0.32")
            page.get_by_label("Whole reading (€)").fill("0.68")
            button("Enable Explicit with these limits").click()
            expect(page.locator(".generation-active")).to_contain_text("Explicit on")
            button("Explore this moment").click()
            button("Sensory detail · Subtle").click()
            button("Request non-explicit AI wording").click()
            button("Request wording · up to €0.32").click()
            expect(original).to_contain_text("a single rattle")
            expect(original).not_to_contain_text("uneven rhythm")
            assert choices() == labels
            button("Return to original").click()
            expect(original).not_to_contain_text("a single rattle")
            button("Expand this passage").click()
            expect(page.locator("#expansion-cost")).to_contain_text("€0.32")
            button("Cancel").click()
            expect(original).not_to_contain_text("uneven rhythm")
            button("Expand this passage").click()
            button("Expand · up to €0.32").evaluate("(element) => { element.click(); element.click(); }")

            def notice():
                expect(button("Read AI expansion")).to_be_visible()
                expect(page.locator("[data-paginate]")).to_have_count(0)
                expect(page.locator("body")).not_to_contain_text("uneven rhythm")

            def expanded():
                expect(column).to_have_attribute("data-alternate-passage", "expanded")
                expect(original.locator("p")).to_have_count(4)
                expect(original).to_contain_text("uneven rhythm")
                expect(column).to_have_attribute("data-page-turn", "1")
                expect(page.locator("numa-sound,numa-read-aloud,.scene-plate,.passage-insets,"
                                    "[data-personal-selection],numa-reader-image[data-url]")).to_have_count(0)
                assert choices() == labels
                assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")

            notice()
            progress = page.evaluate("() => Object.entries(localStorage).filter(([k]) => k.startsWith('numa.page.'))")
            button("Read AI expansion").click()
            expanded()
            assert page.evaluate("() => Object.entries(localStorage).filter(([k]) => k.startsWith('numa.page.'))") == progress
            button("Read the author’s original").click()
            expect(original).not_to_contain_text("uneven rhythm")
            expect(page.locator("numa-sound")).to_have_count(1)
            expect(page.locator("numa-read-aloud")).to_have_count(1)
            expect(page.locator("[data-personal-selection]")).to_have_count(1)
            assert original.text_content() == initial
            button("Read saved expansion").click()
            expanded()
            page.set_viewport_size({"width": 390, "height": 844})
            page.reload()
            confirm_age()
            notice()
            button("Read the brief version").click()
            expect(original).to_have_text("The friends were together in the room.")
            expect(page.locator(".passage-expansion")).to_have_count(0)
            button("Read full passage").click()
            expect(original).not_to_contain_text("uneven rhythm")
            button("Read saved expansion").click()
            expanded()
            button("Live AI options").click()
            expect(switch).to_be_checked()
            button("Turn off Explicit").click()
            expect(page.locator(".passage-expansion")).to_have_count(0)
            expect(original).not_to_contain_text("uneven rhythm")
            expect(page.locator(".generation-active")).not_to_contain_text("Explicit on")
            button("Next test case").click()
            confirm_age()
            button("Live AI options").click()
            mode.select_option("FullyDynamic")
            switch.check()
            page.get_by_label("Per turn (€)").fill("0.32")
            page.get_by_label("Whole reading (€)").fill("0.68")
            button("Enable Explicit with these limits").click()
            button("Expand this passage").click()
            button("Expand · up to €0.32").click()
            expect(page.locator(".generation-notice")).to_contain_text("original passage")
            expect(button("Expand this passage")).to_have_count(0)
            expect(original).to_contain_text("They held each other")
            button("Next test case").click()
            confirm_age()
            expect(page.locator(".first-impression")).to_contain_text("just where she expected it")
            expect(column.locator("[data-page-position]")).to_be_attached()
            expect(page.locator("[data-paginate][data-sound-end]")).to_be_attached()
            for _ in range(5):
                if column.get_attribute("data-more-pages") is None:
                    break
                expect(page.locator(".first-impression")).to_be_hidden()
                column.locator("[data-next-page]").click()
            expect(page.locator(".first-impression")).to_be_visible()
            expect(page.locator("body")).not_to_contain_text("missing beat")
            labels = choices()
            assert "Stay with the detail" in labels and "Turn my attention elsewhere" in labels
            assert "Keep my interest to myself" in labels and "Inspect the mast" not in labels
            page.locator("[data-show-choices]").click()
            page.locator('[data-choice-key][aria-label="Stay with the detail"]').click()
            expect(page.locator(".first-impression")).to_have_count(0)
            expect(page.locator(".interior-note")).to_contain_text("She counted the missing beat.")
            assert "Inspect the mast" in choices()
            page.locator("[data-show-choices]").click()
            page.locator('[data-choice-key][aria-label="Inspect the mast"]').click()
            preview = page.locator('[aria-label="Private reflection on a routine"]')
            expect(preview).to_contain_text("Her hands knew the work.")
            expect(page.locator("[data-paginate][data-sound-end]")).to_be_attached()
            for _ in range(5):
                if column.get_attribute("data-more-pages") is None:
                    break
                expect(preview).to_be_hidden()
                column.locator("[data-next-page]").click()
            expect(preview).to_be_visible()
            preview.locator("summary").click()
            expect(preview).to_contain_text("The ring had worn through the paint.")
            assert "Exchange the evening round" not in choices()
            page.locator("[data-show-choices]").click()
            page.locator('[data-choice-key][aria-label="Hold on to my objection"]').click()
            expect(preview).to_have_count(0)
            expect(page.locator(".interior-note")).to_contain_text("She would let somebody else take the next round.")
            assert "Exchange the evening round" in choices()
            button("Next test case").click()
            button("Live AI options").click()
            mode.select_option("FullyDynamic")
            expect(switch).to_be_disabled()
            expect(page.locator("#expansion-help")).to_contain_text("no passages approved")
            assert not errors, errors
        finally:
            browser.close()


if __name__ == "__main__":
    address = urlsplit(sys.argv[1])
    if address.scheme != "http" or address.hostname != "127.0.0.1" or not address.port:
        raise SystemExit("Use the temporary loopback reader test host.")
    run(f"http://127.0.0.1:{address.port}")
