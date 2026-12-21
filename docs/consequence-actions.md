# How earlier choices affect the next scene

In Guided or Free mode the reader can act on an earlier inspection, the current weather or a loose possession. The engine considers these alongside the edition’s own actions. When the four suggestions leave out a follow-up, select **Follow-up actions** beside the reader’s choices. Use **Back to choices** to restore the original menu. In Studio, open **Plans and time → Show follow-up actions**. Opening the list costs no turn and makes no provider request. Selecting a response goes through normal eligibility checks again.

## What changes

| Earlier event | Possible next step | Result |
| --- | --- | --- |
| The viewpoint inspected an established, public detail in a different scene | Prepare to describe the detail | A minute passes and that character records the earlier observation. Sharing it takes another decision. |
| A compatible speaker is present | Tell the speaker about an observation | A listener needs to be present, hear and understand the language to receive the account. The report retains its source. |
| Rain or wind can be heard, or fog or snow can be seen outdoors | Listen or watch for a lull | Up to five minutes pass. An earlier obligation or interruption can shorten the wait. The weather remains in effect and the character remembers what happened. |
| A loose item is held outdoors in rain, a storm or snow | Stow the item | The same item moves to an available container after storage and capacity checks. This action cannot repair existing damage. |

The engine checks for an earlier public inspection in the last 128 turns. It requires the same viewpoint, an actual inspection with the expected passage, the retained knowledge and a chapter where disclosure is allowed. A shared location or another character's discovery does not supply that evidence. It offers one eligible detail at a time. An inspection only enters a conversation after the player prepares and shares it. Literal [passage studies](offline-observations.md) remain separate from this path.

The weather options require a current environment change. The engine uses the viewpoint's senses and the established sound track. Visual monitoring and exposed storage also require an outdoor location cue. A label that gives no clue about the location can prevent those options. A character can check a condition once per visit and episode. Resetting the environment removes those options. The original book and other branches are unchanged.

Faithful reading, source markers, narrator-only passages, side scenes and endings keep their own controls. A menu already saved in a journal stays as it was. There is no save or edition format change for these responses.

## Regression checks

Run these commands from the Numa directory after an x64 Release build. The focused run uses synthetic scenes. The second command is optional and needs the locally retained comparison archive and the same book digests. Choose an unused filename for each result.

```powershell
dotnet run --no-build -c Release --project tests/Numa.Checks -- --follow-ups
dotnet run --no-build -c Release --project tests/Numa.Checks -- --compare-snapshots ../NumaData/local/playtests/2026-12-14/weaknesses/baseline/frozen.jsonl.gz ../NumaData/local/playtests/2026-12-14/weaknesses/recheck.json
```

[Matched replay](../tests/Numa.Checks/Playtests/Scenarios/MatchedReplay.cs) tests the same saved states on both sides. It checks earlier direct outcomes, submits every confirmation option, opens the follow-up list on historical menus and exercises every added action from the original visit. It also checks the parent after each case. The input archive contains private test journals and must stay local. The output contains aggregate results and case identifiers.

Compare changes in the full eligible set separately from what was suggested on a particular screen. The report also computes the difference after excluding new weather actions. Fresh playtests can choose different routes, so their aligned checkpoint counts can change. Neither test establishes that a narrative has enough distinct endings or that readers prefer one outcome.

See [intent checks](../tests/Numa.Checks/Application/Intent/BroaderIntentChecks.cs), [observation checks](../tests/Numa.Checks/BookProcessing/Analysis/GroundedObservationChecks.cs), [consequence checks](../tests/Numa.Checks/Core/Actions/ConsequenceActionChecks.cs) and [reader persistence](../tests/Numa.Checks/Application/Reading/EnvironmentContinuityChecks.cs).
