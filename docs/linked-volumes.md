# Linked volumes

See [reading out of story order](narrative-depth.md#reading-books-out-of-story-order) for optional format 12 chronology, stable facts, outstanding threads and agreements.

Supply `volumes` on both drafts or editions using format 10 or later. Format 12 supports [out-of-order stories, sealed future facts, agreements and unfinished work](narrative-depth.md#reading-books-out-of-story-order). Pin the exact book ID and edition in both directions. Only the listed authored endings permit continuation. An independent ending keeps its own outcome.

In this example the first edition is `outbound` version `1.0`.

```json
{
  "volumes": {
    "next": { "bookId": "return", "edition": "1.0" },
    "exitScenes": ["finish"],
    "characters": ["protagonist", "clerk"],
    "items": ["chart"],
    "facts": ["promised"],
    "situations": ["fare", "berth"],
    "arcs": ["return"]
  }
}
```

In `return` version `1.0`, use the same lists of returning entities, remove `next` and `exitScenes`, and add `"previous": { "bookId": "outbound", "edition": "1.0" }`. A middle volume can declare both neighbours. Each list accepts up to 256 distinct local identifiers. The optional `development` list names learned tracks. Equipment and condition requirements are evaluated again on entry.

## What survives

The reader checks ownership and the saved edition before starting a separate reading. Both volumes must explicitly share each ID. Keep the same character identities, object names, fact meanings and situation scales. Include owners, holders and counterparties. Scene-local surfaces stay in their original volume. Shared places require the same explicit place ID. The carryover includes an object's identity, custody, consumption, age and condition. An absent shared fact replaces any standalone default for that ID.

The sequel starts on its own clock at revision zero. It restores the actual state and each observer's most recent report before opening events. Unseen changes remain private. Retain compatible stage IDs for continuing arcs and provide a way forward for readers who never made a given commitment.

The new reading holds a reference to its predecessor and a snapshot of the shared state. Raw conversations, private notes, unfinished commands, branch proposals and future passages stay out of that snapshot. See the [linked volume tests](../tests/Numa.Checks/Core/Continuity/SequenceAndVolumeChecks.cs).
