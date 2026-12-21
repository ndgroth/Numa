# Studying one detail

Open **Explore → Wait and plan** in a playable character scene. Choose **Insert study prompt**, or type a request such as `Study: forward window` in the action field. Studio accepts the same command. Use a short name from the current passage or a visible edition entry. The prompt does not act on the target.

1. The reader checks the active viewpoint, senses, location, disclosure conditions and current object placement. An inspection with its own prerequisites must be performed separately.
2. A matching public edition description or current observation is returned directly. Private source notes, proposed entries and future passages are excluded.
3. Otherwise the reader finds the exact passage excerpt containing the target. Without generation, or in Faithful mode, this is the result. In a credit-based reader the inserted prompt leaves Live AI off. Explicitly enabling it allows the model to propose a local interpretation and a separate review to check it. Studio uses its configured provider on this explicit request.
4. An approved explanation appears under **Possible interpretation**. Rejected or incomplete drafts leave only the original excerpt. An interpretation cannot establish a fact, reveal a hidden object, move an item or grant a skill.

Studying a detail records a journal turn without advancing the clock. The reading remembers the evidence and any approved explanation. An identical request under matching circumstances reuses the saved result, even offline. Changes in the observer, edition, visible evidence, environment, clock, capabilities, custody or other relevant conditions can require fresh review. An earlier fork excludes later studies. A free excerpt remains eligible for a later explicit live study.

The command is available in character passages outside side scenes and marked source interventions. This keeps investigation separate from decisions that change the story or release more of a source passage.

## Optional import setting

Set `Numa:Studio:DeferStudyDetails` to `true` in the Studio host configuration to ask for a leaner description pass on fresh imports. The equivalent environment variable is `Numa__Studio__DeferStudyDetails`. The default is off.

The setting asks the world planner to omit purely decorative enrichment and leave optional investigations to readers. The planner and independent reviewer still handle continuity, actor capabilities, access, possessions, evidence and world rules. Existing approved checkpoints remain reusable. The actual change in generation cost depends on the manuscript and provider.

[Study checks](../tests/Numa.Checks/Application/Reading/ProgressiveStudyChecks.cs) cover the reader and Studio, rejected targets, observation-only fallback, review, isolation between viewpoints, receipt replay, state changes, cache reuse and forks. [World preparation checks](../tests/Numa.Checks/Application/Narration/WorldPreparationChecks.cs) compare the two preparation modes using controlled responses.
