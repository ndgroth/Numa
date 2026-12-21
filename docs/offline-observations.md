# Inspecting the visible passage offline

A reader can request an inspection such as “Examine the copper dial” or “Examiner la perle blanche”. The reader and Studio first check the current decision and any authored command. A prepared inspection keeps its own conditions.

In a source section, [the observation resolver](../src/Numa.Core/World/Observation/SceneObservation.Source.cs) receives the exact text visible through the server-selected decision. It may return a literal passage citation. A citation occupies one journal entry. It consumes no story time, records no action by a fictional character, changes no custody or tracked condition, and leaves the current source choice available. A repeated citation reuses its evidence. Reading on or taking the prepared decision still applies the corresponding source updates.

The resolver looks for a stated, affirmative description of the requested subject. The observable part of a statement can stand on its own before an uncertain relative clause. For example, “Mira’s string of shells remains on the low wall, which might fall before dusk” supports a citation about the shells up to the comma. It does not establish that the wall fell.

A related word form or visible action can prompt a question. If one striped pennant flutters, a request to examine a fluttering flag can offer **Study striped pennant**. The reader chooses whether to accept. A separate flag or two fluttering objects prevent that inference. These suggested names use English grammar. Existing English and French inspection controls remain available.

A reported or imagined object, a hidden guide entry, a private thought and an unobserved future passage cannot supply a new observation. An incomplete quotation at a source decision is excluded. Marker-scoped inspections do not open a character's inventory or infer information from the entire chapter. Missing details, compound actions and unsupported methods can still be declined.

A question about the owner or a particular marking can leave the object itself unambiguous. For an eligible character, the reader can offer a supported inspection for confirmation. A prepared alias must refer to the full visible subject and only the public label is shown. No ownership or requested marking is inferred.

[Grounded observation checks](../tests/Numa.Checks/BookProcessing/Analysis/GroundedObservationChecks.cs) exercise a two-marker bilingual source, reload, repeat inspection, the retained first decision, a later segment, final progression and the original fork. They also check uncertain descriptions, quote boundaries, conflicting targets and a confirmed alternative. [Observation quality checks](../tests/Numa.Checks/Application/Intent/ObservationQualityChecks.cs) cover character-specific restrictions and reader replay.
