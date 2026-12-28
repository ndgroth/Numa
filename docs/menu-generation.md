# How Numa chooses the suggestions

The story engine first checks the current scene, location, visits and held facts against the book’s actions and shared rules. This yields the set of actions a reader can take. With no actions the reading has ended. A single legal continuation appears immediately. Custom input can address any legal action, including one omitted from the short menu.

## When a model can be used

Starting a book, choosing a character, paging and following navigation links use the edition and local rules. In the credit-based reader, prepared options also stay local unless the reader enables **Fully dynamic**. In that mode an eligible choice can trigger live narration of its immediate outcome. Menu selection remains local. A change to the story, such as taking an item or altering the weather, continues to affect later choices.

A custom submission can trigger interpretation, composition or a reviewed side scene if the relevant provider is enabled. In **Authored**, the reader reviews and confirms **Live AI for this prompt** each time. **Hybrid** and **Fully dynamic** use the [limits approved for the reading](writing-quality.md). Stored side-scene choices also work locally. An explicit request for a new chapter on an independent branch asks for new writing. Optional media services have their own settings.

Studio and the credit-based reader rank the eligible pool locally. In an unmetered reader configured for model-assisted selection, a current custom prompt can also request a ranking of two to four legal choices for the same viewpoint. A change of viewpoint opens the new character’s passage and menu locally. The previous character’s request cannot authorize sharing the new character’s circumstances. The selection model receives the immediate passage, story time, visible possessions and knowledge, established observations, visited places, last resolved action and eligible labels. Its response is an ordered list of IDs. The server uses the edition's labels. Prepared manuscript voices, source markers, reader controls and Faithful mode retain local menus.

The server checks each ID against the current legal set. If any ID is unknown or repeated, the count is outside the permitted range, or the menu omits every available route to another scene, the server uses the local suggestions. Local selection favours a route onward, choices made possible by earlier actions, and opportunities the reader has yet to take. Applying a choice also rechecks eligibility in the engine.

## Custom actions and prose

The engine resolves an eligible action, its effects and any due events first. It selects the next opening, adjusts location claims for moved objects and evaluates visible reactions before requesting prose. Manuscript passages and fixed dialogue keep their wording. For a live turn, the writer receives the resolved action, the approved outcome and the acting character’s visible context. Only the immediate consequence is open to composition.

Core checks proposed words against local physical conditions, changed location claims and disclosure restrictions. A separate reasoning request compares the actual draft and speaker assignments with the same evidence. It must explicitly approve the outcome, continuity and disclosure. A failed check or unavailable review uses the edition’s wording. For dialogue, the engine records the reader’s line first and adds the response and listener memories only after review.

The shared checks distinguish invalid text, conflicting conditions, outdated placements, changes of custody and disclosures. The edition supplies observable descriptions of each state and the phrasing of physical actions. At a source stop, the provider receives the passage through the current marker and the choices available there. Internal event IDs stay out of conversation topics. A repair request identifies the type of conflict and omits the private evidence behind it.

An unforeseen request can lead to a generated side scene. After local checks, a separate reasoning call reviews the opening and each proposed outcome against the current viewpoint. The reader sees only approved choices. A rejected scene can be rewritten once within the two-draft limit. If the review is unavailable or malformed, the proposed scene is discarded. Selecting a side choice can create a memory. Changes to the main plot, possessions or the condition of an object require an engine action.

In the journal, **Export this reading** labels each turn. *Edition* means the words came from the published package, which can include AI writing prepared during import. A mixed turn combines a live consequence with the edition’s next scene. *AI side scene* also covers a follow-up that the model wrote when it prepared the choices.

## Waiting for a passage

A scene request that lasts more than about 140 milliseconds shows a spinner and a live status message. It clears when the operation completes, including when a clarification or error returns. Turning a page within an already loaded passage is local and leaves the story state unchanged.

## Saving and retrying a decision

The bookshelf saves the exact suggestions with each turn of that reading. Reopening the reading or forking at a saved turn restores that menu. A new playthrough uses the same prepared edition and evaluates the current state locally. Earlier saves that lack a menu also use the local rules. Studio keeps its current preview in a separate session.

The reader gives each displayed decision a submission ID. PostgreSQL saves the receipt, resolved state, pending events, exact text, speaker spans, image reference and menu in a single revision-checked write. Identical in-flight requests share the same operation on a server. A retry of the latest committed submission reuses that save. A changed request or another tab’s stale revision still needs a fresh view.

The journal and sound director use the saved words. Sound follows the visible page and current viewpoint. When the resolved opening differs from the original illustration’s scene, the reader and Studio omit that scene plate and retain the available speaker portraits.

## Provider settings

Set `Numa:Ai:Enabled` to `true` in server configuration and supply a server-side `OPENROUTER_API_KEY` or `Numa:Ai:ApiKey`. The latter takes precedence. Model names and reasoning levels come from the [task settings in PostgreSQL](../README.md#openrouter).

Each menu request allows up to 1,200 output tokens. The provider timeout defaults to 45 seconds per call and can be set with `Numa:Ai:TimeoutSeconds`. Disabled AI, missing credentials, a timeout or an unusable reply leave the deterministic suggestions available.
