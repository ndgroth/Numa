"""One disposable browser context per development dashboard check."""
from contextlib import contextmanager
from urllib.parse import urlsplit

from playwright.sync_api import expect
from disposable_readers import DisposableReaders


@contextmanager
def local_reading(browser, base, viewport=None):
    if urlsplit(base).hostname not in ("localhost", "127.0.0.1", "::1"):
        raise ValueError("These developer checks require a loopback reader.")
    with browser.new_context(viewport=viewport) as context, DisposableReaders() as readers:
        page = context.new_page()
        page.goto(base + "/bookshelf")
        picker = page.locator("main.profile-picker")
        shelf = page.locator(".home-shelf, .library-page").first
        expect(picker.or_(shelf).first).to_be_visible(timeout=30000)
        if picker.is_visible():
            picker.get_by_role("link", name="Add profile", exact=True).click()
            readers.register(page, base, "Studio", profile=True)
            expect(shelf).to_be_visible(timeout=30000)
        yield page
