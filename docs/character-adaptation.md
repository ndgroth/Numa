# How a character adapts to a routine

Format 56 lets a person other than the viewpoint develop a practised way of doing something and a strategy for coping with strain. Both can develop together. An actor can learn the procedure well, remain wary of it and still refuse the next encounter.

## Authoring in Book Studio

Open the directed relationship in **Character responses**, choose the initial response and enable the independent action at a later encounter. Open **What changes through repetition?**

1. Name one routine. Explain its significance to this person and why they might use the coping strategy. These interpretations stay in Studio. The edition carries the reviewed evidence and the visible consequences.
2. Set the number of distinct encounters required for familiarity, from 2 to 8. Set the separate threshold for unresolved strain, from 1 to 8. Leave recovery minutes blank for strain that persists until a particular event provides relief.
3. Select up to eight cited actions in story order. Use actions after the initial exchange and leave the actor’s own decision scene separate. Provide enough earlier encounters for each threshold. Later observations can affect the actor’s subsequent replies.
4. Choose the channel and quote the exact detail from each action outcome. For sight or ordinary sound, use a unique phrase outside dialogue. For words use the viewpoint’s full spoken line without quotation marks, with the actor listed as a listener. The [attention rules](character-attention.md) check what this actor could actually perceive.
5. Give the practised method and the coping strategy distinct visible actions and distinct personal choices on the later return. Record any costs or other consequences explicitly. Select **Carrying out the coping strategy provides one point of relief** only when the story supports that effect. It reserves one of the eight encounters.

| Authored experience | Practice | Unresolved strain |
|---|---|---|
| Routine | Gains one | Unchanged |
| Strain | Gains one | Gains one |
| Relief | Retained | Drops by one, down to zero |
| Break | Resets | Retained |

Each scene contributes at most one witnessed experience. Alternative choices can therefore give the same encounter different consequences. Skipped decisions, blocked sightlines and fragments of speech cannot supply a missing observation. An optional interval of story minutes removes one point of strain at a time. Practice persists through this recovery.

## How the decision changes

When familiarity reaches its threshold, the actor may substitute the practised method for the ordinary pursuit. Its appeal cannot exceed the original intention merely because the actor has become accustomed to it. Repetition adds no preference, agreement, trust or self-identification.

When strain reaches its threshold, the protective response takes priority over familiarity. The actor can use the authored coping strategy or step back. An active refusal, pressure limit, missing authority, incompatible need for concealment or unaffordable cost can keep the strategy unavailable. A failed or unchosen strategy provides no relief. The existing [audience](audience-behaviour.md) and [concealment](concealed-motives.md) checks still apply.

Unresolved sensitivity can make the actor more cautious in their next exchange on this subject. A witnessed repair or recovery can change a future answer. The earlier action, its expense and the viewpoint’s recollection remain in the journal. An interpretation of the actor’s inner life is never presented as something the viewpoint discovered.

## Example and verification

In the independent portrait-studio fixture the photographer learns to set two shutters in one motion. Two stressful encounters can instead prompt the photographer to pay for a fresh plate and reset the timer. A later correction changes the next answer while preserving the original expense and the reader’s option to record it. A fork before those encounters retains the earlier practice and removes the later cost.

The projection uses the same adaptation history as the personal path, bounded to 4,096 saved turns and scoped to the approved response, actor, counterpart and route. The initial exchange must still be valid. Changes to the cited actions or their sensory conditions require review. Format 56 allows up to ten competing alternatives for reviewed relationship initiatives. Other event plans keep their previous limit.

After a normal Debug build run `dotnet run --no-build --project tests/Numa.Checks -- --motive-development`. The checks cover mixed histories, interrupted routines, actual access, timed and witnessed recovery, refusal, unaffordable coping, identity changes, menu and typed choices, journal reload and forks.
