# Register a Foley ZIP

Put each ZIP in the external Numa data root. A source checkout defaults to the sibling `NumaData` folder. On an installed Windows workstation the default is `%LOCALAPPDATA%\Numa`. A configured `Numa__Data__Path` takes precedence. The importer reads the archive in place. Keep the original ZIP and its licence documents.

Run the commands below from the repository root or installed application folder. The installed importer reads definitions from `SoundData` and uses `local/foley-cache` under the external data root. In a source checkout, it reads `src/Numa.Foley/Data` and keeps the cache in the repository's ignored `local/foley-cache` folder.

## Local recordings

Create `SoundLibrary/foley-packs.v1.json` in the data root. Use UTF-8. Add an entry to `packs` for each library. A library may include several independently readable ZIPs. Replace the example archive name, SHA-256 digest and recording count with the actual values. Count WAV, FLAC, MP3 and OGG files, including those in subfolders. Ignore macOS resource forks. The `archive` field accepts a relative path under the data root, using forward slashes. You can also register a single audio file here. Set `recordings` to 1, use the audio file digest and use its filename as the member name.

~~~json
{
  "version": 1,
  "packs": [
    {
      "pack": "Railway",
      "licence": "Private recordings",
      "access": "local",
      "archives": [
        {
          "archive": "Railway.zip",
          "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
          "recordings": 1,
          "members": {
            "Steam/arrival.wav": {
              "title": "Steam locomotive arriving",
              "keywords": "station platform engine",
              "catId": "TRNSteam"
            }
          }
        }
      ]
    }
  ]
}
~~~

To check a ZIP in PowerShell, run these commands from the data root.

~~~powershell
(Get-FileHash -LiteralPath .\Railway.zip -Algorithm SHA256).Hash.ToLowerInvariant()
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path .\Railway.zip).Path)
try {
    $files = @($zip.Entries | Where-Object FullName -Match '\.(wav|flac|mp3)$')
    $files.Count
    $files.FullName
} finally {
    $zip.Dispose()
}
~~~

Use the exact case of each ZIP entry and forward slashes inside ZIP names. Archive filenames and digests must each be unique. External registrations always stay local, including when a licence label says CC0. The optional pack field `naming` accepts `plain` (default), `ucs` for CatID-prefixed names with creator suffixes, or `numbered` for numbered folders and filenames ending in sample-rate metadata. A source list with entries such as `s01: Creator — Original library` can be linked to filenames ending in `_s01.wav` using the archive fields `creditsFile` and `creditsSha256`. Both values refer to the document inside the ZIP.

From the repository root, run `python scripts/Import-Foley.py` to validate, convert and index registered archives. Restart Book Studio after a successful import. For setup and playback limits, see [local sound packs](foley-packs.md).

You can import a private library on its own. Both commands report uninstalled optional defaults and skip those releases. A newly registered external ZIP must exist for its first import. When a previously verified ZIP is offline, the importer validates its conversion ledger and MP3s before reusing them. If a clip would disappear, the importer keeps the previous catalogue and reports the affected archive.

## Annotate a single clip or detected event

The optional `members` map above applies to the complete recording and its detected events. To change one clip, add a top-level `clips` map alongside `packs`. Copy the recording's `id` from `local/foley-cache/catalogue.json` in the repository. This also works for an existing pack without listing it again.

~~~json
{
  "version": 1,
  "clips": {
    "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef": {
      "keywords": "arrival signal platform whistle",
      "catId": "TRNHorn"
    }
  }
}
~~~

Set any combination of `title`, `keywords` (up to 200 characters) and `catId`. Each specified field takes precedence over the same member field. An explicit valid CatID marks the classification as manual. Licensing and approval are separate. After editing annotations, run `python scripts/Import-Foley.py --reindex`. The conversion records and playback copies stay unchanged. Restart Studio to reload the index.

For source matching, an editor can include a tag such as `source:viola bowed` in `keywords`. Use lowercase letters, digits and hyphens for the source identifier. The importer keeps the tag intact while treating ordinary filenames and embedded recording metadata as plain search words.

## Extend UCS classification

The bundled mapping is `src/Numa.Foley/Data/ucs-rules.json`. To add phrases locally, create `SoundLibrary/ucs-rules.v1.json` under the external data root. Use a valid CatID from `scripts/ucs-v8.2.1.csv`.

~~~json
{
  "version": 1,
  "ucsVersion": "8.2.1",
  "folders": [
    {
      "match": ["station platforms"],
      "rules": [
        {"catId": "TRNHorn", "keywords": ["whistle", "horn*"]},
        {"catId": "AMBTran", "keywords": []}
      ]
    }
  ],
  "general": [{"catId": "TRNSteam", "keywords": ["steam locomotive"]}]
}
~~~

Phrases use lowercase English letters and spaces. A trailing asterisk matches the rest of the word. Only the last rule in a folder can use an empty keyword list as a fallback. The classifier checks iXML CatID and filename CatID first, then folder rules, then general phrases. Local rules precede built-in rules in each group. Inferred categories and conflicting declarations are flagged for review. Reindex after changes.

## Shared use

After verifying a release's licence and hash, the application maintainer can register it once in the installation policy `SoundData/packs.json` with `licence` set to `CC0` and `access` set to `cc0`. Remove the corresponding external entry to avoid a duplicate. Reindex and restart Studio. For a source checkout, keep the same definitions in `src/Numa.Foley/Data/packs.json` and refresh the build output. The installed policy requires a matching pack name, archive name and fingerprint. The protected fingerprints in `local-only.json` remain excluded, including the registered Sonniss archives. Changing a title, tag or category cannot grant wider rights.

Automatic catalogue sync runs against the local development database. The importer skips optional bundled packs that have never been installed. If you have already converted a pack, Studio can use its verified ledger and cached audio with the ZIP offline. Keep the ZIP to allow future repairs.

## Extend a published copy

The Studio and reader binaries load version 1 JSON files at first use. Put extensions in `SoundData/extensions` beside each application or set `Numa__SoundData__Path` to a shared folder containing an `extensions` subfolder. Restart both hosts after changes. Files load in filename order after the default data. Keep project-specific extensions in that project's configured folder. A pack manifest cannot change the installation's sharing policy.

For example, to identify a bowed viola in a rehearsal scene, give an approved local catalogue recording the keywords `source:viola bowed`. The source tag enables exact matching for a previously unknown source. A keyword search also works without aliases. The following two small files add search synonyms and a manuscript trigger.

**strings.vocabulary.json**

~~~json
{
  "version": 1,
  "catalogueTerms": ["viola violas"],
  "sources": {"viola": "Viola"}
}
~~~

**strings.detection.json**

~~~json
{
  "version": 1,
  "rules": [
    {
      "pattern": "\\bviola sang\\b",
      "design": {"description": "bowed viola", "mode": "once", "seconds": 3},
      "need": {"source": "viola", "style": "bowed", "gain": 0.55}
    }
  ]
}
~~~

Run manuscript analysis again to apply the trigger to a draft. The evidence check rejects quoted, remembered and conditional events. A reviewed cue or explicit silence takes precedence. The reader stores new sounds as described cues, preserving the original format's built-in cue identifiers. A detection rule does not enable generation or remote searches by itself.

To refine an existing built-in cue, supply `cue`, `pattern` and a `need` with a fixed `source` and `prompt` in a detection rule. For example, a page turn and a sheet tearing can share a paper cue while requesting different recordings. A refinement applies only at an existing anchor and cannot enable generation. The optional top-level `suppressedIntents` array holds regular expressions that exclude misleading contexts, such as a negated action, from this refinement.

Use `*.matching.json` for rules that associate combinations of labels with physical sources or distinguish materials, styles and settings. Use `*.discovery.json` for approved remote search terms. Keep search synonyms in `catalogueTerms` unless they really describe the same physical sound. Remote searches have separate privacy checks. Use the installed JSON files as a reference for each field. Malformed rules and conflicting aliases fail validation.
