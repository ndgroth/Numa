# Evidence for a changed timeline

After a decision prevents a later event, Numa checks each remaining source section for material that the same viewpoint could still encounter. The decision and its original point of consequence already have their own scenes. The plan covers every other section after the decision, including sections before that consequence. It can nominate at most one encounter per section.

## Reading a chapter plan

| Treatment | Required evidence | What it permits |
|---|---|---|
| Preserve | An unambiguous observation in the viewpoint's passage and the source, at a reachable site, with no known dependency on the prevented event | Consider keeping the reviewed words. No source actions, possessions or automatic effects are inherited. |
| Replace | An observed encounter at a reachable site on a verified chain of causes | Propose a different passage that reflects the changed history. The old outcome is reference evidence only. |
| Unknown | Evidence is missing, disputed, inaccessible or requires additional context | Record a reason for the editor. Omit the scene order, quotations, prose and travel from the writing input. |

An individual chapter can be unknown even when other parts of the book have strong evidence. For example, another character may witness a change while the reader is elsewhere. The planner makes no assumption that the observer told the reader.

## Which changes propagate

The planner follows exact citations from a reviewed cause to a later reviewed consequence. The cited actor must match the viewpoint when an encounter is selected. An inference, belief, rejected interpretation or shared word cannot establish an event. If two causes can explain the same later event, automatic invalidation stops at that point. A related disclosure can warrant caution without proving that the event is impossible.

Each replacement records a direct predecessor for editorial review. Following those references reconstructs a long chain without duplicating all prior evidence in every chapter. The graph is limited to the edition's retained developments, currently up to 64. Chapter planning visits each reachable citation once per traversal.

Version 1 and 2 history plans keep their original twelve-reference scope for pending events. A version 3 reconstruction uses the full verified chain. A saved treatment alone cannot cancel a timer. The compiler checks the cause again and requires one matching ordinary event at the same actor, site and cited moment. Unrelated or ambiguous timers and recurring duties keep their own rules.

## Location and time

Before the original consequence the viewpoint stays at the established site. After it, a move needs a source-backed, unguarded route from the immediately preceding retained encounter. The action must lead directly to the new site without requiring a private fact, item, transaction or environmental condition. Travel uses the route's stated minutes. No distance or place name implies a speed or permission.

If a proposed visit is omitted, the next batch cannot silently assume arrival there. The compiler checks each move against the last accepted site. A previously changed passage cannot authorize a new journey by itself.

## Limits and verification

A complete plan is a record of what was checked. Actual scenes require approved writing and independent review. The reconstruction considers up to 384 supported encounters in groups of six. Older short alternatives remain playable.

Run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --simulation` after building. The independent 105-section test covers a distant consequence beyond the short history limit, competing causes, withdrawn evidence, private observers, unavailable travel, a direct six-minute journey and cancellation.

See [Alternative histories](alternative-histories.md) and [Comparing histories in Studio](compare-histories.md).
