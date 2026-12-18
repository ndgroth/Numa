# Finding evidence and rereading passages

Use **Explore → Discoveries** to check what the current character knows. Use **Personal notes → Search reading** to find something you remember reading on this path, including passages from another viewpoint. Searching or opening a preview leaves story time and the current page alone.

The English questions below use the existing reasoning feature in interactive scenes in format 22 and later. They record a recall turn with zero elapsed story minutes. A book supplies its own evidence, characters and correspondence. The names and topics below are examples. The notebook and passage search can also work with older editions. In particular, *Gold Rush* 3.0.7 uses format 19.

## Batch 1. Check what someone told you

1. **Which accounts conflict?** Compare opposing versions, even when the two most recent reports agree. The answer can include three pairs of statements.
2. **What did I see for myself about the gate?** Isolate firsthand evidence. Leave out “about the gate” to review several topics.
3. **Who told me about the gate?** Check the speaker and distinguish when the observation was made from when it reached the character. Unidentified sources stay unnamed.
4. **Which reports are out of date?** See earlier observations whose conditions have changed or expired. A correction can retire a statement.
5. **Has Vela been reliable about the gate?** Compare what this character heard with their later independent checks. Reports made in company and without visible company have separate results. An ambiguous name needs clarification.

Review uses the latest 64 eligible accounts and distinguishes independent sources from repetitions. Ordinary answers show up to eight entries within the existing text limit. A missing record gives no verdict on the person's honesty.

## Batch 2. Follow correspondence

Open **Explore → Correspondence** and choose **Follow-up** when available. Combine it with a direction and a word or name. The mailbox covers up to 128 recent recorded messages. Letters printed in passages only have the information shown on the page.

6. **Which replies am I waiting for?** See time remaining, replies due now and time overdue. **When is my next reply due?** skips missed deadlines.
7. **What replies have I received?** Match an understood reply to the original message sent to that person. An unopened letter stays sealed.
8. **Were my messages understood?** Look for a read-back, dispute, clarification or confirmation. Delivery alone leaves understanding unconfirmed.
9. **Which messages were corrected?** and **Which messages have expired?** Find changed information while keeping the words the character sent or understood.
10. **Which messages are confidential?** Review requests to keep information private or withhold the source. A sender learns about a breach only when evidence reaches them.

## Batch 3. Search reading

11. Enter a phrase with straight or curly quotation marks, apostrophes, common dash variants or extra spaces. The result retains the original typography.
12. Inspect the highlighted words of each non-overlapping occurrence within a paragraph. **Go to page** jumps to the match when the current passage supports it.
13. Choose a visited chapter. When a turn contains both the result of an action and the opening of a new chapter, each part belongs to its own chapter.
14. Choose a recorded viewpoint. The chapter and viewpoint selectors appear when there is more than one choice. Search covers 32 candidate turns at a time and shows 12 matches per page. Use **Earlier turns** to continue.
15. Select **Read passage**. Browse four paragraphs at a time and use **Return to selection** to find the original match again. The preview stops at the last displayed word.

## Batch 4. Review discoveries

16. See dated testimony and observations alongside questions, overheard remarks, known facts, connections and consequences. The same disclosure rules apply to the account list and the reader's summaries.
17. Search by person, place, topic or wording. Places refer to the recorded visit where the character learned something.
18. Choose **Firsthand observations**, **Reports from others**, **Conflicting accounts**, **Out of date** or another category to narrow the results.
19. Use **Older** and **Newer** to review ten entries per page. Dated visits come first. The list includes older learned facts beyond the previous first 32 entries.
20. Choose **Read passage** on a linked entry. The preview shows up to eight complete paragraphs at a time. A summary with no recorded visit has no link. Other viewpoints and unfinished source sections stay separate.

## Repeat the checks

From the Numa workspace, use the standard Debug output with the local development editions. The optional folder on the first check selects a complete-book route with at least 35 continuous chapters for a long search and reload.

```powershell
dotnet build Numa.slnx -warnaserror --disable-build-servers -m:1
$env:NUMA_CHECK_LOCAL_POSTGRES = '0'
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --reader-recall ../NumaData/books/war-and-peace/1.3.1
dotnet $checks --current-edition
dotnet $checks --reading-review
dotnet $checks --personal-notes
dotnet $checks --independent-conversations
dotnet $checks --reply-scenes
dotnet $checks --horizons
dotnet $checks --intelligence
python tests/browser/first_reader.py
```

The current-edition check follows *Gold Rush* through viewpoint changes, a later callback and replay. The personal-notes compatibility check uses an earlier gate route. The focused checks also exercise independent stories, including deliberately conflicting, delayed, confidential and retracted reports. The browser script above covers the offline pager. The [full personal notes browser test](../tests/browser/personal_notes.py) requires a disposable local reader with the matching edition.
