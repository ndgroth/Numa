# Communication in the reader and Book Studio

On **Read**, open **Find someone** below the passage to see how each person can be addressed. **Understands** filters the languages the viewpoint can use with that person. **Reply to speech** distinguishes a possible spoken reply from someone who can receive words and may respond another way. In Book Studio, **Participation → Evidence → Nonverbal response** locates proposed or applied roles with a cited signal.

## Batch 1 · Import the encounter

1. Recognize a directed gesture in the current source passage. An outgoing wave establishes the recipient’s presence. A gesture back shows the counterpart’s attention.
2. Recognize an immediate nonverbal reply to the named viewpoint in the same paragraph. An intervening address by someone else breaks that attribution.
3. Keep people who cannot speak in the scene. Departure and absence still exclude them, and silence can stop a sequence of spoken lines.
4. Let a direct address reach a known signaling contact when the source has already established their response habit. Apply language comprehension at the turn where it is known.
5. Verify the cited signal when compiling a draft. Quoted reports and actions beyond the source cue cannot supply the evidence.

## Batch 2 · Resolve delivery

6. Offer speech only where sound can reach the recipient. Glass can leave a visual channel open. A wall can close both.
7. Offer **Audible signal** when the recipient can hear but cannot see a gesture. A suitable sound can carry without a shared language.
8. Recheck the actual gesture, sound or spoken volume before committing the turn. A named but unreachable contact stays out of provider interpretation.
9. Keep an acknowledgment out of the passage and memory when the viewpoint cannot perceive it. Record audible signals for eligible listeners without copying them into dialogue.
10. Use the same delivery checks and reply rules in additional encounters visited from a side scene.

## Batch 3 · Present the available methods

11. Project the possible reply direction separately from the language the recipient understands.
12. Filter contacts by the possibility of a spoken reply. Combine that filter with the person’s name or a language.
13. Show the same method and reply summary below the passage on **Read** and in **Explore**.
14. Change the reader’s input guidance to ask for a sound when the selected contact can receive only an audible signal.
15. Show the same guidance in the Studio preview and preserve separate drafts for each recipient and method.

## Batch 4 · Review and check the evidence

16. Label the Studio role **Can respond** so it covers signaling as well as speech.
17. Filter proposed and applied roles by **Nonverbal response** and show the source citation in the review.
18. Keep an explicit hearing barrier separate from a visible response in the same scene.
19. Check imported nonverbal encounters, reader submissions, reply filtering and the normal Studio review with independent fixtures.
20. Play the current Gold Rush edition again, including its opening, alternate viewpoints and saved consequences.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --cast-evidence
dotnet run --project tests/Numa.Checks --no-build -- --communication
dotnet run --project tests/Numa.Checks --no-build -- --studio-review
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
```
