# Photo and inset estimates

The media director asks the photo and inset estimator about the words currently displayed. Each assessment belongs to the current reading, edition, revision, source part and page range. The calculation runs locally. It cannot generate an image, queue a provider request, publish a file or charge the reader.

## Decisions

| Decision | Meaning |
| --- | --- |
| Retain | The reviewed scene illustration or inset is still authorized, present in the edition and anchored to visible wording. |
| Update | The present setting no longer supports an earlier picture, or a reviewed file is missing. An editor needs to review a replacement. |
| Add | A visible action, object or establishing description could benefit from a new illustration. |
| Withhold | The scene cannot be seen, evidence is insufficient, the reading is on a private branch or the relevant words are outside this page. |

A scene illustration belongs in the rail alongside the prose. An inset is anchored to a word within the prose. Each recommendation includes the subject category, reason, one-based paragraph and zero-based word in the saved passage. The end of a word range is exclusive. No character names, passages, filenames, URLs, source prompts or private notes enter the estimate.

## Placement

The estimator first checks the active viewpoint, source boundaries, approved plate evidence and the existing inset projection. A reviewed text repair can change an inset’s word number. The unchanged anchor must still match exactly. An outcome that happens to repeat the same phrase cannot supply a missing anchor in a different arrival.

A page can receive up to twelve reported placements, including at most one optional addition. New placements leave at least sixty words of separation from existing placements on that page. A detail normally starts on the right, switches to the left after a right-hand inset and may use a centered placement at the very end. Dialogue and correspondence cannot suggest a new picture. A quiet scene can remain unillustrated.

These recommendations leave the authored layout and any previous artwork intact. A placement may specify `left`, `right` or `center`. Left and right insets let prose wrap beside them. A centered inset follows its anchor block on its own row, with the next line of prose below the picture. The reader measures that space before pagination and keeps the image on the same leaf as its anchor. An alternate placement in `alsoShow` can set its own side or inherit the primary side. The normal image endpoint retains responsibility for authorization and any separately configured generation. A recommendation has no file access rights.

## Verification

The reader checks use independent in-memory stories. They exercise approved art, a linked chapter, an edited passage, missing assets, changed weather, a new plate, an additional inset, a page cut, a character without sight, replay, cancellation and private metadata. The tests use no image provider.
