# Who hears a choice

Format 54 lets an author give each spoken line in a decision’s outcome its own audience. The text of the button can use any vocabulary. The action, the speech, a partial hearing and a report have distinct records.

## Authoring in Book Studio

1. In the character scene editor, write the outcome with a complete quotation. For example, **Pass the fenrel** might have the outcome *Vera raises a token. Vera whispers, “Wylthorn turns at dusk.”*
2. Open **Who hears each choice** and select **Add or revise a spoken line**. Select the choice and paste the complete line including the quotation marks. Choose Vera as speaker and the intended listener. Cite the listener’s position or participation with exact words from this passage or outcome.
3. Set the delivery and, where relevant, a language the speaker knows. To record a visible action, quote the physical movement outside the dialogue. For an observer who knows Vera under another name, use a detail free of her undisclosed name, such as *raises a token*. The gesture can be seen even when the words are lost.
4. Give a statement a public report topic only when a character could use the words as a claim later. Leave it empty for a greeting or a question. Save the scene. The review shows each line, speaker, listener and supporting quotation.
5. To add another listener, select **Add or revise an overhearer**, identify the line with the same quotation and supply that person’s own evidence. Add a shorter exact fragment if the book supports partial hearing. Repeat for each additional listener and each spoken line.
6. To connect a later choice in this scene to a report the viewpoint received, select **Require a heard report for a later choice**. Select the later choice and copy the earlier line and topic. The earlier choice must keep the reader here. Keep another way forward when someone leaves or the viewpoint cannot understand an answer.

For a silent choice, select **Add, replace or clear the visible action** and quote a single physical detail from an outcome without dialogue. In a draft this uses a `sight` value and an empty `lines` array. Hearing alone cannot supply this observation.

To change a quotation, remove its old binding before replacing the wording. Recheck any prior knowledge requirements. Removing the last line restores the ordinary action summary.

## What changes during play

The character speaking remembers whom they addressed. The intended listener receives the words only when the line reaches them in a language they understand. Passive overhearers must be cited for that line and have a listening role. Presence in the room alone establishes no knowledge. A person who can see an exchange but misses the words may recall the movement or the fact that someone spoke.

Use the existing attention rules for distance, barriers, distraction, interfering noise and available senses. A whisper needs close range for clear hearing. A shout can carry through a door. Glass permits sight and blocks speech. A wall blocks both. A listener one step short of full audibility can receive the authored fragment. A fragment or an unfamiliar language never supplies a full report.

For deliberate listening, choose an earlier clue belonging to the overhearer. While that direct observation is current, the character can attend to this line even if ordinarily distracted. Distance, noise, barriers, available senses and language still apply. The viewpoint cannot choose a printed reply they could only partly hear.

An observer’s impression linked to this action must quote evidence that observer actually received through the specified sense. A motive attributed to the acting character needs their observed gesture or their heard words. Another speaker’s answer cannot establish the acting character’s intent. An optional report enters ordinary knowledge history with its source. A hidden overhearer’s receipt supplies no evidence to the speaker that the person listened.

## Edition data

In the Studio draft, `hearing` belongs to the individual choice. The compiler derives the outcome’s speech spans, audible flag and visible summary. Keep the two citations below in the scene passage or the outcome.

```json
{
  "sight": "raises a token",
  "lines": [
    {
      "speakerId": "vera",
      "quote": "“Wylthorn turns at dusk.”",
      "delivery": "whisper",
      "topic": "turn",
      "listener": { "personId": "bea", "evidence": "beside Bea" },
      "overhearers": [
        { "personId": "mila", "evidence": "Mila waits outside", "fragment": "at dusk" }
      ]
    }
  ]
}
```

Each outcome supports up to eight distinct lines and eight additional listeners per line. Each quotation must appear exactly once. A listener can have an optional `fragment`. An overhearer can also have a `listenAfter` key. The viewpoint must speak or receive every bound line. A second speaker needs a separate line with its own recipients. Direct conversation, participation, timed interruptions and written messages keep their existing controls.

Run `dotnet run --project tests/Numa.Checks -- --communication` for the authoring, compilation, offline reader, saved history and fork checks.
