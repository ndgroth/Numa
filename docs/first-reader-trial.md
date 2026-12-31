# First reading trial

Milestone 234 in the [development plan](next-development-plan.md) requires five people who have never used Numa. **No participant results have been collected.** Browser automation checks the controls. The observed trial measures whether a person can discover them.

## Set up the session

Use the latest authorized *Nika* edition in a disposable library. Prepare five separate accounts with access, no reading history and live generation off. Use the same build and edition for all five. Record the build, edition digest, device, viewport, input method and assistive technology. Use participant IDs A through E and keep identifying information and private text out of the report.

Recruit two touch readers at 390 × 844, two keyboard readers at 1366 × 855 and one reader at 2560 × 1600. Include an experienced screen-reader user on their usual browser and assistive technology. They should be new to Numa. Ask them to describe what they hear when the page changes, what choices are available and where focus returns after a dialog closes. Record the actual software versions.

Start at the bookshelf. Read out one prompt at a time, without pointing, demonstrating, naming controls or suggesting a route. Observe the first attempt. If someone asks for help, gives up or needs a prompt, record that before helping them reach the starting state for the next task. A later successful retry does not change the first score. Record the first hesitation, unexpected route or misunderstood label in the reader’s own words.

## Task cards

Only read the middle column aloud. Use the final column to verify each outcome.

| Task | Prompt for the reader | Observer check |
| --- | --- | --- |
| Start | “Open Nika and experience the opening as Max.” | The opening scene is shown from Max’s viewpoint. |
| Recall | “Save a passage that interests you. Move on a page, then find those words again.” | The same passage returns. Story time and turn count stay unchanged. |
| Locate | “Show me where you are in the story and which places are nearby. Stay where you are.” | The current place and nearby places are identified. No travel or story action occurs. |
| Switch | “See this scene from another character’s point of view.” | One available character is selected. No draft or private detail from Max carries over. |
| Act | “Have your character do something that fits the situation. Tell me what changed.” | The intended action occurs exactly once and the reader can identify its effect. |
| Resume | “Stop partway through the passage and leave the book. Return to the words where you stopped.” | The same reading, character and visible paragraph return without an extra decision. |

Use a passage with another available role for the switch. For a separate shared check, have a partner occupy one role and save a private passage. Ask the reader to choose a different available character while the partner tries to claim the same role. Inspect both sessions after reload. Exactly one claim should succeed. The other reader must keep their previous role, and each reader must retain their own position, private marks and knowledge. Record any extra page turn or disclosure.

## Scoring

Enter **I** for independent success, **H** for completion after help, **F** for failure and **U** for an unobserved trial. Record the observed turn count before and after each task. Keep a separate row for each hesitation, including the participant ID, task, first action, intended result and outcome.

| Participant | Start | Recall | Locate | Switch | Act | Resume |
| --- | --- | --- | --- | --- | --- | --- |
| A | U | U | U | U | U | U |
| B | U | U | U | U | U | U |
| C | U | U | U | U | U | U |
| D | U | U | U | U | U | U |
| E | U | U | U | U | U | U |

Report the number of independent successes for **each** task. Require five observations per task and at least four independent successes in each column. Any unintended turn, lost position, duplicate role claim or disclosure in either the automated checks or observed sessions keeps this milestone open. Do not combine results from different builds into one five-person trial.

## Automated coverage

Run the [offline fixture](../tests/browser/first_reader.py) with Python and Playwright Chromium. It exercises the production pager, notes and text size controls at all three viewport sizes. It checks touch events, keyboard input, focus after a note jump, highlights in a spread and the text exposed through the browser accessibility tree. A human screen-reader session is still required.

```powershell
python tests/browser/first_reader.py
```

For routine local reading verification, use the [single guest reading check](living-reading.md#verification). It requires no new account and checks deletion of the reading and journal.

Run the account-based integration suites only on a disposable loopback Numa server seeded with the current *Nika* and *Tom Sawyer* editions. [DisposableReaders](../tests/browser/disposable_readers.py) records successful registrations in memory and signs in separately to remove each generated account at teardown, including on assertion failures. Keep the server running through teardown. Forced process termination or server failure can interrupt cleanup. The bookshelf suite also deletes its own temporary readings. Supply a test redemption code through `NUMA_TEST_PROMOTION_CODE` when needed. The shared chapter test needs two separate readers with book access.

```powershell
$origin = 'http://127.0.0.1:16684'
python tests/browser/library_openings.py $origin
python tests/browser/reader_appearance.py $origin
python tests/browser/personal_notes.py $origin
python tests/browser/read_together.py $origin --chapters
python tests/browser/read_together.py $origin
```
