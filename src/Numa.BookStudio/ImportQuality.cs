using Numa.Core;

namespace Numa.BookStudio;

// Editorial only. Keep the source locator rather than another copy of the
// manuscript, and never store a private reading in the published playtest.
public sealed record ImportCheck(string Area,string Origin,string Title,string Reason,string? FollowUp,
    int? Section,string? Paragraph,int Offset,string? Editor,int Index)
{
    public bool Priority { get; init; }
}

public sealed record ImportQualityReport(string SourceSha256,int Sections,int Profiles,int CharacterScenes,
    IReadOnlyDictionary<string,int> Origins,IReadOnlyDictionary<string,int> Issues,IReadOnlyList<ImportCheck> Checks)
{
    public int Version { get; init; } = 2;
    public int PriorityCount { get; init; }
    public const string Original = "Manuscript";
    public const string Inference = "Inference";
    public const string Proposal = "Uncertain proposal";
    public const string Reader = "Reader change";
    internal const int SampleLimit = 48;

    // The workspace register can change independently of the playtest. Join it only
    // for the editorial view and leave both private texts in relationship review.
    internal ImportQualityReport WithRelationships(CastRelationshipReport report,CancellationToken token)
    {
        var counts=Issues.ToDictionary(StringComparer.Ordinal);
        var priorities=new List<ImportCheck>();
        var total=0;
        foreach (var link in report.Records)
        {
            token.ThrowIfCancellationRequested();
            if (link.ConflictingRegisterEntry is { } alternative &&
                StudioSource.Key(alternative.Motive)!=StudioSource.Key(link.MotiveAndLimits))
                Flag("Motive conflicts","The profile and register give different motives or limits.",
                    "Compare both accounts in Review relationships before choosing a motive.");
            if (link.SubjectId==null)
                Flag("Unresolved subjects","The relationship has no unique subject.",
                    "Confirm the subject in Review relationships. Leave the relationship open until it is identified.");

            void Flag(string topic,string reason,string next)
            {
                total++;
                counts[topic]=counts.GetValueOrDefault(topic)+1;
                if (counts[topic]>SampleLimit) return;
                priorities.Add(new(topic,Proposal,$"{link.Actor} → {link.Subject} ({link.Period})",
                    $"{reason} See {link.SourcePath} / {link.Section}.",next,
                    link.FromChapter ?? (link.CitedChapters.Count==1 ? link.CitedChapters[0] : null),null,0,null,0)
                    { Priority=true });
            }
        }
        if (total==0) return this;
        var origins=Origins.ToDictionary(StringComparer.Ordinal);
        origins[Proposal]+=total;
        return this with { Origins=origins, Issues=counts, PriorityCount=PriorityCount+total, Checks=[..priorities,..Checks] };
    }

    // Computed only when an editor opens the corresponding preview session.
    // The audit is private. Expose categories and turn numbers, never its text,
    // private consequences, report recipients or hypothetical futures.
    public ImportQualityReport WithPreview(Reading preview)
    {
        var changed = new List<ImportCheck>();
        var count = 0;
        foreach (var turn in preview.Turns.AsEnumerable().Reverse())
        {
            if (turn.Audit is not { } audit) continue;
            var kinds = audit.Changes.Where(c=>c.CauseRevision==turn.Revision && c.KnownTo.Contains(audit.Actor) &&
                c.Kind is "item" or "condition" or "situation" or "development" or "social" or "discovery" or
                    "interaction" or "branch" or "environment" or "disposition").Select(c=>c.Kind).Distinct().ToArray();
            if (kinds.Length==0) continue;
            count++;
            if (changed.Count<12) changed.Add(new("Preview",Reader,$"Turn {turn.Revision}",
                $"Changes in this reading · {string.Join(", ",kinds)}",null,null,null,0,null,0));
        }
        var origins = Origins.ToDictionary(StringComparer.Ordinal);
        origins[Reader]=count;
        return this with { Origins=origins,Checks=[..Checks.Where(c=>c.Origin!=Reader),..changed] };
    }
}

public static class ImportQuality
{
    public static ImportQualityReport Inspect(StudioDraft draft,ImportedBook source,CancellationToken token=default,
        SourceCastRegister? register=null)
    {
        token.ThrowIfCancellationRequested();
        var scan = new Scan(source,token);
        scan.Cast(draft,register!=null && register.Sha256==source.Sha256 ? register : null);
        scan.Scenes(draft);
        scan.MissingRules(draft);
        return scan.Report();
    }

    private sealed class Scan(ImportedBook source,CancellationToken token)
    {
        private readonly Dictionary<string,(int Section,string Text)> paragraphs = source.Chapters
            .SelectMany(c=>c.Paragraphs.Select(p=>(p.Id,c.Number,p.Text)))
            .ToDictionary(p=>p.Id,p=>(p.Number,p.Text),StringComparer.Ordinal);
        private readonly Dictionary<string,int> issues = new(StringComparer.Ordinal);
        private readonly Dictionary<string,int> origins = new(StringComparer.Ordinal)
        {
            [ImportQualityReport.Original]=0,[ImportQualityReport.Inference]=0,
            [ImportQualityReport.Proposal]=0,[ImportQualityReport.Reader]=0
        };
        private readonly List<ImportCheck> findings = [];
        private readonly Dictionary<(string Area,bool Priority),int> samples = [];
        private int priorityCount;
        private readonly List<ImportCheck> examples = [];
        private readonly Dictionary<string,CastProfile> profiles = new(StringComparer.Ordinal);
        private readonly Dictionary<string,HashSet<string>> aliases = new(StringComparer.Ordinal);
        private int scenes;

        internal ImportQualityReport Report() => new(source.Sha256,source.Chapters.Count,profiles.Count,
            scenes,origins,issues,[..findings.OrderByDescending(c=>c.Priority),..examples]) { PriorityCount=priorityCount };

        private bool Supports(StudioEvidence? evidence,int? section=null) => evidence!=null &&
            !string.IsNullOrWhiteSpace(evidence.Quote) && evidence.ParagraphId!=null &&
            paragraphs.TryGetValue(evidence.ParagraphId,out var p) && (section==null || p.Section==section) &&
            p.Text.Contains(evidence.Quote,StringComparison.Ordinal);

        private void Record(string area,string title,string basis,string reason,StudioEvidence? evidence,
            string? advice=null,int? section=null,string? editor=null,int index=0,int? offset=null,bool priority=false)
        {
            var valid=Supports(evidence,section);
            var origin = valid ? basis switch
            {
                "source"=>ImportQualityReport.Original, "inferred"=>ImportQualityReport.Inference,
                _=>ImportQualityReport.Proposal
            } : ImportQualityReport.Proposal;
            origins[origin]++;
            if (!valid && advice==null) advice="Find a quotation in the correct section or mark this as an editorial proposal.";
            if (advice!=null)
            {
                issues[area]=issues.GetValueOrDefault(area)+1;
                if (priority) priorityCount++;
                var key=(area,priority);
                samples[key]=samples.GetValueOrDefault(key)+1;
                if (samples[key]>ImportQualityReport.SampleLimit) return;
            }
            else if (examples.Count(c=>c.Origin==origin && c.Area==area)>=4) return;
            var paragraph = evidence?.ParagraphId;
            var position=0;
            if (paragraph!=null && paragraphs.TryGetValue(paragraph,out var cited))
            {
                section ??= cited.Section;
                position=offset ?? (valid ? cited.Text.IndexOf(evidence!.Quote,StringComparison.Ordinal) : 0);
            }
            var entry = new ImportCheck(area,origin,title,reason,advice,section,paragraph,position,editor,index) { Priority=priority };
            (advice==null ? examples : findings).Add(entry);
        }

        private bool Named(CastProfile person,string text)
        {
            var words=" "+StudioSource.Key(text)+" ";
            return person.Aliases.Append(person.Name).Select(StudioSource.Key).Any(name=>name.Length>0 &&
                aliases.TryGetValue(name,out var matches) && matches.Count==1 && words.Contains(" "+name+" ",StringComparison.Ordinal));
        }

        internal void Cast(StudioDraft draft,SourceCastRegister? register)
        {
            var linked = (register?.Characters ?? []).SelectMany(p=>p.Aliases.Concat(p.AliasesByChapter.Keys)
                .Select(alias=>(StudioSource.Key(p.Name),StudioSource.Key(alias)))).ToHashSet();
            foreach (var person in draft.Cast.Where(p=>p.Id!=FullBookCompiler.BaselineId))
            {
                profiles.TryAdd(person.Id,person);
                foreach (var name in person.Aliases.Append(person.Name).Select(StudioSource.Key).Where(n=>n.Length!=0))
                {
                    if (!aliases.TryGetValue(name,out var matches)) aliases.Add(name,matches=[]);
                    matches.Add(person.Id);
                }
            }
            foreach (var (index,person) in draft.Cast.Index())
            {
                token.ThrowIfCancellationRequested();
                if (person.Id==FullBookCompiler.BaselineId) continue;
                var body = person.Evidence.FirstOrDefault(e=>Supports(e) && Named(person,e.Quote));
                Record("Identity",person.Name,body==null ? "uncertain" : "source",
                    body==null ? "No cited passage names this person by a unique registered name or alias." : "A cited passage names this person.",
                    body ?? person.Evidence.FirstOrDefault(),body==null ? "Check the cast entry and cite the first unambiguous identification." : null,
                    editor:"cast",index:index);
                var canonical=StudioSource.Key(person.Name);
                var references=person.Evidence.Concat(person.Phases.Select(phase=>phase.Evidence))
                    .Where(e=>Supports(e)).Select(e=>" "+StudioSource.Key(e.Quote)+" ").ToArray();
                foreach (var alias in person.Aliases.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var spelling=StudioSource.Key(alias);
                    if (spelling.Length==0 || aliases[spelling].Count>1 || linked.Contains((canonical,spelling)) ||
                        (" "+canonical+" ").Contains(" "+spelling+" ",StringComparison.Ordinal) ||
                        references.Any(s=>s.Contains(" "+spelling+" ",StringComparison.Ordinal))) continue;
                    Record("Identity",$"{person.Name} · {alias}","uncertain","The profile's citations do not contain this alias.",
                        body ?? person.Evidence.FirstOrDefault(),"Check the name against the manuscript or the source-specific identity register.",
                        editor:"cast",index:index);
                }
                foreach (var detail in person.CharacterDetails)
                    Record("Character details",person.Name+" · "+detail.Label,"source","Character description",detail.Evidence,editor:"cast",index:index);
            }
            foreach (var (alias,ids) in aliases.Where(a=>a.Value.Count>1))
            {
                var people = ids.Select(id=>profiles[id]).ToArray();
                var citation = people.SelectMany(p=>p.Evidence).FirstOrDefault(e=>Supports(e) &&
                    StudioSource.Key(e.Quote).Contains(alias,StringComparison.Ordinal));
                Record("Identity",alias,"uncertain",$"Shared by {string.Join(", ",people.Select(p=>p.Name))}.",
                    citation ?? people[0].Evidence.FirstOrDefault(),"Check who is meant at each appearance. Scope the alias to the relevant sections.",
                    priority:true);
            }

            var ignored = (register?.IgnoredNames ?? []).Select(StudioSource.Key).ToHashSet(StringComparer.Ordinal);
            var scoped = (register?.Characters ?? []).SelectMany(p=>p.AliasesByChapter.SelectMany(pair=>
                pair.Value.Select(chapter=>(chapter,StudioSource.Key(pair.Key))))).ToHashSet();
            var candidates = new Dictionary<string,(int Count,string Name,string Paragraph,int Offset)>(StringComparer.Ordinal);
            foreach (var chapter in source.Chapters)
            foreach (var paragraph in chapter.Paragraphs)
            {
                token.ThrowIfCancellationRequested();
                foreach (var (name,offset) in FullBookCompiler.NamedSubjects(paragraph.Text))
                {
                    var key=StudioSource.Key(name);
                    if (aliases.ContainsKey(key) || ignored.Contains(key) || scoped.Contains((chapter.Number,key))) continue;
                    if (candidates.TryGetValue(key,out var prior)) candidates[key]=prior with { Count=prior.Count+1 };
                    else candidates[key]=(1,name,paragraph.Id,offset);
                }
            }
            foreach (var item in candidates.Values.OrderByDescending(c=>c.Count))
                Record("Possible missing people",item.Name,"uncertain",
                    $"The name appears as the subject of speech or action {item.Count} {(item.Count==1 ? "time" : "times")} and has no matching cast name.",
                    new(item.Paragraph,item.Name),"Check the speaker or actor. Add a profile, link an alias or record the exclusion in the cast register.",
                    offset:item.Offset);
        }

        internal void MissingRules(StudioDraft draft)
        {
            var covered=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
            foreach(var scene in draft.Scenes)
            {
                token.ThrowIfCancellationRequested();
                var citations=(scene.World?.ReviewDetails(scene) ?? []).Select(rule=>rule.Evidence)
                    .Concat((scene.SituationEvidence ?? []).Select(s=>s.Evidence));
                foreach(var proof in citations.Where(p=>Supports(p,scene.Chapter)))
                {
                    if(!covered.TryGetValue(proof.ParagraphId,out var quotes))
                        covered[proof.ParagraphId]=quotes=new(StringComparer.Ordinal);
                    quotes.Add(proof.Quote);
                }
            }
            foreach(var (id,paragraph) in paragraphs)
            {
                token.ThrowIfCancellationRequested();
                foreach(var (kind,position,quote) in RuleCoverage.Missing(paragraph.Text,covered.GetValueOrDefault(id)))
                    Record("Possible missing rules",kind,"uncertain",
                        "This sentence suggests a condition or recurring consequence without a matching world or situation citation.",
                        new(id,quote),"Check what changes, who can observe it, and whether an exception applies. Ignore figures of speech.",
                        paragraph.Section,offset:position);
            }
        }

        internal void Scenes(StudioDraft draft)
        {
            var destinations=draft.Scenes.Select(s=>(s.Viewpoint,s.Order)).ToHashSet();
            var setting = draft.Setting;
            var cite = setting.Evidence.FirstOrDefault(e=>Supports(e));
            var generic = string.IsNullOrWhiteSpace(setting.Place) || setting.Place.StartsWith("Locations in ",StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(setting.Period) || setting.Period=="As established by the manuscript" ||
                setting.Constraints.Count==0;
            Record("Setting","Period and place",generic ? "uncertain" : "inferred",
                generic ? "The setting still uses a general placeholder or lacks constraints." : "The setting interprets the cited passage.",
                cite ?? setting.Evidence.FirstOrDefault(),generic ? "Check the time, location and material constraints in the source." : null,editor:"setting");
            foreach (var (index,scene) in draft.Scenes.Index())
            {
                token.ThrowIfCancellationRequested();
                if (scene.Viewpoint==FullBookCompiler.BaselineId) continue;
                scenes++;
                var evidence = scene.Evidence.FirstOrDefault(e=>Supports(e,scene.Chapter));
                void SceneRecord(string area,string title,string basis,string reason,StudioEvidence? proof,string? advice=null,bool priority=false) =>
                    Record(area,title,basis,reason,proof,advice,scene.Chapter,"scene",index,priority:priority);
                foreach (var id in scene.Present.Append(scene.Viewpoint).Concat(scene.Participants.Select(p=>p.PersonId)).Distinct())
                    if (!profiles.ContainsKey(id))
                        SceneRecord("Unresolved references",scene.Title,"uncertain",$"No profile resolves the scene reference '{id}'.",
                            evidence,"Check the participant against the cast and the cited passage.",priority:true);
                if (!scene.Choices.Any(c=>!c.Local && !c.OptionalInteraction))
                    SceneRecord("Dead ends",scene.Title,"uncertain","No choice can leave this encounter.",
                        evidence,"Check the route to the next encounter or the ending.",priority:true);
                if (string.IsNullOrWhiteSpace(scene.Location) || scene.Location=="The narrator’s account" ||
                    !scene.Details.Any(d=>d.Basis!="invented" && d.Evidence.Any(e=>Supports(e,scene.Chapter))) &&
                    scene.World?.Perceptions.Count is null or 0 && scene.World?.Routes.Count is null or 0 &&
                    scene.World?.Exposures.Count is null or 0 && scene.Surfaces.Count==0 && scene.Possessions.Count==0 &&
                        string.IsNullOrWhiteSpace(scene.WorldPreparationNote))
                    SceneRecord("Setting",scene.Title,"uncertain","The encounter has no specific place or no supported setting details.",
                        evidence,"Check where the action occurs. Cite a relevant detail or record why the setting stays unspecified.");
                foreach (var d in scene.Details)
                    SceneRecord("Setting",d.Name,d.Basis,d.Kind,d.Evidence.FirstOrDefault(e=>Supports(e,scene.Chapter)) ?? d.Evidence.FirstOrDefault(),
                        d.Basis=="invented" ? "Decide whether this proposed detail belongs in the edition." : null);
                foreach (var note in scene.SocialNotes ?? [])
                {
                    if (note.Kind is "knowledge" or "belief" && (!Supports(note.Evidence,scene.Chapter) ||
                        !CitedEmotionalReaction.AvailableBy(note.Evidence,scene.Evidence,paragraphs[note.Evidence.ParagraphId].Text)))
                        SceneRecord("Knowledge leaks",scene.Title,"uncertain","The viewpoint's evidence is missing or unavailable at this encounter.",
                            note.Evidence,"Cite what the viewpoint can know here or move this note to the disclosure.",priority:true);
                    else SceneRecord("Relationships",scene.Title,note.Basis,note.Kind,note.Evidence);
                }
                foreach (var (label,_,basis,reference) in scene.World?.ReviewDetails(scene) ?? [])
                    SceneRecord("World rules",label,basis,"Scene rule",reference);
                foreach (var issue in scene.ReviewFindings)
                    SceneRecord("Scene review",scene.Title,"uncertain",issue,evidence,"Resolve this finding against the cited source.");
                foreach (var link in scene.World?.Social?.Experiences ?? [])
                    if (!profiles.TryGetValue(link.Rule.ObserverId,out var listener) ||
                        !Supports(link.Evidence,scene.Chapter) || !Named(listener,link.Evidence.Quote))
                        SceneRecord("Relationships",link.Rule.ActionId,"uncertain",
                            "The cited evidence does not clearly identify who can observe this action.",link.Evidence,
                            "Check this observer's presence and their access to the action.");

                foreach (var choice in scene.Choices)
                {
                    if (choice.TargetOrder is int target && (choice.Local || choice.OptionalInteraction || target<=scene.Order ||
                        !destinations.Contains((scene.Viewpoint,target))))
                        SceneRecord("Dead ends",choice.Label,"uncertain",$"Destination {target} cannot be reached by this choice.",
                            evidence,"Use a later encounter on this route. Local choices must stay here.",priority:true);
                    var id=choice.RelationshipTo ?? choice.EmotionalReaction?.Effect.CharacterId;
                    if (id==null && choice.RelationshipState==null) continue;
                    var present = id!=null && id!=scene.Viewpoint && scene.Present.Contains(id) &&
                        (choice.RelationshipTo==null || !string.IsNullOrWhiteSpace(choice.RelationshipState));
                    var links=scene.Evidence.Concat(scene.Participants.Where(p=>p.PersonId==id).SelectMany(p=>p.Evidence))
                        .Concat(choice.EmotionalReaction==null ? [] : new[]{ choice.EmotionalReaction.Evidence });
                    var proof=present && profiles.TryGetValue(id!,out var counterpart)
                        ? links.FirstOrDefault(e=>Supports(e,scene.Chapter) && Named(counterpart,e.Quote)) : null;
                    SceneRecord("Relationships",choice.Label,proof==null ? "uncertain" : "inferred",
                        proof==null ? "The local citations do not establish an unambiguous counterpart." :
                            "The source identifies the counterpart. The response is an interpretation.",
                        proof ?? evidence,proof==null ? "Verify both participants, the direction of the relationship and the scene evidence." : null,
                        priority:!present || !profiles.ContainsKey(id!));
                }
                if (scene.World?.Reality is not { } reality) continue;
                foreach (var identity in reality.Rule.Identities)
                {
                    var supported = Supports(reality.Evidence,scene.Chapter) && profiles.ContainsKey(identity.ObserverId) &&
                        profiles.TryGetValue(identity.SubjectId,out var person) && (Named(person,reality.Evidence.Quote) ||
                        reality.Evidence.Quote.Contains(identity.Name,StringComparison.OrdinalIgnoreCase));
                    SceneRecord("Identity",identity.Name,supported ? "inferred" : "uncertain",
                        supported ? "An observer-specific name is interpreted from this passage." : "The quoted passage does not identify this observer's subject.",
                        reality.Evidence,supported ? null : "Verify the subject, observer and point at which the name becomes available.");
                }
            }
        }
    }
}
