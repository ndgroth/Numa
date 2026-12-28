"""One disposable browser context per development dashboard check."""
from contextlib import contextmanager
from urllib.parse import urlsplit
from uuid import uuid4

from playwright.sync_api import expect


@contextmanager
def local_reading(browser, base, viewport=None):
    if urlsplit(base).hostname not in ("localhost", "127.0.0.1", "::1"):
        raise ValueError("These developer checks require a loopback reader.")
    context = browser.new_context(viewport=viewport) if viewport else browser.new_context()
    page = context.new_page()
    created = False
    password = uuid4().hex
    try:
        page.goto(base + "/bookshelf")
        picker = page.locator("main.profile-picker")
        shelf = page.locator(".home-shelf, .library-page").first
        expect(picker.or_(shelf).first).to_be_visible(timeout=30000)
        if picker.is_visible():
            picker.get_by_role("link", name="Add profile", exact=True).click()
            page.get_by_label("Username or email", exact=True).fill("Studio" + uuid4().hex[:12])
            page.get_by_label("Password", exact=True).fill(password)
            page.get_by_label("Confirm password").fill(password)
            page.get_by_label("Country").select_option("FR")
            page.get_by_role("button", name="Create profile", exact=True).click()
            expect(shelf).to_be_visible(timeout=30000)
            created = True
        yield page
    finally:
        try:
            if created:
                # The password is unique to this temporary local profile.
                page.goto(base + "/account/delete")
                page.locator('input[name="confirm"]').fill("DELETE")
                page.get_by_label("Password", exact=True).fill(password)
                page.get_by_role("button", name="Delete your account", exact=True).click()
                expect(page.locator("main.profile-picker")).to_be_visible(timeout=20000)
        finally:
            context.close()
