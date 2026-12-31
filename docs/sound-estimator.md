# The sound mixer and its page estimate

The media director asks the sound mixer to plan the words on the reader's current page. It uses the same local cue selection, approved edition recordings, object handling, acoustic staging, recurrence and texture rules as playback. It can estimate a page while the device is silent. The estimate itself never opens a recording, queries a sound library, submits an inference request or buys audio.

When the device requests audio, the service measures the playlist after any permitted enrichment, prepared performances, room tone and recording palette have been applied. This also covers a cache hit. The result belongs to that reading, revision and page window. The reusable sound plan contains no estimate. An estimate describes planned playback and cannot certify that a browser decoded or played a file.

## Interpreting a placement

- A word position points to the last word of the audible event. It uses the same zero-based position in the saved passage as narration. An unnumbered layer can begin on entry or continue from the preceding page.
- A background may loop continuously, appear intermittently or support another sound as a lower-level texture. A one-shot effect can include several counted contacts. Recurrence intervals are in seconds. For a prepared performance the interval describes successive onsets on the same track.
- Playback rates describe the permitted range. A rate of 1 preserves the recording's speed and pitch. A prepared performance uses its own rates per contact. The mixer preserves the first and last spatial positions and the number of distinct tracks.
- Overlap counts word positions shared by two or more effects. Cinematic playback waits for the narrated word. Ordinary reading can stagger separate effects, even when they have the same anchor. A prepared performance can start several tracks simultaneously.
- Base gain is the layer's nominal level after the browser's range limit. Device volume, room attenuation, per-contact levels, automatic headroom and narration can change the audible result.
- **Keep** preserves a layer. **Review** flags a shared onset or identical single-take repetitions. **Update** identifies a mismatch with an approved anchor. **Add** identifies a visible cue that lacks a matching layer. The only automatic repair restores a missing onset for an effect with an exact matching source key. Existing timings and continuous backgrounds remain unchanged.

The report includes up to 24 playback layers and eight missing placements. It excludes text, raw cue keys, prompts, filenames and URLs. The reader's hearing, silence, weather, explicit stops and restraint rules restrict suggestions. An estimate cannot grant generation permission, change the story clock, reveal a later page or start playback.

The offline checks exercise cue visibility across a page break, local preview and final mix agreement, the media agent exchange, cancellation, privacy, fixed and varied rates, simultaneous tracks, gaps, held backgrounds, missing recordings and explicit silence.
