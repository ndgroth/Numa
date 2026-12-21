# Adaptive speech, sound and illustrations

The reader and Studio preview select their baseline media from the same saved words, viewpoint, scene and visible source segment. Format 11 adds an optional `media` object to a playable scene. In a Studio draft the same data belongs to `AdaptedScene.Media`.

## How to listen

Choose **Read aloud** for the current page. The narrator stays calm. A named speaker keeps the same casting key across lines and readings of the same book. An explicit speech tag can change the performance within a single paragraph. For example, “she whispered” and “she shouted” produce different levels and pacing. The reader never inserts stage directions into the spoken words.

The engine uses a saved line direction first, then the first matching prepared voice rule, then a nearby attribution, then the speaker's usual delivery. It ignores directions inside quotations and does not use a tag on the far side of a source decision. Local tag detection covers common English and French expressions. Use reviewed line directions for other wording or languages.

The available directions include `whisper`, `hesitate`, `shout`, `strain`, `interrupt`, `overlap` and `indirect` plus the original voice styles. A short pause, changes in pace, pitch or volume and a varying level during effortful speech depend on the playback engine. Preset-only providers use browser adjustments. Providers supporting direction receive a bounded instruction. A device may ignore pitch or rate controls. The overlap direction changes the delivery while keeping lines intelligible in sequence.

Choose **Reading sounds** to hear the current surroundings. The mixer preserves an ongoing layer when it moves, changes its distance or passes behind an obstacle. A sound supported by the passage can also receive a local position from an unambiguous English description such as “Footsteps echoed from the left to the right behind a stone wall.” Quoted, hypothetical and remembered sounds do not establish a location. Unspecified positions preserve the normal stereo mix.

The listener's available senses still apply. Without hearing, the soundscape is silent and other speakers' words use the accessible narrator. Without sight, the reader withholds the plate and portraits.

When a saved action changes what the viewpoint sees, the Web reader can request an illustration from the resolved passage. It uses a scene-specific portrait when available. Otherwise it frames the visible object or setting from the character’s perspective. The spinner appears while the prior illustration remains in place. The result belongs to that reading turn and can be reused when the reader replays the same outcome. Turning a display page keeps the existing illustration request.

Reading sounds start from the local mix. Extra layers are prepared separately, decoded, and blended into any compatible sounds already playing. The sound control shows progress while the extra audio prepares. Quiet scenes and unavailable senses apply to both stages.

## Preparing a scene in Studio

Set `media` alongside the existing `speech` and `passageSounds` fields of the scene. The following example describes a keeper named Iris. The opening begins with “The engine hummed.” The reviewed sound evidence is “engine hummed” at UTF-16 offset 4 with length 13.

```json
{
  "passageSounds": [{ "start": 4, "length": 13, "cue": "machine" }],
  "media": {
    "voices": [
      { "characterId": "iris", "delivery": "strain", "when": { "situations": { "effort": 2 } } },
      { "characterId": "iris", "delivery": "whisper", "when": { "facts": ["keep-quiet"] } }
    ],
    "sounds": [
      {
        "start": 4, "cue": "machine",
        "from": { "pan": 0.55, "metres": 8, "material": "glass" },
        "when": { "facts": ["window-closed"] }
      },
      {
        "start": 4, "cue": "machine",
        "from": { "pan": -0.8, "metres": 14, "material": "open" },
        "to": { "pan": 0.4, "metres": 2, "material": "open" }
      }
    ]
  }
}
```

Define the referenced facts and situations in the edition. Put specific rules first. All tests within `when` must hold. A voice rule with an optional `lineStart` applies only to the assigned speech span beginning there. Without it the rule can direct further dialogue by that speaker. A prepared `SpokenSpan` in a compiled scene with `media` can carry its own `delivery`.

Each spatial rule references a prepared cue by its start and identifier. Include the evidence for the position in the cue length. The first matching placement applies. Pan ranges from −1 on the listener's left to +1 on the right. Distance ranges from 0 to 10,000 metres. The optional destination creates movement. The available material presets are `open`, `cloth`, `glass`, `wood`, `stone` and `water`. These are artistic approximations. The filters reduce level and high frequencies, with stronger loss at greater distance. An authored position does not itself make a new sound audible.

## Reviewing visual states

1. Prepare and review each image against the character references, the passage, wardrobe, environment and physical conditions. Retain the approved file and record its SHA-256 with `Get-FileHash -Algorithm SHA256 -LiteralPath <file>`. The reviewer confirms the depicted identities. The software verifies their declared IDs and the exact reviewed bytes.
2. Put the approved files in the Studio project's `approved-art` folder. For a programmatic build, pass that folder as the optional `approvedArtDirectory` argument to `EditionCompiler.Write`. Only listed files are copied to the staged package. Use distinct file names with a PNG, JPEG or WebP extension, up to 24 MiB each.
3. Add an `images` array inside `media`. Replace each placeholder below with the corresponding 64 hexadecimal digits. The example uses a visible clothing fact, an edition-defined physical state and a weather change.

```json
[
  {
    "file": "coat.png", "sha256": "<approved scene hash>",
    "subjects": ["iris"], "when": { "facts": ["wearing-coat"] }
  },
  {
    "file": "coat-rain.png", "sha256": "<approved rain scene hash>",
    "subjects": ["iris"], "when": { "facts": ["wearing-coat"], "environment": "rain" }
  },
  {
    "file": "hood.png", "sha256": "<approved portrait hash>",
    "subjects": ["iris"], "portraitFor": "iris",
    "when": { "facts": ["wearing-coat"], "environment": "rain", "situations": { "effort": 2 } }
  }
]
```

4. Compile a new build. In **Book Review → Environments**, search for the filename, subject, delivery or cue to inspect the conditions and hashes. Preview the relevant choices, then reopen the journal and fork before a change to check both states.

A plate lists everyone depicted in `subjects`, or an empty list for an unoccupied setting. A portrait names exactly one local subject and sets `portraitFor` to that ID. A scene's alternative opening can use its zero-based `arrival` index. The engine considers relevant visible facts, observed numeric situation values and currently visible item conditions, for example `"items": { "map": "damp" }`. It rejects hidden fact references and incompatible identities. A distinct reviewed combination is needed when several of the declared visual states hold at once. Without one, the conflicting picture is withheld. The original picture remains available for an unchanged opening. A moved-object claim still suppresses an incompatible plate.

Use only a viewpoint's disclosed, visible evidence. Scenes with intervening source decisions cannot use fact, situation or item predicates for media, since those can be learned later in the section. The reader checks the image against the current reading or journal entry and rechecks the approved bytes before serving them. Neither a restored catalogue nor a cached preview can substitute an altered asset.

## Verification

The offline suite includes [media behavior](../tests/Numa.Checks/Media/Presentation/AdaptiveMediaChecks.cs), [asset serving and review](../tests/Numa.Checks/Media/Presentation/AdaptiveMediaChecks.Assets.cs) and [passage boundaries](../tests/Numa.Checks/Media/Presentation/PassageMediaChecks.cs). These checks use synthetic states and existing fixture bytes. The browser checks run with Playwright Chromium and Node.

```powershell
python tests/browser/read_aloud.py
python tests/browser/reading_sound.py
node tests/browser/reading_voices.mjs
```
