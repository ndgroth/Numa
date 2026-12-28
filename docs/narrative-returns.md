# Narrative returns and chapter review

## Authoring an earlier decision that matters later

In **Edit scene → Scene direction**, cite an existing passage and a phrase that appears in the viewpoint's own text. Choose the usual techniques for that scene. **Attention**, **Anticipation** and **Judgment** can suggest an ordinary sound, a missing detail, the timing of recognition, self-justification or when to leave an explanation open. These are instructions for literary delivery. They cannot establish a fact about another character.

1. Open **Change this passage after an earlier decision**. Select the earlier decision from the same route and the current decision that could bring it back. The picker offers up to 512 earlier choices.
2. Write the short paragraph the viewpoint could experience now, in the book's voice. Use no new dialogue. The ordinary outcome remains in place. Keep conditional facts, new actions, promises, consent and world changes in the corresponding rules.
3. Choose how recognition changes the delivery. For example, shift the phase from encounter to aftermath and draw attention to a small absence. A return cannot override the approved level of detail.
4. Review the two choices, check the review box and save. An edited source passage or decision invalidates the link and requires a fresh review. Clear the link independently to retain the ordinary scene direction.
5. Play the earlier choice, then take the later decision. Compare with a second reading that skipped the first choice. Check the original outcome on both paths and follow the reflection in the reader's decision journal.

The earlier decision must still be a completed turn in the last 4,096 turns of this history. A source location inside the full chapter does not grant knowledge of that chapter. The later cue must survive the current conditions in the character's own scene. A substituted scene, interruption, failed visibility check or an earlier use of the target decision prevents the reflection. The paragraph passes the disclosure check before it enters the resolved outcome. The engine includes it in the saved receipt when generation is disabled.

## Directed attitudes

The optional `psychology.attitudes` object maps cast identifiers to private statements. The Studio view resolves identifiers against the cast identity register. It shows each direction separately, including missing reverse accounts. An unresolved identity cannot create a meeting. An undated attitude cannot create a rated period, a witness, an offer or permission. Explicit recognition and acknowledgement dates describe the source chronology only.

Use **Directed attitudes** to select a character and a shared chapter. Each side tries a decision from its own opening. The review shows the two actual outcomes if available and identifies any missing replay. A shared chapter is a lead. The page separately counts scenes where both are present on the receiving character's route.

## Chapter readings

In a development rehearsal file, the optional `chapterFile` names a sibling JSON file. The register contains `version` 1, `bookId`, `edition`, `manuscriptSha256` and an array of up to 5,000 `readings`. Keep this input private. Each entry supplies the following fields.

| Field | Meaning |
|---|---|
| `chapter` | Chapter of the current role scene |
| `site` | An object containing `sceneId`, a literal local `quote` and an authored `actionId` |
| `outcomeCue` | Exact words from the authored outcome |
| `focus`, `reading`, `alternative`, `question` | An author-defined area, an interpretation, a competing account and a question to examine |
| `revisit` | Optional `earlier` site, `reflection` and `techniques` for a proposed narrative return |

Selecting a chapter plays the cited choice from an opening. A comparison can follow a local prerequisite first, or one established in a previous chapter. A proposed reflection requires two real paths that reach the same later decision with the same ordinary outcome. The editor sees the proposed paragraph separately after the earlier experience is verified on only one path. This exercise cannot publish a change or modify a saved reading.

## Evaluation

- `--scene-direction` exercises the editor, compiler, delivery to a provider, independent fallback, offline reader, journal and saved paths.
- `--chapter-themes $edition $directory $filename` checks the private entries against the edition and its registered manuscript digest. The separate relationship audit verifies that digest against the current master.
- `--theme-coverage $edition` retains the earlier sampling method. `--theme-depth $edition` also tests other unordered alternatives, decisions opened during the same visit and later actions after a real prerequisite. It checks up to 4,096 pairs, 2,048 additional contexts and 256 prerequisite searches. An inverse pair cannot earn credit twice.
- The expanded report counts independently replayed viewpoints separately. Up to twelve distinct resolved identities in one chapter can be compared after confirming the action and outcome on each route. An exchange or shared knowledge needs its own evidence.

