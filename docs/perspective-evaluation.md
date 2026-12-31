# Comparing a character study with an editor’s reading

The comparison measures which observations passed the character study’s independent review. It ends before compilation, scene rewriting and play. Use the [import report](import-quality.md#character-perspectives) to check which approved observations reached playable scenes.

## Prepare a private answer key

Choose the passages and label them before looking at the model output. Record one directly supported perspective per row. Add negative controls for tempting mistakes such as crediting a bystander with hearing a private conversation. A statement that someone told a story supports a claim about the speaker. Evidence about what another person heard or believed needs its own row.

Keep the manuscript, answer key and private Studio adaptation outside the application tree. Supply the original Markdown, Word or PDF file. The hash covers every byte, including whitespace, even when evaluating selected chapters. In PowerShell, use `(Get-FileHash -LiteralPath $manuscript -Algorithm SHA256).Hash`. Replace the placeholder in this example with that value.

```json
{
  "version": 1,
  "sourceHash": "<64 hexadecimal digits>",
  "expectations": [
    {
      "chapter": 1,
      "quote": "Nela told Ivo about the copper key while Kai watched.",
      "observer": "Nela",
      "kind": "tells",
      "topic": "copper key",
      "toward": "Ivo",
      "supported": true
    },
    {
      "chapter": 1,
      "quote": "Nela told Ivo about the copper key while Kai watched.",
      "observer": "Nela",
      "kind": "tells",
      "topic": "copper key",
      "toward": "Kai",
      "supported": false
    }
  ]
}
```

- A version 1 key can contain 1–512 distinct rows and occupy up to 256 KiB. Duplicate rows and contradictory labels for the same claim are invalid.
- Use the imported chapter number and an exact, case-sensitive quotation of 8–240 characters from one paragraph. When it occurs in several paragraphs in that chapter, include `paragraphId` to identify one. The quotation must occur only once in the chosen paragraph.
- Copy `topic` exactly from complete words in the quotation, 3–80 characters. The scorer compares both the quotation and the topic literally. Different excerpts of the same exchange can therefore count as a missed citation.
- Use the character’s name or a unique cast alias. Names follow Studio’s matching rules. If the import missed someone whose name occurs in the selected chapter, that expectation still counts. Ambiguous names need a unique alternative.
- Omit `toward` for `knows`, `believes`, `suspects`, `intends` and `retracts`. For `pretends`, `withholds`, `tells` and `estimates`, name the other person. For `heard`, name the speaker. Both names must identify different people.
- Use `supported: true` for observations the editor expects the analysis to recover. Use `supported: false` for specific claims the editor has checked and ruled out. Leave other possibilities unlabelled.

## Run a comparison

After building the solution, run either command from the repository root with paths to your private files.

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --perspective-review $manuscript $adaptation $answerKey
dotnet $checks --perspective-review-local $manuscript '1,5-7' $installedModel $answerKey
```

The first command scores either a saved Studio draft or the compiler’s private `authoring/adaptation.json` offline. For a compiled adaptation, the version 1 envelope must match the manuscript hash before the nested draft can be scored. The literary reading and character studies must validate against the same manuscript. Only findings cleared for use after review count toward the result. A compiled `book.json` contains only the observations that survived publication.

The second command uses a model registered with the [local llama.cpp router](model-manager.md). It reads the selected sections, discovers the cast, reviews literary links and runs character analysis. It loads no prior cast register or adaptation. Supply a key restricted to the same sections. The program opens the answer key only after analysis finishes. Its temporary checkpoints are removed on exit. Neither command publishes a book.

## Read the results

The report gives matched positive rows, missed positive rows, approved negative controls and other findings with no editor label. Unlabelled findings remain unscored. Review them separately before drawing conclusions about accuracy. The report lists up to 32 affected key rows by one-based position and omits quotations, names and study text.

A missing citation means the literary pass did not retain the exact labelled excerpt. An unidentified observer means the passage was found but the reading could not tie it to a unique person. A missing study entry means the citation and observer were available but no matching approved perspective emerged. When another finding on the same citation differs in observer, counterpart, category or topic, the report flags that difference. A reversed direction can count both as a missed positive and as a failed negative control. Keep the two denominators separate.

## Test causal review separately

These local checks supply four initial interpretations with known outcomes. The installed model searches for opposing evidence, judges the original interpretation and independently reconstructs the causal evidence. Each run has two mistaken claims of knowledge and two interpretations that should remain valid for the original moment. The original holdout set includes the stopped-clock regression. The third set checks access, identity, belief and intention.

```powershell
dotnet $checks --character-challenge-local $installedModel
dotnet $checks --character-challenge-local $installedModel --holdout
dotnet $checks --character-challenge-local $installedModel --causal
```

An unverified decision counts as incomplete. Suppression alone does not count as a successful correction. Check the individual outcomes and the supporting conditions as well as the totals. A small test with supplied interpretations cannot establish the quality of whole-book extraction. The score measures the final disposition, so also check whether the selected phrases support the interpretation.

## Test independent plans

Use the local model registered for literary analysis. Each check creates a temporary story, and none publishes to the library.

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --agency-goals
dotnet $checks --agency-goals-local qwen35-9b
dotnet $checks --agency-goals-local qwen35-9b --discover
```

The first check exercises the clock, competing plans, delegation, refusal, evidence loss, interrupted review, publication to a test folder and reload. The second gives the model a prepared scene with a sourced purpose and another with a greeting alone. Check which goal survives both readings and whether the correct person, contact, topic and visible clue were matched.

The discovery check starts with two sections of text. It runs the cast scan, constructs roles, identifies the speakers, reviews the initiative, compiles the resulting test book and advances the story clock. Look for an unanswered inquiry followed by a recorded inspection. This isolates the path from text to play. It omits unrelated production work such as artwork and narration.

## Test reports and alliances

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --social-world
dotnet $checks --social-world-local qwen35-9b
dotnet $checks --social-world-local qwen35-9b --discover
```

The first command tests delivery, interpretation, corrections, allegiance, competing loyalties, return visits, save recovery and publication to a temporary test folder. The local model check supplies participants and a previously verified information need. It asks two readers to distinguish a direct promise, a chain, mutually exclusive beneficiaries and an unrelated conversation. Check the names and direction as well as the category.

The discovery check starts with two sections of ferry dialogue and narration. It includes the cast scan, recognition of three speaking roles, an independent goal and a proposed recipient. It builds and plays the temporary edition, then counts actual deliveries. It skips unrelated production work. These are small tests of particular interactions.

## Test changes in outlook

The local checks use a registered local chat model. Run them after building the solution.

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --outlook
dotnet $checks --outlook-local qwen35-9b
dotnet $checks --outlook-local qwen35-9b --discover
```

The first command checks source binding, publication, dialogue, the notebook and reopening a saved reading. The second runs two separate readings of attributed quotations from three independent stories. It tests confidence, fear, allegiance, personal limits, risk and assertiveness. A changed sail and two coerced actions serve as controls. The answer key stays local to the scorer. The two calls can use the same model.

The final command starts from the boat story’s five sections and runs the cast scan and character analysis before checking outlook. It tests whether the importer discovers the changes without supplied attributions. For credit, an observation must match the subject, section, actor, counterpart, dimension and direction. Review misses and extra conclusions separately. These small stories cannot establish accuracy for an entire novel.

## Test social influence separately

After building the solution, run these checks with a registered local chat model. Substitute its alias if it differs from the example.

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --influence-local qwen35-9b
dotnet $checks --influence-local qwen35-9b --holdout
```

Both stories supply attributed passages and an initial act of deception with a known speaker, listener, topic and cue. The model extracts the intended belief and proposes later events. A separate call to the same model checks the intention and classifies the proposed events without seeing the proposed answers or selected phrases. The answer key stays local to the scorer. These checks isolate interpretation after attribution. They do not measure how often a full import discovers the original deception or identifies the right people.

The ferry story has seven expected events, including a change of mind and a third person’s gain. The archive story has five expected events and two negative controls. Silence leaves the listener’s judgment open, and walking past the archive gives a bystander no demonstrated benefit. Compare the intended belief separately from the step count. A step must match the chapter, observer, category and value. Inspect unexpected results and incomplete attempts alongside misses. A claim on either negative control counts against that control even when all expected events are present.

To include the first reading, run either story with `--discover`.

```powershell
dotnet $checks --influence-local qwen35-9b --discover
dotnet $checks --influence-local qwen35-9b --discover --holdout
```

Discovery starts with the story’s paragraphs and section breaks. It runs cast identification, close reading, comparison and character review before looking for an influence episode. The scorer matches the opening by section, speaker and listener. If no single attempt matches, it credits no subsequent events. Inspect the printed quotations and observers to see where evidence went missing. This exercise ends with the private study, before role writing or publication.

To isolate the focused reread, substitute `--attributed` for `--discover`. This diagnostic supplies the attributed passages, simulates a missing general character answer and asks the local model to find the opening claim and its consequences. It tests recovery when the broad analysis fails. It cannot establish how reliably the first scan attributes the passages or what a full import will approve.

Run `dotnet $checks --influence-local qwen35-9b --delayed` to test interpretation across 96 sections with the opening and twelve attributed passages supplied. The guild story has eight expected consequences and three controls. Two people receive something, but only one gains because the listener acted on a mistaken belief. A mandatory countersignature tests whether ordinary duties are mistaken for lost trust. This story tests interpretation over time. The separate `--literary-import` check tests selection among 124 sections with deliberately crowded evidence, an approved chain of references, a rejected link and later reversals.
