# Starting, pausing and reflecting on a reading

## Choose how to start

At the viewpoint picker, open **Find your way into the book**. The first choices remain available above it. The picker explains unavailable options for the current edition.

| Option | What happens |
| --- | --- |
| Read | Opens the manuscript in Focus. Escape brings the tools back. |
| Explore | Opens the cast browser and focuses the search field. You can compare roles before choosing. |
| Participate | Starts with the lead character and opens the available actions. |
| Live | Starts with the lead character and opens Live AI options for a signed-in reader. It leaves the existing settings in effect. |
| Listen | Opens the manuscript or the lead character and focuses narration. Press Play when ready. |
| Together | Opens a separate invitation setup when the edition supports it. |

The picker does not start narration, choose a paid model or send an invitation by itself. A content notice can still require a decision before the passage opens.

## Build a private theory

1. Select words in the passage and choose **Highlight or add note**, or open **Menu → More tools → Personal notes** and choose a paragraph.
2. Select **Theory**, enter an idea, and save it.
3. At a later passage, select the relevant words. In **Personal notes → Saved notes**, find that theory and choose **Review evidence**.
4. Choose the visible excerpt and mark it **Supports my theory** or **Challenges my theory**. To use an earlier quotation, choose **Search reading → Link to a theory**.

A theory can link up to 24 different excerpts. A link can change sides or be removed. Editing the theory keeps its original wording and up to seven further earlier versions. Restoring a version preserves the previous wording in that history. Removing a theory removes its linked evidence and versions.

**Remind me in personal notes when details return** is optional. When personal notes open on a later page, the reader checks for shared terms in the original quotation and visible text. The reflection agent receives only the number of matching terms and the distance in turns. A reminder says nothing about whether the theory is true. At an ending, **Review my theories** opens the saved theories for that reading.

Theories and their evidence stay private to the reading. They are separate from character knowledge, prompts and shared conversations. The system stores references to passage words and checks them against the reached text before showing them again.

## Continue on another signed-in device

Open **Settings → This reading → Reading and listening position** and choose **Sync this reading across devices**. Sharing is off initially. Enabling it saves the current place for this reading. Other readings remain independent.

Open the same reading on the other device. **Previously…** offers the saved reading or listening position when the edition, viewpoint, history, turn and displayed wording still match. The reminder can include up to 24 preceding words. Returning to a listening position does not start playback automatically.

- Manual page movement and spoken sentence progress can update the position. Simply opening a tab, resizing text or receiving a background correction leaves it alone.
- The active browser coalesces updates. An immediate disconnect can leave the last confirmed position slightly earlier.
- If another tab has updated the position, **Check other devices** refreshes it. Choose **Use this screen** to intentionally replace it with the current screen.
- **Turn off and remove shared position** removes the server copy. Local browser positions remain available. A stale tab cannot recreate a withdrawn position.

The saved place is independent of the reading revision and story clock. It contains a word offset, segment, turn, listening flag, time and a fingerprint. It contains no copy of the passage. Alternate presentation modes are excluded.

## Share a rating if you wish

At a chapter break, open **Previously…** and choose **How was your reading?**. The same optional control appears after the ending. Select **Review or share feedback**, choose a rating from 1 to 5 and say whether you wanted to keep reading. Only **Share my rating** submits a new answer.

You can review past answers from the same viewpoint, change a rating or withdraw it. Each reading can hold up to 32 answers, one per eligible break. An update replaces that answer. Removing the reading removes all its answers.

The operations summary reports the number of readings represented, number of current responses, average rating and number who wanted to continue. Those figures count submitted answers. They cannot establish satisfaction among readers who did not respond. An empty survey has no average. The summary contains no names, passages, choices, notes or private theories.

## Storage and verification

PostgreSQL uses two product tables, initialized only on the corresponding first write. `reading_private_state` stores private versions, references and the optional reading position. `reading_enjoyment` stores explicit survey responses. Both depend on the parent reading. Evidence also depends on the original note. Existing personal notes, highlights and reading saves retain their formats.

The local developer inspection under **AI activity → Inspect reading → Reading storage** reports the bytes used by notes, private theory history and position, and submitted ratings separately. These values contribute to the total alongside the saved head, journal and chapter plan. The inspection only measures existing storage. It never creates a table. Row overhead, indexes and shared assets are excluded.

The offline checks exercise the normal service boundary with in-memory readers. They cover permission, visibility, stale writes, version restoration, private reminders, passive browser tabs, rating revision and withdrawal. They do not prove live PostgreSQL behavior across two devices.

```powershell
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --reading-evolution
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --expansion-display
node --test tests/browser/reader_pages.mjs
```
