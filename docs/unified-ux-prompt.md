# Numa unified UX redesign

Act as Numa’s lead product designer and front-end engineer. Implement a fresh, minimal, professional interface across **every user-facing page and tool** in this repository. Remove MudBlazor, build a shared Numa design system and migrate both the reader and Book Studio. Deliver working software, a permanent development gallery and evidence from the running applications.

Read the root `AGENTS.md` and applicable project instructions first. Inspect the current working tree and preserve changes already in progress. Work through the phases below in order, making routine design decisions yourself. Continue after the audit, gallery and first screens. Keep a short record of completed work, checks and remaining gaps so the work can resume across sessions.

## Design direction

Make Numa feel like a beautifully typeset book with a precise set of tools. On a reading page, the first thing the eye finds should be the next line of prose. In Studio, an editor should be able to scan a hundred rows, find an exception, edit it and return to the same place.

- **Typography.** Pair a literary serif for prose and selected titles with a crisp sans serif for navigation, forms and metadata. Use tabular figures for times, counts and measurements. Align the baselines of labels, icons, fields and values. Make secondary text quieter while keeping it legible.
- **Composition.** Give each screen a clear focal point and a predictable place for its primary action. Group related controls with proximity, alignment, whitespace and fine rules. Use panels only for meaningful groups. Reserve shadows for raised surfaces. Avoid nested cards, decorative gradients, excessive pills and oversized page headings.
- **Identity.** Start with paper tones, deep navy ink and restrained Numa red. Try a fine red line as a recurring position marker under the active destination, beside a selected row or on a timeline. Pair it with a second cue such as weight or shape. Let covers, portraits and illustrations provide richness. Use the white Numa symbol and wordmark directly on the dark translucent navigation bar and the original navy and red logo on light surfaces.
- **Interaction.** Keep frequent actions visible and advanced options easy to find. Use concise verbs, consistent icons and clear feedback. Reserve icon-only actions for familiar functions and provide accessible names and discoverable labels. Use short, purposeful transitions that preserve focus and position. Respect reduced motion.
- **Density.** Use the same component family at comfortable reading density, compact editing density and larger TV or touch sizes. Preserve each context’s strengths. A chapter should feel spacious, a Foley table efficient and a TV menu legible at a distance.

## 1. Inventory the product and record a baseline

Run both applications. Discover routes, query-driven views, layouts, partials, standalone documents, generated HTML, JavaScript controls and role-specific tools. Follow actions into overlays, nested menus, empty states, errors and recovery paths. Build a coverage checklist with one row per distinct surface, its entry point, shared components used, migration status and verification evidence. Extend this starting list as you discover more.

| Area | Required coverage |
| --- | --- |
| Entry and navigation | Splash, sign-in, profile selection, password reset, device pairing, account, settings, reconnect, loading, errors and missing pages |
| Library and shop | Home, featured books, catalogue, search, bookshelf, saved readings, sharing, ratings, credits, uploads, public-domain browsing, import progress and administration |
| Reading | Opening, notices, character selection, passage layout, decisions, chapter navigation, appearance, playback, listening options, fullscreen and focus mode |
| Reader tools | People, profiles, relationships, timelines, conversations, mail, journal, notes, history, maps, gallery, inventory, feedback and confirmations |
| Read together | Setup, invitations, viewpoints, waiting, shared decisions, participant and TV displays, disconnection and return |
| Book Studio | Manuscripts, source, all editor variants, dialogue, speakers, relationships, participation, histories, reviews, comparisons, simulations, playtesting, preview, publication, presentation, teaser videos, Sounds and Foley Review |
| Other visual tools | Standalone reports, auditions, speech audits, media players and generated review pages. Preserve offline operation and existing command-line contracts. |

Capture comparable before views of the bookshelf, a daylight passage, a midnight passage with Settings open and a dense Studio editor. Use matching data, viewport, zoom and lighting for the after views. Record any pre-existing failures. Use independent data for shareable examples and keep private book material out of the repository.

## 2. Replace MudBlazor and establish the foundations

Keep .NET 11, Blazor for `Numa.Web` and Razor Pages for `Numa.BookStudio`. Do not add Bootstrap, another visual framework or a replacement component suite. Prefer native HTML semantics and browser behaviour. Retain specialist tools such as Leaflet where useful. Keep the story engine, provider contracts and persistence independent of the UI changes.

1. Recheck actual MudBlazor usage. Start with `Numa.Web.csproj`, `Program.cs`, `Components/_Imports.razor`, `Components/App.razor`, `Components/Layout/MainLayout.razor` and the styles under `wwwroot`. Inspect implicit reset styles, palette variables, provider behaviour and asset order.
2. Define shared CSS custom properties for surfaces, ink, muted text, emphasis, borders, focus, selection, scrims and status colours. Define a small scale for typography, spacing, control heights, icon sizes, radii, elevation and motion. Give each value a clear role. Keep page styles focused on layout.
3. Replace every `--mud-*` dependency, including the reversed palette in `ambient-light.css` and reconnect override in `startup.css`. Check margins, sizing, native forms, dialog centring, popover placement and startup before and after removing the global reset.
4. Remove the providers, imports, service registration, CSS and JavaScript links, package reference and obsolete workarounds. Verify a fresh build and inspect the rendered pages and network requests. There must be no runtime MudBlazor dependencies, unresolved variables or missing assets. Keep regression checks that assert its absence.
5. Serve the shared foundations and component styles from one maintained source across both hosts. Check development and published output. Keep cold startup, sign-in and standalone pages functional without loading the interactive reader.

## 3. Build the components and permanent gallery

Use reusable Blazor components and appropriate Razor partials or tag helpers backed by the same styling and behaviour. Reuse existing controls where they fit. Keep native controls for straightforward cases. Create a shared abstraction when it removes repeated design or interaction logic.

| Family | Behaviour to demonstrate |
| --- | --- |
| Panels, navigation, tabs, toolbars and buttons | Clear action hierarchy, predictable placement, consistent icons, keyboard focus and compact variants |
| Text, search, numeric and file fields | Persistent labels, units, hints, validation, useful error recovery and preservation of entered values |
| Sliders, toggles, checkboxes, radios and dropdowns | Keyboard and touch operation, clear selection, visible values and synchronized limits, steps and numeric entry where precision matters |
| Tables, filters, charts, graphs, meters and timelines | Aligned figures, clear units, comparable scales, readable legends, non-colour cues and accessible values. Preserve selection and scroll when editing. |
| Dialogs, popovers, menus, tooltips and notifications | Predictable placement, focus management, dismissal, status announcements and recovery |
| Media and progress | Play, pause, seek, level, mute, recording, loading, failure and retry states as applicable |

Include the Shadow DOM controls in `src/Numa.Application/SoundAssets/read-aloud.js` and `reading-sound.js`. Pass shared variables into the shadow roots and reuse internal styles. Exercise toolbar and floating modes.

Build a permanent **development-only gallery** using the production components. Provide controls to preview density, viewport, lighting and relevant states, including hover, focus, pressed, selected, disabled, busy, invalid, empty and long content. Include a working dialog with a dropdown and slider, a chart and an editable Studio row. Use synthetic data. Document how to open the gallery and add a component. Verify that production users cannot access it.

## 4. Prove the design in context, then migrate every surface

Compare the four baseline views side by side with their replacements. Inspect them at normal size. Refine hierarchy, spacing and interaction in the shared components before migrating the remaining checklist. Apply the following acceptance checks throughout.

- **Bookshelf.** Keep one entry per book, consistent cover proportions and clear access to Continue, New reading and Read together where available. Exercise Your readings with zero, one and several entries. Check long titles and cancellation of deletion.
- **Reading.** Refine the passage itself, including line length, leading, chapter openings, drop caps, dialogue, portraits and wrapped insets. Keep inline actions easy to reach. Preserve at most four eligible suggestions, custom actions, keyboard shortcuts, reading position and audio continuity. Pagination, resizing and appearance changes must never commit a story decision.
- **Lighting.** Use the existing time, weather and interior lighting engine. Adapt text, controls, menus, tooltips and dialogs together. Keep artwork untinted and retain the single light appearance outside the book. Check steel-blue dawn, daylight, sunset, deep blue evening, black midnight, storms and transitions. Open Profile, Settings and Appearance at both extremes. Keep the existing lighting controls without adding a theme picker. Check for white flashes, unreadable labels and lighting that persists after leaving the book.
- **Overlays.** Centre dialogs in the available viewport. Keep long content scrollable and actions reachable with the on-screen keyboard open. Anchor menus and tooltips to their controls and reposition them near edges. Contain focus in modal dialogs and return it on close. Escape and outside clicks should cancel only the topmost dismissible layer. Preserve unsaved-work protections and prevent clicks from reaching the story underneath.
- **Recovery.** Show reconnect progress over a translucent backdrop that remains readable on white, black and busy artwork. Verify retry, failure and successful return, including a disconnect while another dialog is open.
- **Studio.** Exercise a long editor, a numeric adjustment, a comparison chart, an audio preview and a validation error. Keep dense data scannable, secondary actions reachable and unsaved edits safe.

## 5. Verify and deliver

- Check narrow phones, tablets, laptops, wide desktops and TV where applicable. Test 200% zoom, large text, keyboard-only navigation, touch, reduced motion and forced colours. Target WCAG 2.2 AA. Measure contrast on rendered backgrounds during lighting changes. Aim for 44 × 44 CSS pixel touch targets. Fix clipping, accidental horizontal scrolling, focus loss and distracting layout shifts.
- Playtest the current Nika publication at the opening, from an alternate viewpoint and at a later consequence. Repeat representative flows with another published book or an independent fixture. Check reload and shared reading. Keep UI behaviour book-independent. Use safe fixtures for destructive flows. Preserve the master, live publications, personal readings and production assets.
- Build with warnings as errors. Use `pwsh -File scripts/Test-Isolated.ps1` for isolated checks. Run relevant `tests/Numa.Checks` and `tests/browser` coverage and add focused regressions. Include startup, bookshelf, ambient lighting, profiles, map, audio, shared reading, TV and Studio tests. Some browser tests use simplified offline markup. Verify real rendered pages in both hosts as well. Keep behavioural assertions meaningful when updating fixtures.
- Reconcile the checklist against the current routes and tools. Remove unused styling and duplicated overrides after checking their consumers. Fix defects in the shared component when possible and retest its other uses.
- Deliver the working changes, gallery access instructions, a short component guide, the completed checklist and representative before-and-after views. Report which workflows were exercised live, which were tested only with fixtures, any remaining gaps and the evidence for MudBlazor removal. Continue through all reachable work before reporting a blocker.
