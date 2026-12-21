# Reviewing a draft in Book Studio

Open a manuscript in Book Studio. Search the imported text even before a draft exists. Cast review appears when the project has relationship records, participation review requires a draft, and **Play draft** opens a compiled build.

## Batch 1 · Search source

1. **Jump to chapter** opens a chapter by title and number. For books with over 200 chapters, enter the chapter number.
2. **Previous chapter** and **Next chapter** cross chapter boundaries. Going back opens the previous chapter’s last page.
3. **Find in manuscript** searches up to 160 characters across the imported text. Straight and curly quotes, common dash forms and repeated whitespace match. Each result represents one paragraph, with 25 results per page.
4. **Search within** limits results to one chapter. Choose **All chapters** to search the whole manuscript again.
5. **Read in context** jumps to the cited paragraph and highlights up to 64 matches per paragraph. **Back to matches** restores the results page. PDF links retain the original page numbers.

Search terms are part of the page address. Consider what they reveal before sharing a link.

## Batch 2 · Review relationships

6. **Active in chapter** finds relationships whose period includes that chapter, including profiles that apply only to cited scenes.
7. **Cites chapter** checks the profile’s explicit evidence. A profile covering chapters 1–3 that cites chapter 1 is active in chapter 2 even though it never cites chapter 2.
8. **Profile trait** and **Exact rating** match a value on that trait. Search for a trait first to see rating suggestions. A rating of `9` and a rating of `9/10` remain distinct.
9. **Conflicting records only** finds disagreements between a profile and the register. Compare the records before approving a response.
10. **Unresolved subjects only** finds relationships with an unidentified subject. Under **Role identities**, **Unresolved roles only** includes ambiguous, quarantined and unmatched roles. A role with a chapter-specific binding counts as resolved.

Opening **Review story responses** and returning preserves the filters, results page and selected card.

## Batch 3 · Review participation

11. **Role** filters by speaking, hearing the viewpoint, witnessing actions or being present only. A participant can have several capabilities.
12. **Viewpoint** narrows the review to one point of view. Combine it with a name, scene title or chapter.
13. **Presence** separates people newly added to a scene from changes to people already present.
14. **Evidence** distinguishes a direct scene cue from an exchange that continues into the scene. Follow a paragraph link to compare the cue with the source.
15. **Selected roles** lists the proposed changes on the current page and counts affected scenes. Select a link to return to its evidence. With JavaScript enabled, this list updates as you tick or clear boxes.

Selections start empty and apply only to the current page. **Apply selected roles and rebuild** creates a draft build. Studio rejects a stale draft or a selection outside the current results. Dialogue approval and publication remain separate steps.

## Batch 4 · Play draft

16. **Playtest** shows the current turn and the story clock. Books without a named calendar use a relative day and time.
17. Expand **Playtest** to see recent actions, newest first. Studio keeps 48 passages, enough for up to 47 complete transitions. Turn numbers keep increasing when earlier passages expire.
18. Each action shows the minutes that passed. An eight-minute repair interrupted after three minutes shows **3 min**. A clock reset shows **Time unknown**. An action that consumed no time shows **0 min**.
19. **Other suggestions** shows the alternatives saved at that decision, in their original order. Earlier sessions can lack labels. Studio skips missing or unverified menus, character selection, viewpoint changes, detours and scenes with intervention points.
20. **Download playtest log (.txt)** saves recent turns in chronological order. It includes the book title, edition, story clock and saved choice labels. Typed action titles become **Typed action**. The download omits request text, passage bodies and session identifiers. Review the saved labels before sharing the file.

Download before restarting or rebuilding. A link belongs to one session, build, reading and turn. If that context changes, reopen the preview for a fresh link.

## Verification

From the repository root, run the focused checks against disposable projects.

```powershell
dotnet build Numa.slnx -warnaserror
dotnet run --no-build --project tests/Numa.Checks -- --studio-review
dotnet run --no-build --project tests/Numa.Checks -- --studio-conversations
```

With the local Gold Rush package available, `--current-edition` also compares Karla’s actual opening choices with the saved alternatives and checks a zero-minute recall.
