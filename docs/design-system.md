# Numa design system

## Try the components

Start **Numa.Web** with its Development profile and open `/_design` on that reader. For example, a reader at `http://127.0.0.1:5088` serves the [component gallery](http://127.0.0.1:5088/_design). Complete local profile selection first if enabled. The gallery has no link in the product navigation. The host rejects the route outside Development, and the component also checks the environment.

Use Reader, Studio and TV density with full, tablet or phone width. Switch between Daylight and Midnight. Edit a cue, try the empty, invalid and long states, and use **Adjust levels**. Hover, hold, tab through or activate an action to see native interaction states. The chart and the audio level control are interactive. The gallery uses fictional data and never saves a book.

## One visual language

The manuscript workspace uses the same dark palette, translucent panels and selected tab treatment as Library and Shop. Shared Studio styles and scripts live in [Numa.BookStudio.UI](../src/Numa.BookStudio.UI/wwwroot/). Keep controls legible with the cover hidden for increased contrast or reduced transparency.

The reader and Studio load [numa.css](../src/Numa.Web/wwwroot/numa.css) before their feature styles. Studio links the file through its project, and the application embeds the same source for standalone documents. Rebuild both hosts after editing it. The standalone sign-in flow and reports do not need a Blazor circuit.

| Role | Use |
| --- | --- |
| Typography | `--serif` for sustained reading and titles, `--sans` for tools, `--title`, `--section` and `--label` for hierarchy. Use tabular numbers with units. |
| Surfaces | `--paper` for the canvas, `--surface` for working areas and raised panels, `--tint` for a selected or grouped area. Group content with space and rules first. |
| Colour | Pair `--ink` and `--muted` with their surface. Pair `--navy` with `--on-action`. Reserve red for markers, emphasis and errors. Add text, weight or shape to convey state. |
| Rhythm | `--space-1` through `--space-6` run from 4 to 32 px at the default scale. Use `--gutter`, `--panel-pad`, `--control` and `--icon` for density-aware sizing. |
| Focus and depth | Use `--focus-ring`, `--control-line`, `--radius`, `--panel-radius`, `--dialog-scrim` and `--dialog-shadow`. Keep shadows for overlays. Test high contrast and reduced motion. |
| Navigation | Use `numa-tabs` for groups of links or buttons and `numa-tab` for a single peer. Add `numa-tabs-rail` on a dark masthead. The active item has a tinted background, a heavier label and a two-pixel underline. |
| Selection | Use `numa-row` for a list with a leading marker and `numa-choice` for a selectable option. Drive selection from `aria-current`, `aria-pressed` or the appropriate widget state. Keep keyboard focus distinct when an item is selected. |
| Branding | Use the white symbol and wordmark directly on the dark navigation rail. Keep the navy and red originals on light backgrounds. |

The default reading surface follows the book’s time, weather and interior lighting. [ambient-light.css](../src/Numa.Web/wwwroot/ambient-light.css) changes semantic colours for the page and its top layers together. Keep the lighting behind artwork. A preview in the gallery may override density and light locally. Keep those controls out of the reader.

## Add a control or surface

1. Start with a native element and the shared roles. Use a visible label with each input, accessible names for icons and a clear primary action. Keep layout rules with the feature.
2. Use `.numa-panel` or `.paper` for a coherent group, `.numa-actions` or `.actions` for actions, `.button` and `.button-secondary` for the hierarchy, `.icon-button` for a compact command and `.numa-table` for an independently scrollable table. Set `aria-current`, `aria-pressed`, `aria-invalid` or `aria-busy` according to the actual state. For a delayed operation set `aria-busy="true"` on the activated button, disable conflicting actions and clear the state on success, failure or cancellation. Keep the button mounted while waiting. The shared `button-progress.js` handles validated native POST forms and observes disabled Blazor actions. Leave scene requests to the reader’s own progress handler.
3. Put reusable Blazor behaviour in `Components/Controls` and Razor Pages compositions in `Pages/Shared`. For example, `<LevelField Label="Intensity" Value="35" Appearance="intensity" />` lets the range own the percentage. Both input methods raise the same range events. Use the existing reader icon component and the Studio navigation partial.
4. Use a native modal dialog for a blocking decision and a popover for an anchored menu. Center every modal in the viewport, including Profile, Settings, Reading appearance and reading entry. Use `data-centered` on dialog-like masthead popovers. Anchor only menus and tooltips to their controls. Give the layer a name, a keyboard path and a visible close action. Use light dismissal only when cancelling is safe. Protect entered text and restore focus. The Studio editing guard keeps a dirty flag in memory without storing the manuscript in the browser.
5. Audio controls expose `audio-panel`, `audio-level` and `audio-select` shadow parts. Keep functional defaults in the players. Apply common presentation through the shared stylesheet and check floating and toolbar modes.
6. Keep reader screens in the same tab. Use `Navigation.OpenInPlace` for programmatic routes and plain links for ordinary destinations. Keep map actions and artwork dialogs local to the current screen. Use the book’s own page controls for reading history.
7. Add a real example in [DesignGallery.razor](../src/Numa.Web/Components/Pages/DesignGallery.razor). Include long labels, invalid and disabled states where applicable. Add a keyboard and narrow-width regression and update the [coverage checklist](ux-migration.md).

## Check a change

Run from the repository root with .NET 11, Python and Playwright Chromium available. Use a disposable loopback database for live checks and substitute the actual host ports.

```powershell
python tests/browser/design_system.py
python tests/browser/design_system.py http://127.0.0.1:5168 http://127.0.0.1:5169
python tests/browser/ambient_lighting.py
python tests/browser/reading_comfort.py
pwsh -File scripts/Test-Isolated.ps1 -Offline -CheckArguments --launch-checks
```

The first command scans source dependencies and controls. The second compares the stylesheet served by both hosts to the source file, watches the browser for missing assets and exercises the gallery. Verify published output separately and confirm the gallery returns HTTP 404 outside Development.
