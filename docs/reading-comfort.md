# Listening and reading preferences

The reader keeps sound and appearance preferences in this browser. You can try different settings without changing a story decision. Chapter checkpoints come from the reading you have open.

## Ambient lighting

Open **Aa → Ambient lighting**. The default **Story atmosphere** combines the time of day with the current weather and light in a room. **Story time** follows only the time of day. **Fixed** or an intensity of zero removes the effect. The slider previews changes without turning the page or changing your reading position.

Numa uses one light appearance outside a book. At the default 35% intensity, the reading page moves from a dark steel-blue dawn to a soft morning glow and neutral daylight. Warm evening light gives way to deep blue, then navy. The background stays black from midnight to 04:00 before the first light returns. Lower settings lift the shadows. Higher settings bring out the differences between light and shade. The text, toolbar and controls adapt together. Illustrations and portraits retain their original colours.

The reader estimates the sun's height from story time. A simplified Rayleigh scattering calculation separates cool sky light from warmer direct light. The calculation uses a common day for all locations, with dawn at 06:00 and sunset at 19:00. Rain cools and softens the light. Storms dim the page further and mute the warm glow at sunset. Indoor scenes shelter the reader from some of that change, while lamps and candles can still add warmth. Only current conditions affect the page. Tomorrow's forecast stays in the weather display.

The clock and light follow events in the story. If the scene opens at 12:30 and the next line says “He wasted 4h looking for his phone”, the page moves to 16:30. If someone goes to sleep at 23:30 and sleeps for eight hours, the next morning starts at 07:30. The page changes as soon as the words establishing the new time come into view.

The edition can supply a starting time. Exact clock readings, completed durations and phrases such as “Ten minutes later” guide the clock. “By evening” gives an approximate hour. When timing is unstated the reader estimates the pace from spoken lines, pauses between replies and breaks in the narration. Short screens can share a minute. A letter or a character mentioning a future appointment cannot set the clock. In an undated book the reader shows elapsed time until the scene establishes the hour.

Leaving a page open adds no time. Going back, reopening the book or using narration to move through a passage restores the time for the words on screen. Turning pages does not spend a turn or move a deadline. Timed actions and waits still use the saved story clock. The displayed clock keeps moving with the passage even with **Fixed** lighting.

Choose **Instant**, **Slow** (six seconds, the default) or **Cinematic** (ten seconds). The browser’s reduced-motion preference and instant page transitions both make lighting changes immediate. **Preserve text contrast** is on by default and protects secondary labels as well as prose. High contrast and forced colours pause the effect entirely.

In **Story atmosphere**, you can switch **Weather influence** and **Interior lighting** independently. Where a book allows changing the environment, “switch off the lights” applies an actual story condition and “turn the lights back on” clears that blackout. The appearance controls alone never take a turn, change the text or use AI credits.

## Batch 1 · Soundscape

Open **Listening options** in the reader or the Book Studio preview. Choose **Sound effects and music** to adjust all three levels together.

1. **Mute music.** The speaker button silences and restores the selected background audio, including **Music only**. Muting during cinematic playback applies to that performance.
2. **Remember music volume.** The music slider retains your choice between visits. In **Music only**, the speaker’s volume control adjusts the same setting.
3. **Set ambience.** Lower rain, wind or room sounds while keeping action cues audible.
4. **Set action effects.** Adjust sounds such as footsteps and doors independently of ambience.
5. **Prioritize speech.** Lower music and scene sounds further during spoken lines. The mix returns to its previous levels during longer pauses.

## Batch 2 · Narration

Open the reader’s **Listening options**. Sentence navigation is available during **Device** playback. For details on the voice source and playback modes, see [Cinematic reading](cinematic-reading.md).

6. **Replay sentence.** Start the current sentence again. The existing **Previous sentence** control still goes back one sentence.
7. **Next sentence.** Move forward within the displayed text. The button becomes unavailable at the end of the screen.
8. **Clear saved sentence.** With playback stopped, remove the saved listening position without moving the visible page or deleting bookmarks.
9. **Stop after this screen.** On a passage with another screen, finish the displayed words and wait for a manual page turn. This also suppresses preparation of the next screen. Turning the page clears the setting.
10. **Sleep countdown.** Check the remaining minutes and seconds while listening options are open. **Cancel timer** keeps playback going.

## Batch 3 · Reading comfort

Open **Aa → Text spacing, weight and alignment**. Changes apply to the passage and journal text. Save a named reading mode to reuse a combination. **Restore defaults** restores the original settings.

11. **Letter spacing** offers regular, open and wide spacing.
12. **Word spacing** gives the same three choices independently of letter spacing.
13. **Paragraph spacing** offers compact, regular and generous gaps. Line spacing remains a separate setting.
14. **Text weight** switches between regular and bold prose.
15. **Prose alignment** switches between natural alignment and justified paragraphs. Dialogue, letters and document insets retain their alignment.

## Batch 4 · Chapter navigation

Open **Journal → Timeline → Chapter checkpoints**. Each return to a chapter after visiting a different one has its own entry. The controls appear as soon as the reading has enough history to use them.

16. **Find a chapter.** Enter all or part of the chapter label. Search tolerates typographic quotes and extra spaces.
17. **Viewpoint at entry.** Filter chapter visits by the character whose perspective opened them.
18. **Bookmarked visits only.** Find visits containing a journal bookmark, even when it was saved several turns into the chapter.
19. **Chapter order.** Switch between newest first and reading order. An eight-entry page keeps navigation short in long books.
20. **Show current chapter.** Focus the most recent visit to your current chapter, preserving the selected order. Filters clear only if they would hide that visit. Open the focused entry to reread it.

## Offline checks

Run these checks from the solution directory with the development editions available and Playwright Chromium installed. The combined audio check uses Gold Rush 2.5.9 for its two original chapter 48 branches and the current edition for reader playback.

```powershell
dotnet build Numa.slnx --disable-build-servers --no-restore -warnaserror -m:1
$env:NUMA_CHECK_LOCAL_POSTGRES = '0'
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --reading-context
dotnet $checks --lighting
dotnet $checks --current-edition
dotnet $checks --reader-history
dotnet $checks --audio
python tests/browser/reading_sound.py
python tests/browser/cinematic_reading.py
python tests/browser/listening_options.py
python tests/browser/reading_comfort.py
python tests/browser/ambient_lighting.py
```
