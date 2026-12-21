# Giving instructions and following correspondence

## Batch 1 · Waiting until a particular time

On **Read**, use **Write your own action** below the text. The reader and Book Studio preview understand the same clock requests.

1. **AM and PM.** Try `Wait until 6:45 pm`. On a 24-hour story day, 12 am is midnight and 12 pm is noon.
2. **Quarter past and half past.** Both `Wait until a quarter past six` and `Wait until half past three pm` work.
3. **Quarter to.** At 11:30 pm, `Wait until a quarter to 12 am` targets 11:45 pm.
4. **French fractions after the hour.** Try `J’attends jusqu’à une heure et quart`, `Attendre jusqu’à midi et demi` or `Attends jusqu’à 14 h et demie`.
5. **French fractions before the hour.** `Attendre jusqu’à dix-neuf heures moins le quart` targets 18:45. `Attends jusqu’à minuit moins le quart` targets the final quarter hour of the day.

The book sets the length of its day. An hour without AM or PM uses the story clock directly. For example, half past three means 03:30. Noon comes halfway through the story day. AM and PM require a 24-hour day.

A time that has passed refers to the next day. Asking for the current time leaves the reading in place. A single wait is limited to 1,440 story minutes, and interruptions can bring it to an earlier end.

## Batch 2 · Referring to the displayed choices

Type the request in the action box. Review the proposed label, then confirm it or revise the request.

6. **Last choice.** Try `The last option` or `La dernière option` on a short final page.
7. **Penultimate choice.** `The second-to-last choice` and `L’avant-dernière` need at least two displayed choices.
8. **Numeric ordinals.** Use `the 2nd option`, `le 2e choix` or `la 3ème option`. An isolated number can still be a quantity or a reply.
9. **Natural requests.** Try `I’ll take the first`, `I would like the third one` or `J’aimerais la deuxième`.
10. **Only choice.** `The only choice` and `La seule option` work when exactly one option is on display.

Positions follow the current filtered page, the choices offered at the current paragraph or the answers to a clarification. Asking for an unavailable position leaves the decision open. A specific authored command or an answer expected by a character keeps its existing meaning.

## Batch 3 · Finding someone to address

When two or more people are available, open **Find someone** below the text on **Read**. The list comes from the current viewpoint and scene.

11. **Search by public name.** Typing `andre` also finds `André`.
12. **Find people who can receive speech.** Choose **Speech** under Communication. Someone who understands you may still be unable to speak back.
13. **Find people who can receive signals.** Choose **Gesture or signal** to include people who can also receive speech. **Gestures and signals only** narrows a mixed group further.
14. **Find a shared language.** Use **Understands** when the scene identifies the languages you can use. Combine a language with the signal filter to find someone who understands both.
15. **Preview communication methods.** Each card lists the ways you can approach that person. Selecting a person with more than one method opens **How to communicate**.

Filtering preserves the current recipient, communication method and draft. Choosing another person or method remains a separate action.

## Batch 4 · Following correspondence

16. **Open a person's correspondence.** In **Explore → People**, choose someone, then **Browse correspondence**. The notebook selects that correspondent. A mention of their name in another person's letter is excluded. Use **Back** to return to the profile.
17. **Filter by channel.** Choose a letter, email or text message. Only channels present in the visible messages appear. This works alongside searches, direction and follow-up filters.
18. **Check outstanding replies.** Under **Reply deadline**, choose **Overdue**, **Due now** or **Upcoming**. Due now means exactly the current story minute. Answered messages leave this list.
19. **Prioritise deadlines.** **Earliest reply deadlines first** puts the oldest overdue requests first, followed by nearer and then later deadlines. Undated messages follow in recent order.
20. **Read the surrounding scene.** Choose **Read scene** on a message linked to a visit by your character. If the letter appears in the prose, the reader opens at the group of paragraphs containing it. Otherwise the visit opens at its beginning. Browse eight paragraphs at a time without advancing the reading.

The notebook reviews up to 128 recorded messages for the viewpoint. **Include older passages** checks another 12 visits for letters printed within the prose. An embedded letter with no recorded sender or channel stays outside filters that require that information. The current scene shows only complete paragraphs you have reached.

## Checks

From the repository root with restored dependencies, run the focused regression checks using local fixtures.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --reader-interactions
```

With the development books installed, run the same check command with `--current-edition` for Gold Rush, `--reader-history` for long histories, `--reader-intentions` for bilingual requests and interruptions, or `--request-clarity` for menu and confirmation behaviour.
