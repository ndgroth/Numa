# Asking for the right action

When a request could mean several things, the reader can offer up to four choices. Select a label to confirm it. **Revise request** returns to the wording you typed. A clarification leaves the story clock, possessions and reading history unchanged.

## Batch 1 · French references

1. **Pronouns.** “Je veux l’examiner” asks which visible object to examine. “Je voudrais la suivre” asks whom to follow.
2. **Groups.** “Je lis l’une des lettres” lists eligible letters. Another letter can enter the list after a discovery.
3. **Directions.** “Celui de l’ouest, s’il vous plaît” looks for a matching direction in the available actions.
4. **Self-corrections.** “Lire le bulletin météo, non, je voulais dire lire la table des marées” asks for confirmation of the revised action.
5. **Shared verbs and nouns.** “Dois-je suivre Ada ou Nina ?” and “Quelle lettre dois-je lire, celle du pilote ou celle du capitaine ?” preserve the order of the alternatives.

## Batch 2 · Inventory and handoffs

6. **Missing recipient.** “Donne-lui le sifflet” asks which eligible person should receive it.
7. **French handoffs.** A French edition can show “Donner « sifflet » à Nina” in both the menu and the journal. An offer may be declined. Existing English command aliases still work.
8. **Missing destination.** “Je range le ruban” lists accessible storage places with room for it.
9. **Missing item.** With two objects in hand, “Donne-le à Nina” asks which one. The recipient stays fixed. “Range-le dans ma poche” keeps the pocket as the destination.
10. **Storage moves.** “Déplace le ruban de mon sac à ma poche” moves the existing item only if it is in that bag and the pocket has room. English also supports “Move the ribbon from my bag to my pocket.”

## Batch 3 · Precise commands

11. **Walking instructions.** “Je vais à pied dans la cour” and “Va dans la cour à pied” preserve the mode of travel.
12. **Entering a place.** “Entre dans l’entrepôt” can use the only ordinary walking route. A competing route requires a choice.
13. **Short object names.** “Sonne la cloche” can identify a single visible local bell when the setting supplies the missing description.
14. **Identity or movement.** “Je suis Nina” can mean “I am Nina” or “I follow Nina.” The reader asks before following.
15. **Explicit tools.** When opening or closing something, a request to use an unsupported tool is refused. An authored method such as using the correct key still works.

## Batch 4 · Choosing by number

16. **French option numbers.** Try “Choix numéro deux” or “L’option n° 2”. An isolated number can be a quantity or a spoken answer.
17. **Polite ordinals.** “La troisième, s’il te plaît” and “The third one, please” show the selected label for confirmation.
18. **Filtered pages.** “Option 2” uses the second action on the page you see, even after filtering or paging. Cancelling the review restores the filtered page. An empty page offers nothing.
19. **Passage markers.** A numbered choice at an intervention uses only that paragraph’s choices. The rest of the chapter stays undisclosed.
20. **Numbered replies.** When answering a clarification, “Choix 2” refers to the second proposed answer. The reader shows that answer alone for confirmation. A number outside the list leaves the question open.

## Verification

The two frozen harbour sets contain 200 English and French requests in total. The checks independently submit each original request to the reader and Studio. A deliberate confirmation counts separately from a completed action.

| Measure across both sets | Before | After |
|---|---:|---:|
| Ambiguous French requests clarified | 8/20 | 20/20 |
| Ambiguous English requests clarified | 20/20 | 20/20 |
| Blocked requests refused outright | 36/40 | 40/40 |
| Executable French requests completed directly | 56/60 | 59/60 |
| Executable English requests completed directly | 60/60 | 60/60 |
| Unauthorized or incorrect turns | 0 | 0 |

These are results for fixed examples. The remaining confirmation is the identity ambiguity in “Je suis Nina.” Previously, four blocked requests produced a proposed alternative without committing a turn.

Run the following checks from the solution directory with the development editions and fixtures available.

```powershell
dotnet build Numa.slnx --disable-build-servers --no-restore -warnaserror -m:1
$env:NUMA_CHECK_LOCAL_POSTGRES = '0'
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --request-clarity
dotnet $checks --unseen-intents --details
dotnet $checks --reader-intentions
dotnet $checks --reader-decisions
dotnet $checks --current-edition
dotnet $checks --reader-recall ../NumaData/books/war-and-peace/1.3.1
```
