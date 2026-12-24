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

The first command scores an existing private `adaptation.json` offline. Its complete literary reading and character studies must validate against the manuscript. A compiled `book.json` contains only the observations that survived publication.

The second command uses an installed Ollama model on loopback. It reads the selected sections, discovers the cast, reviews literary links and runs character analysis. It loads no prior cast register or adaptation. Supply a key restricted to the same sections. The program opens the answer key only after analysis finishes. Its temporary checkpoints are removed on exit. Neither command publishes a book.

## Read the results

The report gives matched positive rows, missed positive rows, approved negative controls and other findings with no editor label. Unlabelled findings remain unscored. Review them separately before drawing conclusions about accuracy. The report lists up to 32 affected key rows by one-based position and omits quotations, names and study text.

A missing citation means the literary pass did not retain the exact labelled excerpt. An unidentified observer means the passage was found but the reading could not tie it to a unique person. A missing study entry means the citation and observer were available but no matching approved perspective emerged. When another finding on the same citation differs in observer, counterpart, category or topic, the report flags that difference. A reversed direction can count both as a missed positive and as a failed negative control. Keep the two denominators separate.
