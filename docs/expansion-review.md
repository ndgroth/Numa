# Reviewing optional adult prose

See also [the server settings](adaptive-routing.md#optional-prose-expansion) and [the package contract](story-format.md#format-50).

Format 50 adds an optional approval on a character opening or a voluntary action. Each approval belongs to a single passage in the current manuscript. An edition with at least one approval requires adult confirmation. Existing editions keep their original wording and format until an editor approves a specific passage.

## Find the evidence

Open **Book Review → Themes and relationships → Optional adult expansions**. The report examines character openings and structured participation decisions in the matching build. It uses recorded speakers, the author’s content settings, scene direction and participation rules. It does not infer a sexual encounter from clothing, authority, a relationship rating or a conversation.

| Category | Meaning |
| --- | --- |
| Approved | An editor marked this exact opening or stage. Live eligibility must still pass. |
| Candidate | A marked opening has attributed speakers, or an adult agreement has a voluntary stage. The editor must assess the words and the context. |
| Incomplete | The opening lacks either the scene designation or the attributed dialogue needed for the review. |
| Authored | The passage has a structural restriction or the decision must retain its authored wording. |
| Unmarked | There is no structured basis for a review. |

A gap in an older edition says nothing about consent or the subject of the underlying manuscript. Inspect the source before deciding whether to annotate anything.

### Looking for unmarked material

For adult titles, **Find passages for review** uses the local embedding model from the private `Numa:Studio:ExpansionReference` file. The development setting points to a small independent topic reference in the external fixture directory. On another installation, provide an absolute path using the [same reference format as theme discovery](theme-retrieval.md). The reference contains examples of topics and never authorises a passage.

An interactive search checks up to 256 excerpts, optionally narrowed to one chapter. It looks for two distinct complete statements followed by narrative space. It ranks the surrounding text and tests closeness against competing readings such as recollection, pressure, professional tasks or a discussion about somebody else. Up to twelve excerpts are shown. Similarity cannot determine whether these people are adults, what they agreed to, or whether the writing needs more detail. These are private leads. Protected scenes and structured refusal or coercion stay outside the search. No search calls OpenRouter.

Run `--expansion-find $edition $reference --wide` to test up to 1,536 excerpts in an adult publication and compare four independent examples. The local model must be installed. Excerpt counts describe sampled conversation windows rather than all manuscript paragraphs.

## Approve one passage

1. In an editable project, choose **Edit scene → Optional adult prose expansion**. Select **Approve or replace**, choose the opening or voluntary stage, and select the source citation.
2. Copy one unique stretch of narrative text after the participants’ affirmative statements. Use 6–240 characters from one paragraph, outside dialogue. The cue identifies the paragraph. It does not replace the authored words.
3. For an opening, choose a named participant who can converse with the viewpoint. Copy each participant’s distinct, complete affirmative line, including quotation marks. Studio checks the speaker attribution. For an action, review the [negotiated adult roles](participation-rules.md) and the specific stage. The existing agreement supplies the participants and the two lines.
4. Verify the participants’ ages at the time, the meaning and scope of their agreement, and the absence of pressure or withdrawal. Confirm the three review boxes. **Save and validate** applies the approval locally. It neither requests prose nor publishes the book.
5. To remove an approval, select the same target and choose **Withdraw approval**. A change to the source, participants, choices, style or passage can require a new review. A draft upload cannot introduce an approval.

The engine checks the edition, actual viewpoint, current passage, identity, communication, pressure, relevant recorded boundaries and any known ages. A voluntary step additionally needs the real completed turn, correct agreement, active stage, partner and unchanged outcome. Branches, interrupted passages, alternate openings and authored-only directions retain authored prose.

Run `dotnet run --project tests/Numa.Checks -- --expansion-review` for the offline scene and action checks. Run `--expansion-audit <edition-directory>` on a published package to compare the structural inventory with a bounded sample from actual openings. The audit never creates an approval or writes a reading.

## Reader settings and privacy

Open **Live AI options → Fully dynamic → Explicit** in a personal reading. The switch is off by default. It requires a signed-in reader, the adult confirmation screen, an edition with approved sites, a configured server route and a per-turn and per-reading budget. Turning the switch on by itself sends no text and takes no turn. A fork or new volume needs a fresh choice.

For an eligible opening already on screen, select **Expand this passage** and confirm the displayed maximum. Later eligible passages and completed voluntary steps can use the existing automatic turn authorisation. An operation has at most three expansion calls under the same spending limits. The reasoning model first checks the specific agreement, activity, scope and literary fit. The writing model may then supply one paragraph of 28–1,200 characters following the marked paragraph. The independent reviewer must validate the words, participants, scope, physical continuity, viewpoint, outcome and voice. No fallback model is asked to overturn a refusal. A charge for completed checks or writing can still apply when the original is retained.

Only the visible paragraph, up to 420 surrounding characters on either side, the two cited statements and limited presentation context enter an expansion request. The final review also receives the proposed paragraph. Source paragraphs over 1,800 characters are skipped. The system never sends the manuscript, cast records, account, arbitrary reader prompt or a future chapter through this route. The configured models remain subject to their own provider contracts.

An accepted paragraph is saved separately on this private reading. **Read the author’s original** switches back without spending credits or taking a turn. Turning off Explicit hides the saved paragraph. This does not erase the existing receipt. A refused attempt retains no rejected text and prevents an automatic paid retry on that visit. To avoid word-offset errors, narration, illustration requests and personal note controls use the original version. Decisions, story time, evidence, later prompts and exports keep the original text. Brief presentation takes precedence over expansions.

Run the additional checks with `--expansion-reader`, `--expansion-routing` and `--expansion-display`. The accounts, requests and replies in these checks are simulated. The last check uses Chromium against a temporary Blazor host at desktop and phone sizes.
