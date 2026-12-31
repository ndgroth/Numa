"""Exercise the Aa lighting controls and the production pager in offline Chromium."""
import json
import re
from urllib.parse import urlparse

from playwright.sync_api import expect, sync_playwright

from first_reader import VIEWPORTS, expect_light, fits
from literary_reader import ART, WEB
from reading_comfort import fixture


DAY = dict(end=0, minute=840, phaseLabel="Afternoon", light=None, sky="rain", indoors=True, blackout=False)
NIGHT = dict(end=175, minute=1320, phaseLabel="Night", light="moon", sky=None, indoors=False, blackout=False)
OPENING = dict(end=0, minute=750, phaseLabel="Afternoon", clockLabel="Day 1 · 12:30")


def markup(plan):
    assets = ('<link rel="stylesheet" href="/ambient-light.css">'
              '<script type="module" src="/ambient-light.js"></script>')
    lighting = f"""<numa-lighting aria-hidden="true" data-plan='{json.dumps(plan)}'></numa-lighting>"""
    clock = ('<button title="Open calendar" aria-label="Open calendar">'
             '<numa-story-time data-fallback="Calendar">Calendar</numa-story-time></button>'
             '<numa-page-weather></numa-page-weather>')
    return fixture().replace("The crossing</h1>", clock + "</h1>").replace("<main ", assets + "<main ").replace(
        '<div class="reader-heading">', lighting + '<div class="reader-heading">')


def colours(light):
    return light.evaluate("""el => ['wall','window','page'].map(name =>
        getComputedStyle(el).getPropertyValue('--ambient-' + name).trim())""")


def check_fade(light, seconds):
    value = light.evaluate("el => getComputedStyle(el).getPropertyValue('--ambient-fade').trim()")
    assert value == f"{seconds}s", value


def luminance(rgb):
    def linear(channel):
        x = channel / 255
        return x / 12.92 if x <= .04045 else ((x + .055) / 1.055) ** 2.4
    r, g, b = [linear(int(n)) for n in re.findall(r"\d+", rgb)]
    return .2126 * r + .7152 * g + .0722 * b


def check_contrast(light):
    inks = light.evaluate("""() => ['ink','muted','navy','red-ink'].map(name => {
        const node = document.createElement('span');
        node.style.color = 'var(--' + name + ')';
        document.body.append(node);
        const colour = getComputedStyle(node).color;
        node.remove();
        return colour;
    })""")
    for area in colours(light):
        for ink in inks:
            dim, bright = sorted((luminance(ink), luminance(area)))
            assert (bright + .05) / (dim + .05) >= 4.5, (area, ink)


def check_grading(page, light):
    def sample(minute, **conditions):
        cue = dict(end=0, minute=minute, **conditions)
        light.evaluate("(el, cue) => el.dataset.plan = JSON.stringify([cue])", cue)
        check_contrast(light)
        return colours(light)

    dawn = sample(360)
    morning = sample(540)
    noon = sample(720)
    dusk = sample(1140)
    night = sample(1260)
    late = sample(1380)
    midnight = sample(0)
    assert noon == ["rgb(247 246 242)"] * 3 == sample(None)
    assert sample(750) != sample(765)
    assert midnight == ["rgb(0 0 0)"] * 3 == sample(180, sky="storm", indoors=True, light="warm")
    assert luminance(dawn[2]) < .1 < luminance(morning[2])
    assert luminance(dusk[2]) > luminance(night[2]) > luminance(late[2]) > 0
    assert luminance(sample(420)[2]) < luminance(sample(480)[2]) < luminance(morning[2])

    def channels(colour):
        return list(map(int, re.findall(r"\d+", colour)))

    for stage in (dawn, night, late):
        red, green, blue = channels(stage[2])
        assert blue > green > red, stage
    assert channels(night[1])[0] > channels(night[1])[1]  # warm edge on blue
    assert channels(morning[0])[2] > channels(morning[0])[0]
    assert channels(morning[1])[0] > channels(morning[1])[2]

    for minute in (360, 540, 720, 1140, 1260, 1380):
        clear, drizzle, rain, storm = [sample(minute, sky=sky)
                                      for sky in ("clear", "light-rain", "rain", "storm")]
        levels = [luminance(scene[2]) for scene in (clear, drizzle, rain, storm)]
        assert levels == sorted(levels, reverse=True) and levels[0] > levels[-1], (minute, levels)
        if minute == 1140:
            def spread(scene):
                values = list(map(luminance, scene))
                return max(values) - min(values)
            assert spread(storm) < spread(rain) < spread(clear)
    assert luminance(sample(720, sky="storm", indoors=True)[2]) > luminance(sample(720, sky="storm")[2])
    assert sample(720, sky="snow", blackout=True) == midnight
    assert sample(720) == noon

    # A full set of in-between exposures, including both ink polarity changes.
    for minute in range(0, 1440, 7):
        sample(minute)
    sample(1320)
    expect(page.locator("html")).to_have_css("color-scheme", "dark")
    room = page.locator(".reading-room")
    room.evaluate("el => el.dataset.panel = 'Map'")
    expect(light).to_be_hidden()
    expect_light(page)
    room.evaluate("el => el.dataset.panel = 'Read'")
    expect(page.locator("html")).to_have_css("color-scheme", "dark")
    page.emulate_media(contrast="more")
    expect(light).to_be_hidden()
    expect_light(page)
    page.emulate_media(contrast="no-preference")
    light.evaluate("el => el.dataset.plan = '[]'")
    expect_light(page)


def check_page_clock(page, plan, open_panel, mode):
    pager = page.locator("[data-paginate]")
    light = page.locator("numa-lighting")
    clock = page.locator(".reader-heading numa-story-time")
    calendar = page.locator('button[title="Open calendar"]')

    def seek(word):
        assert pager.evaluate("(r, w) => numaPages.seekForSpeech(r, w)", word)

    seek(0)
    plan[:] = [OPENING]
    light.evaluate("(el, cues) => el.dataset.plan = JSON.stringify(cues)", plan)
    expect(clock).to_have_text("Day 1 · 12:30")
    boundary = int(pager.get_attribute("data-sound-end"))
    # A minute reached at the end of this screen belongs to the next screen.
    # A narrated time takes effect as soon as the evidence appears instead.
    plan.extend([dict(OPENING, end=boundary, minute=751, clockLabel="Day 1 · 12:31", paced=True),
                 dict(OPENING, end=boundary + 1, minute=752, clockLabel="Day 1 · 12:32", paced=True)])
    light.evaluate("(el, cues) => el.dataset.plan = JSON.stringify(cues)", plan)
    expect(clock).to_have_text("Day 1 · 12:30")
    page.locator("[data-next-page]").click()
    expect(clock).to_have_text("Day 1 · 12:31")
    expect(calendar).to_have_accessible_name("Open calendar, Day 1 · 12:31")
    expect(clock).to_have_attribute("data-phase", "Afternoon")
    page.reload()
    expect(pager).to_have_attribute("data-sound-start", str(boundary))
    expect(clock).to_have_text("Day 1 · 12:31")
    page.locator("[data-previous-page]").click()
    expect(clock).to_have_text("Day 1 · 12:30")
    seek(boundary)
    expect(clock).to_have_text("Day 1 · 12:31")
    # A narrated four-hour jump replaces the estimate on the reached page.
    plan[1:] = [dict(end=boundary + 1, minute=990, phaseLabel="Late afternoon", clockLabel="Day 1 · 16:30")]
    light.evaluate("(el, cues) => el.dataset.plan = JSON.stringify(cues)", plan)
    expect(clock).to_have_text("Day 1 · 16:30")
    expect(clock).to_have_attribute("data-phase", "Late afternoon")
    afternoon = colours(light)
    seek(0)
    expect(clock).to_have_text("Day 1 · 12:30")
    assert colours(light) != afternoon

    open_panel()
    mode.select_option("fixed")
    page.keyboard.press("Escape")
    expect(light).to_be_hidden()
    seek(boundary)
    expect(clock).to_have_text("Day 1 · 16:30")
    seek(0)
    expect(clock).to_have_text("Day 1 · 12:30")
    expect(pager).to_have_attribute("data-page-turn", "3")
    open_panel()
    mode.select_option("atmosphere")
    page.keyboard.press("Escape")


def check_shared_screen(page):
    # Split an actual shared page into TV columns. An unreached night cue
    # must not dim the earlier screen, even on a return trip.
    screens = (WEB.parent / "Components/Pages/SharedReading/SharedScreens.razor").read_text(encoding="utf-8")
    screens = screens.removeprefix("@namespace Numa.Web.Components.Pages\n")
    line = "The boat left the pier."
    words = f"<p>{line}</p>" * 80
    plan = [OPENING, dict(OPENING, end=len(line), minute=751, clockLabel="Day 1 · 12:31", paced=True),
            dict(end=80 * len(line), minute=1320, phaseLabel="Night", sky="rain")]
    page.add_style_tag(url="/together.css")
    page.add_script_tag(url="/together.js", type="module")
    page.locator("main").evaluate("(el, content) => el.innerHTML = content", f"""
        <section class="pair-shell pair-reading shared-screen">
        <numa-lighting aria-hidden="true" hidden></numa-lighting>
        <header class="reader-heading"><numa-shared-moment data-plan='{json.dumps(plan)}'>
        <numa-story-time data-fallback="Calendar">Calendar</numa-story-time>
        </numa-shared-moment></header>
        <numa-shared-page><article tabindex="-1" class="pair-text">{words}</article>
        {screens}</numa-shared-page></section>""")
    light = page.locator("numa-lighting")
    clock = page.locator("numa-shared-moment numa-story-time")
    expect(clock).to_have_text("Day 1 · 12:30")
    expect(light).to_be_visible()
    day = colours(light)
    forward = page.locator("[data-screen-next]")
    forward.click()
    expect(clock).to_have_text("Day 1 · 12:31")
    while forward.is_enabled():
        forward.click()
    expect(clock).to_have_text("Night")
    assert luminance(colours(light)[2]) < .05
    check_contrast(light)
    back = page.locator("[data-screen-back]")
    while back.is_enabled():
        back.click()
    expect(clock).to_have_text("Day 1 · 12:30")
    assert colours(light) == day
    page.locator(".pair-shell").evaluate("el => el.remove()")
    expect_light(page)


def check(browser, size):
    page = browser.new_page(viewport=size)
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    plan = [DAY]

    def serve(route):
        path = urlparse(route.request.url).path
        if path == "/":
            return route.fulfill(content_type="text/html", body=markup(plan))
        if path.startswith("/images/weather/"):
            return route.fulfill(path=WEB.parents[2] / path[1:])
        if path.startswith(ART):
            return route.fulfill(path=WEB.parents[2] / "images/corporate/numa-symbol.svg")
        return route.fulfill(path=WEB / path[1:])

    page.route("**/*", serve)
    page.goto("http://numa.test/")
    pager = page.locator("[data-paginate]")
    light = page.locator("numa-lighting")
    moment = page.locator(".reader-heading numa-story-time")
    calendar = page.locator('button[title="Open calendar"]')
    panel = page.locator("#reading-text-size")
    options = panel.locator("#reading-lighting")
    mode = panel.get_by_role("combobox", name="Lighting mode", exact=True)
    slider = panel.get_by_role("slider", name="Intensity")
    fade = panel.get_by_role("combobox", name="Transition speed", exact=True)
    weather = panel.get_by_label("Weather influence")
    interior = panel.get_by_label("Interior lighting")
    earlier = page.locator("[data-previous-page]")
    later = page.locator("[data-next-page]")

    def open_panel():
        page.get_by_role("button", name="Aa", exact=True).click()
        if options.get_attribute("open") is None:
            options.locator("summary").click()
        expect(mode).to_be_visible()
        assert panel.evaluate("el => el.scrollWidth <= el.clientWidth + 1")
        fits(page)

    expect(page.locator("[data-page-text]")).to_be_visible()
    expect(light).to_be_visible()
    expect(light).to_have_css("pointer-events", "none")
    day = colours(light)
    assert len(set(day)) > 1, day
    # Put the change one word beyond the first visible page at each viewport.
    boundary = int(pager.get_attribute("data-sound-end"))
    plan.append(dict(NIGHT, end=boundary + 1, weatherChanged=True, sky="storm", skyLabel="Thunderstorms"))
    light.evaluate("(el, cues) => el.dataset.plan = JSON.stringify(cues)", plan)
    assert colours(light) == day
    expect(moment).to_have_text("Afternoon")
    expect(calendar).to_have_accessible_name("Open calendar, Afternoon")
    later.click()
    expect(moment).to_have_text("Night")
    forecast = page.locator("numa-page-weather [role=img]")
    expect(forecast).to_have_accessible_name("Now · Thunderstorms. Tomorrow · Unknown.")
    expect(forecast.locator("img")).to_have_attribute("src", "images/weather/storm.svg")
    check_fade(light, 6)
    page.wait_for_function("""day => {
        const light = document.querySelector("numa-lighting");
        return light.style.getPropertyValue("--ambient-page") !== day;
    }""", arg=day[2])
    between = colours(light)
    check_contrast(light)
    light.evaluate("el => el.update(true)")
    night = colours(light)
    assert luminance(night[2]) < luminance(between[2]) < luminance(day[2])
    page.reload()
    expect(pager).to_have_attribute("data-sound-start", str(boundary))
    expect(moment).to_have_text("Night")
    assert colours(light) == night
    earlier.click()
    expect(moment).to_have_text("Afternoon")
    expect(forecast).to_have_count(0)
    light.evaluate("el => el.update(true)")
    assert colours(light) == day

    open_panel()
    expect(mode).to_have_value("atmosphere")
    expect(slider).to_have_value("35")
    expect(panel.get_by_label("Preserve text contrast")).to_be_checked()
    page.evaluate("""() => {
        window.reflows = 0;
        document.addEventListener('numa-reading-text-size', () => window.reflows++);
    }""")
    weather.uncheck()
    indoor = colours(light)
    assert indoor != day
    interior.uncheck()
    clock = colours(light)
    assert clock != indoor
    interior.check()
    weather.check()
    assert colours(light) == day
    mode.select_option("time")
    expect(weather).to_be_hidden()
    assert colours(light) == clock
    mode.select_option("atmosphere")
    slider.press("Home")
    expect(light).to_be_hidden()
    slider.press("End")
    numeric = panel.get_by_role("spinbutton", name="Intensity percent")
    expect(numeric).to_have_value("100")
    numeric.fill("57")
    numeric.press("Tab")
    expect(slider).to_have_value("57")
    numeric.select_text()
    numeric.press_sequentially("101")
    numeric.press("Tab")
    expect(numeric).to_have_value("57")
    slider.press("End")
    expect(slider).to_have_attribute("aria-valuetext", "100%")
    assert colours(light) != day and page.evaluate("window.reflows") == 0
    fade.select_option("cinematic")
    page.keyboard.press("Escape")
    later.click()
    check_fade(light, 10)
    page.emulate_media(reduced_motion="reduce")
    earlier.click()
    check_fade(light, 0)
    page.emulate_media(reduced_motion="no-preference", contrast="more")
    expect(light).to_be_hidden()
    page.emulate_media(contrast="no-preference", forced_colors="active")
    expect(light).to_be_hidden()
    page.emulate_media(forced_colors="none")
    expect(light).to_be_visible()

    open_panel()
    fade.select_option("instant")
    panel.get_by_label("High contrast").check()
    expect(light).to_be_hidden()
    panel.get_by_label("High contrast").uncheck()
    expect(light).to_be_visible()
    panel.locator("#preset-name").fill("Harbour")
    panel.locator("[data-save-preset]").click()
    mode.select_option("fixed")
    expect(light).to_be_hidden()
    page.keyboard.press("Escape")
    later.click()
    expect(moment).to_have_text("Night")
    # A newly opened calendar must pick up the current page without a new turn.
    light.evaluate("""el => el.insertAdjacentHTML('afterend',
        '<numa-story-time id="calendar" hidden data-elapsed data-fallback="5 min elapsed">5 min elapsed</numa-story-time>')""")
    expect(page.locator("#calendar")).to_have_text("Night · 5 min elapsed")
    earlier.click()
    expect(page.locator("#calendar")).to_have_text("Afternoon · 5 min elapsed")
    light.evaluate("el => el.dataset.plan = '[]'")
    expect(moment).to_have_text("Calendar")
    expect(calendar).to_have_accessible_name("Open calendar")
    expect(page.locator("#calendar")).to_have_text("5 min elapsed")
    open_panel()
    panel.locator("#reader-mode").select_option("immersive")
    expect(mode).to_have_value("fixed")
    page.reload()
    open_panel()
    expect(mode).to_have_value("fixed")
    expect(light).to_be_hidden()
    panel.locator("#reader-mode").select_option(label="Harbour")
    expect(mode).to_have_value("atmosphere")
    expect(slider).to_have_value("100")
    expect(fade).to_have_value("instant")
    page.keyboard.press("Escape")
    expect(light).to_be_visible()
    check_contrast(light)
    assert pager.evaluate("(r, word) => numaPages.seekForSpeech(r, word)", boundary)
    check_fade(light, 0)
    check_contrast(light)
    expect(pager).to_have_attribute("data-page-turn", "3")
    check_page_clock(page, plan, open_panel, mode)
    if size == VIEWPORTS[1]:
        check_grading(page, light)
        check_shared_screen(page)
    assert not errors, errors
    page.close()
    print(f"{size['width']} x {size['height']} passed ambient lighting, page cues, preferences and contrast.")


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        for viewport in VIEWPORTS:
            check(browser, viewport)
        browser.close()
