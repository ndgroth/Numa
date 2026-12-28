# What draws another character’s attention

Format 55 lets a reviewed response depend on what the actor noticed between the opening exchange and a later decision. Two people can see the same object or hear the same sound and respond differently. The author supplies the significance for each person. The engine assigns no inherent emotional or sexual meaning to a word, material, garment or gesture.

## Authoring

In Book Studio, open **Character responses**, choose the directed relationship and enable an independent action after the exchange. Choose the later encounter and return scene. Open the panel asking what draws this person’s attention.

1. Write the private association and the reason the actor might look away. Only observable actions and the resulting personal choices belong in the reader’s prose.
2. Set a threshold from 1 to 6 and the number of story minutes a noticed detail stays influential. Enter up to eight details in scene order. Use actions after the initial response and before the independent action is due. Within the decision scene a cue must come from a local action completed before the deadline.
3. Give each detail a pull and an avoidance value from 0 to 3. Their sum determines whether it attracts attention. For simultaneous details the highest qualifying sum wins. Ties favour greater avoidance, then the earlier row. One action can have one detail per channel.
4. To change the effect of repetition, choose a row from an earlier scene. **Anticipation** increases the stronger impulse by one, favouring pull on a tie. **Familiarity** reduces both impulses by one, to a minimum of zero, and retires the earlier reaction it replaces. The earlier detail must have won attention and still be within its time limit when the new one arrives.
5. Optionally select someone the actor wants to conceal their attention from. Quote the passage naming that observer at the decision. A watcher who conceals their gaze can see the outcome without causing the actor to change course.
6. Fill in the visible actions for following and redirecting attention. Give each a distinct later personal choice. These paths support the ordinary cost, trust, reputation, tendency and recovery rules.

## Evidence and outcomes

| Channel | Required evidence |
|---|---|
| Sight | Quote a unique visible detail outside dialogue. The actor must be present, able to see the viewpoint and watching at the time. For a choice with a reviewed spoken exchange, use its separately cited visible action. |
| Ordinary sound | Quote a unique nonverbal sound outside dialogue. The sound must physically reach the actor. A glass screen can pass sight while blocking sound. |
| Complete words | Use the viewpoint’s full spoken line without quotation marks, up to 240 characters. The actor must be an authored listener or overhearer who actually received and understood the line. A fragment or an unfamiliar language conveys no such evidence. |

The latest qualifying detail remains influential until its time runs out. Repeating the same button cannot intensify it. If no qualifying detail remains, the ordinary decision applies. Stronger avoidance leaves restraint. Mixed pull and avoidance, or a recognised watcher named in the rule, favour redirecting attention. An unopposed pull favours following the detail. Restraint remains possible. Refusal, pressure limits, existing obligations, concealment, audience conditions, authority and actual resources still constrain the decision. A perception supplies no permission.

The edition contains the cited conditions and approved outcomes. The private explanations stay in Studio. The reading preserves sensory access at the original turn and uses existing complete hearing receipts for words. The decision uses up to 4,096 turns of this branch. A later choice needs firsthand observation of the actual response. Forking before an earlier cue removes its influence and subsequent costs.

## Verification

After a normal Debug build run `dotnet run --no-build --project tests/Numa.Checks -- --motive-development`. The independent portrait-studio fixture varies glass and opaque barriers, hearing without sight, partial speech, competing details, acquired anticipation, familiarity, time, open and concealed watching, refusal, cost, typed and menu input, reload and forks. Two characters in one encounter respond differently to the same bell.
