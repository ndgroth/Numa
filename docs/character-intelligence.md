# Character deliberation

Format 29 adds local conversational aims and observer-specific decisions. Complete literary imports use the new format. Earlier packages retain their original responses, and saves without the new optional receipts load normally.

## Import and review

The character study can propose a conversational aim in an existing directed finding. An independent reviewer checks the aim against that exact exchange. The source moment must be directly cited. A hypothesis, a proposed interaction, an uncertain judgment or an interpretation linking an earlier scene cannot supply the policy. Conflicting aims at the same encounter produce no policy. Version 1 studies remain readable.

Studio compiles a policy only for a speaking participant with a supported local counterpart and matching evidence in that scene. The character's private profile, quoted evidence and interpretation stay in the editorial draft. Only the two role references and a limited response policy are needed by the engine.

| Aim | Effect on an improvised exchange |
| --- | --- |
| `protect` | Keep a confidence or defer in company. |
| `probe` | Test the other person's understanding without revealing a secret. |
| `support` | Invite the other person to elaborate. No agreement or material help is implied. |
| `distance` | End an approach sooner. |
| `verify` | Ask what supports a claim. |

A manually authored scene can supply `responsePolicies`. The two participants must be different and present in the scene. The speaker must be a non-viewpoint character who can converse. A policy can target the current viewpoint or another conversational participant. Up to 16 distinct directions are allowed. The optional pressure limit ranges from two to eight, with three as its default.

```json
{
  "responsePolicies": [
    { "actorId": "lender", "towardId": "messenger", "aim": "verify", "pressureLimit": 4 }
  ]
}
```

## During a reading

In **Free** mode, resolve a suggestion or address the same character directly. The partner's policy cannot influence what the reader is offered to say. An improvised response is decided only after the recipient actually receives the words, with existing checks for attention, language, identity and presence. An authored response takes precedence. Strong established boundaries override a conversational aim. A settled response or deliberate silence survives a reload and cannot be replaced by a live model. Other dialogue can still use the configured writer.

A direct question on an established topic can give the recipient a temporary suspicion about what the questioner thinks they know. The private evidence is the question itself. It gives the listener neither an answer nor access to another person's thoughts. The inference expires after a story day and requires the original receipt to remain accessible. Authored estimates of beliefs, claims and intentions can also lead to a probe or a request for evidence.

An edition can supply a specific misunderstanding through `ConversationBeat.MisunderstoodAs` or an interpreted impression. Only its recipient holds that interpretation. Aging alone can make a memory vague and prompt a clarification. It cannot invent a new version of an event.

Repeated questions and witnessed incidents accumulate pressure in one direction. For a known topic the speaker can recognise a reformulated question of the same kind. Asking when after asking who remains a distinct question. Trust and resentment affect the threshold. Approaching it can result in a refusal. Crossing it can produce silence, affect who starts a group conversation, and make the speaker reluctant to lend an object. Returning a loan and apologies can change later interactions. Ordinary questions lose their precise force after one story day and cease to influence the response after seven days. Emotionally marked encounters remain salient longer. Faded recall can lead to a request for a reminder. The original memory and historical words stay intact.

The engine considers up to 192 recent social or memory records for these reactions. Time uses the book's calendar. Pressure is derived on demand, so reopening a reading, changing pages or rendering a menu cannot increase it. A private stance cannot teach a bystander a fact or decide a separate person's response.

## Verification

Run the `--simulation` checks in `Numa.Checks`. The independent cases cover import through publication, uncertainty, counterpart direction, group initiative, threshold crossing, aging, an automatic estimate, a skipped interaction, changed identity, reload, old formats and authored precedence.
