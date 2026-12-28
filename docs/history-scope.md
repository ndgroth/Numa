# Isolating alternative histories

A newly compiled history carries a `historyScope` on every scene of the changed route, including its endings. All scenes belonging to one history share an opaque identifier. The original route omits the field. The reader derives the intervention point from validated scene links and keeps ordinary turn receipts, so saving, reloading and forking need no extra timeline state. Formats 1 through 29 keep their original interpretation.

## Entering a history

Only one explicit local choice on the original route can enter a given history. The start scene and named scenarios must open outside it. Except for a validated format 39 return, later links, including hidden inspection destinations, stay within the same history and viewpoint, in source chapter order. Calendar perspectives cannot switch to another history at the same time and place.

A rule with no scene selector, including a rule scoped solely by location, applies to the original route. To attach a rule to the changed route, list the exact history scenes in its `scenes` array. The engine still checks all its other conditions. A rule cannot reopen the original future. Unrelated scheduled events keep their own conditions.

The chapter shortcut and opening chart describe the original route. To try the alternative from a fresh reading, reach the intervention and make the choice. To undo the intervention, fork from an earlier decision.

## Returning to the original route

In format 39 a local choice can lead from a changed history to a later original encounter in the same place and viewpoint. It requires the intervention's private fact, a continuous record of the choice and subsequent turns, an unvisited destination, and no outstanding event confined to the changed history. It cannot grant items, invent knowledge, switch roles or reverse time. A direct ending remains available in the changed history. The original turn record survives a return. Prevented events stay prevented.

The import checks both the original and withdrawn paths, then tries pursuit, concession, the separate ending and any return through the normal story engine. The return must reach the intended source encounter and permit another original move. Run `--alternative-futures` for the focused checks.

## Preserving a second event

When two independent events share one source paragraph, a new import can propose a choice that prevents just one. Two reviewed, non-overlapping sentences must account for the entire paragraph. The independent cause must already have happened. The next encounter must be local, directly observable and free of conflicting state, timers, dialogue or handoffs.

The writer supplies only the replacement. The compiler puts the unaffected sentence back in its original position, then a separate review checks the complete result and both possible responses. Earlier approvals keep their original interpretation. If later world preparation makes the intervention unsafe, the compiler drops that proposal. A sentence-level replacement cannot cancel timers or authorize a continuation on the assumption that the entire paragraph disappeared.

## Presentation and geography

The changed route can share a chapter number with the original while depicting a different event. Chapter-wide cast changes, illustration stages and automatic inset placement cannot transfer a later appearance or reveal that event. A speaker retains the voice register established at the intervention. A scene can have its own portrait. An inset intended for a history must cite the exact scene in `sceneIds` and the visible anchor in `afterText`. Generated establishing plates for these scenes omit people and identifying objects.

A reviewed map location can carry its map point into a changed encounter without copying onward journeys or a list of new destinations. At the original site, known public walks can remain available. Once the character moves, a stale journey from the former site cannot move them back.

The `--simulation` checks exercise real choice submission, rejection after reload, location rules and appearance changes. The `--import-media` checks cover explicit history artwork and ordinary chapter placement.
