# Wearables and personal associations

Format 46 lets an author connect a worn article to an encounter, a movement, a sound and an observer's memory. Earlier physical profiles retain their clothing, posture and effort rules. Existing readings use their body, item and experience histories.

## Authoring

In Book Studio, use a character scene's cited `world.body` rule. The draft uses exact choice labels. The compiler resolves these to the current edition's action references. Keep an unrestricted way forward. Inspect the physical limits, cited details and dependent choices under **Book Review → Environments**.

For a passage containing “Alda wore the patent leather zels. Her heels clicked slowly on marble.”, this example assumes the source also establishes the measurements and latch constraint. The body of the rule is shown below.

```json
{
  "key": "climber",
  "posture": "Standing",
  "grips": 2,
  "endurance": 4,
  "clothing": "Work clothes",
  "wardrobe": [
    {
      "key": "working-pair",
      "name": "zels",
      "evidence": "Alda wore the patent leather zels.",
      "outfit": "Work clothes",
      "material": "patent leather",
      "traits": { "Sole": "cork", "Fastening": "braided tie" },
      "heelMm": 95,
      "platformMm": 25,
      "sound": { "sense": "hearing", "text": "Her heels clicked slowly on marble." },
      "association": {
        "sense": "hearing",
        "text": "Alda remembered the three knocks that used to open the archive.",
        "evidence": "Her heels clicked slowly on marble.",
        "when": { "key": "taps", "state": "observed" }
      }
    }
  ],
  "demands": [
    { "actionId": "Use the high latch", "wear": { "key": "working-pair", "minimumRiseMm": 70 }, "effort": 1 },
    { "actionId": "Repeat the archive signal", "wear": { "key": "working-pair", "needsAssociation": true } },
    { "actionId": "Change into canvas shoes", "clothing": "Work clothes", "endClothing": "Canvas shoes" }
  ]
}
```

In an earlier scene give the same viewpoint an [impression](character-reality.md) of kind `clue` with key `taps`, tied to an optional listening action. Skipping it leaves the footwear and sound intact. Only a character who heard the signal can recall it and repeat it. The reader can type `listen` to register the audible detail. Authored cues flow through ordinary observation and sound selection. Changing shoes removes the cue. A remembered sound alone establishes no new contact.

## Continuity

- Give the same article the same key across scenes and viewpoints. Keep `material`, `traits`, dimensions and an optional `itemId` consistent. Use up to 16 articles per profile and 24 custom traits per article. The words of the book determine the article's visible name and evidence.
- The default wearer is the viewpoint. Use `wearerId` for another person present. The association belongs to the current observer. Give each observer their own cited interpretation or omit it. A hearing association needs an audible cue. Attention, barriers, the available senses and environmental masking apply.
- On the wearer's own route, `outfit` follows a clothing state. Use the same physical profile key on later encounters. Other observers respect an earlier change of clothing. For an article that can be transferred or stored, bind `itemId` to an existing local object. Real custody prevails. An article worn in place leaves the wearer's grips free.
- Both measurements in millimetres are needed for a rise limit. Enter a platform of zero for a shoe without a platform. The example yields 70 mm of rise. A demand may specify `minimumRiseMm`, `maximumRiseMm` or both. List other local article keys in `wear.alternatives` to test the same limit after a change of shoes. At least one listed article must meet the limit. Use the existing posture, clearance, effort, practice and environmental rules for other constraints. A bound object may also use `blockedCondition` with an established exposure or world law.
- Use `when.wearing` on a [reviewed image or media direction](adaptive-media.md) with a list of visible article keys. Include the wearer among the image subjects. A reviewed picture is withheld when the active combination no longer matches. Supply separately approved alternatives as needed.

Names, textures, preferences and meanings are edition data. The reader receives only the currently available wording. Studio can retain physical metadata that a viewpoint cannot yet know. Neither materials nor measurements establish another person's motive or permission.

## When the meaning of an article changes

Format 47 adds optional encounters, reminders and movement conditions. An edition using only the preceding rules still compiles in format 46 when no other feature requires a newer format.

Open **Edit scene → Wardrobe and movement** on a character route. If there is no physical profile yet, choose a source citation and define the initial posture, grip capacity and endurance. Select **Apply changes to one article**. Add the article or revise its existing key. Open **Decision and consequence** to connect it to an authored choice.

1. Select **Remember a witnessed encounter**. Choose the decision and quote the exact words in its outcome. Give the incident a key unique to the observer and history. Select the sense and, when needed, the other person. A named partner has to be present, recognised and in sight. A hearing encounter also requires that the article's sound reaches the viewpoint. Saving the choice preserves the cited words even in dynamic narration.
2. At a later appearance of the same article on that route, select **Recall it when the article reappears**. Choose the earlier incident from the suggestions or enter its key. Quote a present cue and supply the viewpoint's personal interpretation. For a conditional action, choose the decision that requires the recollection. Leave the choice blank for a reminder that affects observation only.
3. Optionally require a current attitude toward the person named in the original encounter. A change in that relationship can withhold the reminder and its action. This condition cannot grant anyone's permission.
4. Repeat for an incident which changes the association. For instance, an invitation and a later warning can share the same signal. When only the first encounter happened, the reminder can lead back to the invitation. After the second, the warning supersedes that interpretation. Someone who missed both still hears the signal.

Each article supports up to eight reminders per scene. Numa checks the most recent 4,096 turns for a matching article, viewpoint, branch, original decision and committed wording. An interrupted or skipped act supplies no evidence. The latest qualifying encounter replaces the older meaning. The current sense, outfit, custody and any additional conditions must also permit recall. A reader can follow a remembered decision back to the earlier choice in the journal. Only the conditional prose and decision labels belong to the reader.

In the draft, a `wear` condition on the earlier physical demand can look like this.

```json
{
  "key": "working-pair",
  "encounter": {
    "key": "landing-invitation",
    "sense": "hearing",
    "evidence": "Vera tapped the velins once for Asa.",
    "partnerId": "asa"
  }
}
```

In the later scene, place this entry in the article's `reminders` array. Use `"recall": "landing-invitation"` beside `"key": "working-pair"` on the later decision's `wear` rule. The current article must have its own audible cue.

```json
{
  "encounter": "landing-invitation",
  "cue": {
    "sense": "hearing",
    "evidence": "One heel tapped on the rail.",
    "text": "She remembered wanting Asa to come closer."
  },
  "relationship": { "subjectId": "asa", "aspect": "trust", "minimum": 0 }
}
```

## Footing and practice

Select **Adjust movement or effort** and quote the local physical constraint. A demand's `wear.movement` can add effort, require a free grip or require an existing practised ability under specified conditions. The simulation tests the actual worn article, material and environment. For example, the following condition requires a spare grip and two additional effort points in rain until the wearer learns the step. It does not erase fatigue already incurred. Set `requiresSkill` to true for a crossing that is impossible without the skill in those conditions.

```json
{
  "evidence": "On wet granite she needed one hand for the rope until she learnt the step.",
  "material": "braided quorin",
  "environment": "rain",
  "extraEffort": 2,
  "freeGrips": 1,
  "skill": "stride"
}
```

Omit the environment for a permanent constraint. The skill must be a local ability of the wearer with its own practice or learning rule. Keep a way to practise and an independent route onward. The material itself has no automatic effect.

Run `dotnet run --project tests/Numa.Checks -- --wearables` for independent Studio compilation and offline playtests. They cover changing relationships, another observer, custody, approved artwork, learned footing, skipped evidence, forked readings and journal replay.

## Reviewing material and appearance evidence

The private, edition-bound rehearsal file accepts `wardrobeNotes` even with an empty `proposals` array. Use the same book ID, edition and manuscript digest as the reviewed publication. **Book Review → Themes and relationships → Wardrobe evidence** shows the cited wording, sensory cues, context and measurement history. The register checks the active passage, consistent article identities and possible conflicts with compiled clothing rules. A cue must occur inside its own quotation. Keep the observation and its editorial reading separate.

```json
{
  "sceneId": "landing",
  "use": "heard",
  "article": {
    "key": "landing-contact",
    "name": "sole",
    "evidence": "The sole made a double knock on the slate."
  },
  "basis": "passage",
  "context": "The two contacts locate the sound on the landing. The wearer is still out of sight.",
  "signal": { "sense": "hearing", "cue": "double knock on the slate" },
  "unlinked": true
}
```

Choose `unlinked` and a unique key when an appearance cannot securely be linked to a particular article. The report counts those observations separately. Only reuse a stable key where identity is supported. A sound, photograph, memory, stored item or change of custody in this register does not create an object, change a reading or identify a person. The file is limited to 1 MiB and 2,048 observations. The same article may have several distinct citations in a scene.

## Gait, clearance and recognition in format 48

Under **Wardrobe and movement → Footing and practice**, select the existing decision, its required and final posture, the surface in the local quotation and the resulting gait. A later choice may require that gait on the same pair. A change of outfit or a move to another posture can end the gait. A maximum starting fatigue allows rest to make a later attempt possible. Use absolute heel and platform clearances for an opening where equal foot angles alone do not establish that both shoes fit. The `footing` field belongs to `wear.movement`.

```json
{
  "surface": "slate",
  "gait": "She shortened her stride.",
  "maximumHeelMm": 120,
  "maximumPlatformMm": 35,
  "maximumFatigue": 2
}
```

For **Sound and recognition**, enter a short `sound` cue and a matching `acoustics` rule on the worn article. Use the material and surface to choose a local recording. For an unfamiliar two-beat contact on slate, the rule might be as follows.

```json
{
  "surface": "slate",
  "signature": "double-beat",
  "effect": "heeltap",
  "throughDoor": true,
  "familiarAfter": 2
}
```

The surface must appear in the sound evidence. Playback follows the exact words on the visible page and checks the listener's current access. An explicit `throughDoor` permits this contact to carry past one closed door. It grants no view, ordinary speech or sound through walls, and interfering noise can mask the contact. Leave the audible words anonymous when the listener can only identify a rhythm.

For recognition, supply a hearing reminder and up to eight distinct earlier encounters with the same listener, article, wearer and signature. For someone else's footwear the listener must previously have identified the wearer as the encounter partner. Repeatedly choosing one demonstration counts once. The reader can hear a sound without yet having the personal interpretation or an action that relies on it.

Run `dotnet run --project tests/Numa.Checks -- --material-continuity` for the independent checks. Append a project directory and its matching deployment directory to audit the private register against the manuscript digest and edition passages. The checks leave the publication untouched.

## What changes when an article is gone

Format 49 adds optional variants to a personal reminder. These use the existing observation and physical histories. In **Wardrobe and movement**, select **Change a reminder with experience**. Choose the article and reminder, enter the new wording and cite the immediate cue. Give each variant a unique key. Choosing a decision also makes that decision require the active variant. Up to four author-defined feeling labels can coexist, for example attraction and apprehension. Only the viewpoint's approved wording appears during play. A label never establishes permission, advances a relationship or describes the reader.

| Situation | Evidence required |
|---|---|
| `present` | A witnessed encounter with this article and a current perception of it. |
| `missing` | A recorded change away from the viewpoint character’s outfit since that encounter. |
| `expected` | The same recorded absence plus a separate, current experience, such as a notice requiring another visit. |
| `returned` | A recorded intervening removal followed by wearing the article again. |

An unseen person or an inaudible step establishes no removal. While the outfit is off, the character may remember it, plan or change their mind. The article supplies no current sound, movement benefit or physical inspection. An independently established expectation takes precedence over ordinary absence. Wearing it again after a break takes precedence over ordinary presence.

An optional earlier encounter must predate the one supplying the reminder and concern this same article and observer. When both decisions were necessary, the saved journal can trace both. Set `withinMinutes` to limit the reaction in story time. An expired anticipation can give way to a simpler response to the absence.

The following entry belongs in the reminder's `associations` list. A decision using this interpretation supplies the reminder key in `wear.recall` and `wait-for-call` in `wear.associationKey`.

```json
{
  "key": "wait-for-call",
  "state": "expected",
  "feelings": ["longing", "fear"],
  "earlierEncounter": "first-invitation",
  "withinMinutes": 20,
  "cue": {
    "sense": "sight",
    "evidence": "The notice was still pinned to the board.",
    "when": { "key": "second-call", "state": "observed" },
    "text": "She wanted to go back and dreaded the walk."
  }
}
```

### Keeping a rhythm

For short-term physical adaptation, add `practice` under `wear.movement.footing`. Supply `after` (1–64 completed movements), `withinMinutes` (maximum gap), `extraEffort` (a reduced cost) and the exact local `evidence`. Two successful strides on the same surface in the same footwear can make the third easier. A change of outfit, interrupted gait or long pause ends that run. Existing fatigue stays with the character. Use a development track for lasting skill.

The `--wearables` check exercises the scene editor, publication rehearsal, two prior choices, a skipped signal, mixed feelings, clothing changes, anticipation and expiry, restored sound and the changing cost of movement.

## What brings a memory back

Format 51 lets a reminder connect an explicitly chosen earlier encounter to a different article. In **Wardrobe and movement**, give the new article its own key. Under **Memory and personal meaning**, select the encounter, choose the connection and cite what this observer can perceive now. Leave the connection blank for an ordinary repeat appearance.

| Connection | Required evidence |
|---|---|
| Same article | Both appearances use the same physical key and consistent material, class, dimensions and construction. |
| `material` | Both articles have the same supplied material name. An empty value cannot match. |
| `class` | The editor assigned both articles the same `category`. It can be a new term defined by this book. |
| `wearer` | The same wearer is visible now. For someone else, the observer must also have identified them as the original encounter partner. |
| `setting` | Both encounters have the same place ID, or both lack one and have the same location label. Use distinct IDs when a name could mean more than one place. |

Each connection has its own history. A new interpretation of a material can coexist with a memory of the place. Only encounters explicitly selected by the editor enter the material, class, wearer and setting histories. Each still needs a matching played outcome on the same viewpoint and history. Earlier editions retain the rule that a new encounter with a particular article supersedes its earlier reading.

For a drawing, photograph or reflection that supplies no access to the actual article, select **Shown only in an image** when adding it. Cite what is shown, then use a sight reminder or an `image` association. A picture has no wearer or inventory binding. It supplies no footwear, sound, touch, gait, clearance or proof that someone is currently dressed that way. A visual encounter can establish a later memory of the image.

### Test a tentative interpretation

1. Write a reminder in the viewpoint’s words that leaves room for uncertainty. Quote the present cue.
2. Select **Ground a sensation in this passage** for each further sense. Give it a name and a local quotation. Sight already uses the article evidence and hearing uses its sound. For touch, smell or another named sense, the current viewpoint must be the wearer. A condition such as rain can obscure a cue. Keep the conditional wording out of the opening passage.
3. Use **Change a reminder with experience** to add a more specific interpretation. List the senses the observer needs together, such as `touch, smell`. An earlier encounter can also be required. Choose a decision to make it depend on this version.
4. To offer a different choice while the original meaning still applies, save the reminder with that choice and select **Offer this choice only while the original reminder still applies**. Keep an independent way forward.

For example, the same braid can bring a signal to mind on a new pair of ankle wraps. When the character can both feel the knot and smell the resin, she remembers a warning that preceded the signal and checks the rope. In rain the scent disappears and she can ask what the signal meant. A reader who missed both signals can still examine the knot. The restored journal links each recalled decision to the actual earlier choices.

## Comparing private observations

In the linked source register, use `byClass: true` together with an article category to group replacements that share a specification. An `unlinked` observation remains independent. Distinguish photographed, recorded and imagined appearances using `pictured`, `recorded` and `imagined` in the note’s `use` field. Keep gameplay rules in the scene editor.

An optional `echo` on a later note links two editorial observations. Supply the original `earlierScene`, `earlierArticle` key, exact `earlierEvidence`, a `relation`, one proposed `reading` and a distinct `alternative`. Choose recognition, contrast, anticipation, reinterpretation or absence for a thematic comparison. Recurrence and transfer require one identified article. Book Studio checks both quotations and the order of the chapters before showing the comparison under **Wardrobe evidence**. These private proposals never give characters memories, change the book or place objects in inventory.

## What holds the viewpoint’s attention

Format 55 lets several familiar details compete for attention. A character might see the trim on a sleeve and hear a buckle tap at the same time. One detail brings back an invitation and the other a warning. A reader who missed both encounters can still see the trim and hear the sound. Neither personal association is available to them.

### Set up competing reminders

1. In **Wardrobe and movement**, prepare a cited encounter and a later reminder for each detail. These can be different articles connected by the same material. A material match alone gives the observer no memory.
2. Under **Competing details and looking away**, give the reminders the same attention group and choose how each affects this viewpoint. Use a different group for details that can be noticed together. Up to twelve reminders in a scene can belong to groups.
3. If an earlier experience changes what draws the character’s attention, use **Change a reminder with experience**. Choose a response for that association. Its earlier encounter, expiry, current senses and other evidence still have to match.
4. To let the reader choose, select **Choose what holds attention**, an existing local choice and the reminder’s encounter key. Cite exact words in the outcome. An optional association key limits the decision to one changed meaning. Keep another route available when the detail is inaccessible.

| Response | Behaviour |
|---|---|
| `drawn` | This association takes precedence over ordinary ones. |
| `ordinary` | It comes to mind when no stronger reminder competes. |
| `reluctant` | The character needs a deliberate decision to dwell on it. |

Two equally compelling reminders leave their interpretations unresolved. The order of the articles in the file gives neither priority. An explicit focus can resolve the competition. A decision to look away can leave a different reminder free to come to mind. The article, its sound, the character’s clothing and physical restrictions all stay in place.

### Decisions and consequences

| Decision | Availability and effect |
|---|---|
| `focus` | Concentrate on a perceivable, earned detail, including one the viewpoint would avoid. |
| `avoid` | Turn attention away from the named association. |
| `release` | End the active focus or avoidance and reconsider the current circumstances. |
| `focused` | Offer a choice only after the character deliberately focused on this reminder. |
| `avoided` | Offer a consequence of deliberately turning away. |
| `uncertain` | Offer a way to ask, check or delay while the leading associations are tied. |

Focus and avoidance last from one to 1,440 story minutes. The latest deliberate decision in a group replaces the previous one. The choice can carry across scenes while the observer, history, group, article and remembered encounter still match. If rain drowns out a sound, a decision to listen cannot restore it. A new encounter can change the meaning again. The journal links the consequential choice to the earlier encounter and any deliberate focus it required.

For edition data, a reminder can include `"attention": { "group": "landing", "pull": "ordinary" }`. An association can override that response with `"pull": "drawn"`. The following example belongs in a physical demand’s `wear` field.

```json
{
  "key": "trim",
  "recall": "first",
  "attention": {
    "kind": "focus",
    "minutes": 4,
    "evidence": "She followed a strand to its end."
  }
}
```

For a follow-up that requires this decision, use `"kind": "focused"`, omit `minutes` and cite the follow-up’s own outcome. The group and response describe the author’s interpretation of a particular character. They never assign a preference to the reader.
