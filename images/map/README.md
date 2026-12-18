# Numa map markers

The 59 marker designs share the weather icons' rounded shapes, gradients and soft highlights. Plum identifies available destinations and interactions. Muted gray marks known places or characters that are currently unavailable, such as a closed clinic or a character who has left for the evening.

Open [the searchable preview](preview.html) to compare both palettes on light and dark map backgrounds at 24, 32 and 48 px.

Each design is a standalone SVG with a transparent 64 × 64 viewBox. Add `-muted` before `.svg` for the gray version. Both files use the same glyph and coordinate anchor at `(32, 62)`, measured from the top left. At 32 px, that is `(16, 31)`. Use 32 px as a starting size for the marker.

## Changing the palette

Edit `--numa-map-available` and `--numa-map-muted` at the top of [markers.css](markers.css). Each base color supplies the gradient and outline for its whole set. Reload the preview to see both palettes on the sample maps.

On a map page, load the stylesheet and render the marker SVG markup inline so it inherits the page's palette. A standalone SVG opened directly or used as an `<img>` renders with its built-in default colors.

## Choosing a marker

Choose the icon for the place or activity and put any book-specific name in the marker label. A shrine can serve historical fiction or fantasy. A meeting point can serve a romance or a thriller. An outpost can sit on a frontier, at a border or on another planet.

- Use `current-location.svg` for the viewpoint character's position and `location.svg` for a known destination without a more specific icon.
- Use `point-of-interest.svg` for a known place of interest whose significance is still unclear. Use `undiscovered-muted.svg` when the character knows there's something at a location but has yet to discover what it is. Omit the marker when the character has no knowledge of the location.
- Use the investigation site marker for a place the character can investigate, the clue marker for a lead they can follow, and the evidence marker for material they can examine or collect. Reveal the specific marker as the viewpoint character learns its significance.

Give each marker a text label and include the reason for unavailability when the character knows it. For example, “Clinic · opens at 09:00.”
