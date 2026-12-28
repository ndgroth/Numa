using System.Text.RegularExpressions;

namespace Numa.BookStudio;

public static partial class FullBookCompiler
{
    // A definite description can identify a local actor without a proper name.
    // Do not assume the same role label across chapters denotes one individual.
    [GeneratedRegex(@"^(?<role>The [\p{Ll}’'-]+(?: [\p{Ll}’'-]+){0,2}) (?:" + AgencyAct + @")\b", RegexOptions.CultureInvariant)]
    private static partial Regex DescribedActor();

    private static void AddDescriptiveRoles(List<Section> sections, List<CastProfile> cast,
        List<AdaptedScene> scenes, IReadOnlySet<string> ignored, Func<string,string> castId)
    {
        var known = cast.SelectMany(p => p.Aliases.Append(p.Name)).Select(Fold).ToHashSet();
        var actors = sections.SelectMany(s => s.Lines.Where(l => l.Sentence.Length <= 500)
            .Select(l => (Section:s, Line:l, Role:DescribedActor().Match(l.Narrative).Groups["role"].Value)))
            .Where(item => item.Role.Length is > 4 and <= 80 && !ignored.Contains(Fold(item.Role)) &&
                !known.Contains(Fold(item.Role)) && !known.Contains(Fold(item.Role[4..])))
            .GroupBy(item => item.Role).Where(g => g.Select(item => item.Section.Chapter.Number).Distinct().Count() == 1);
        foreach (var group in actors.Take(12))
        {
            var (section,line,name) = group.First();
            var id = castId(name);
            if (cast.Any(c => c.Id == id)) continue;
            var citation = Cite(line);
            cast.Add(new(id,name,[],name,"","An attributed source moment: "+citation.Quote,[citation]));
            scenes.Add(CharacterScene(id,name,new(section.Chapter.Number,line,1),section));
        }
    }

    private sealed class Attestations(string name)
    {
        public string Name { get; }=name;
        public HashSet<string> Paragraphs {get;}=[];
        public Dictionary<int,Focus> ByChapter {get;}=[];
    }

    private static readonly Regex SpeakerAfter = new(@"\b(?<verb>"+Speech+@")\s+(?<name>(?:(?:Prince|Princess|Countess|Count|Sir|Lady|Dr\.|Doctor|General|Mrs\.|Mr\.|Miss|Madame|Mademoiselle|Captain|Colonel|Emperor|Monsieur)\s+)?\p{Lu}[\p{L}’'\-]+(?:\s+\p{Lu}[\p{L}’'\-]+)?)\b", RegexOptions.CultureInvariant);
    private static readonly Regex Addressee = new(@"^\s+(?<name>(?:(?:Dr\.|Mr\.|Mrs\.|Ms\.|Miss)\s+)?\p{Lu}[\p{L}\-]+(?:\s+\p{Lu}[\p{L}\-]+)?)(?![\p{L}’'])\b", RegexOptions.CultureInvariant);
    // One local act or exchange is enough. Frequency can help resolve an alias later.
    private static readonly Regex EncounterAction = new(@"^(?:" + Speech + "|" + CastEvidence.ResponseVerb + "|" + AgencyAct + "|" + DecisionAct +
        "|" + AddressAct + @"|walked|entered|approached|looked|listened|watched|stepped|met|followed|returned|smiled|laughed|nodded)$", RegexOptions.CultureInvariant);

    private static void AddCastRoutes(List<Section> sections, List<CastProfile> cast,List<AdaptedScene> scenes,CancellationToken token,
        IReadOnlyList<SourceCastIdentity> reviewedNames, IReadOnlySet<string> ignored, IReadOnlySet<string> uncertain,
        Func<string,string> castId, SceneEvidenceIndex sourceIndex)
    {
        var localNames = reviewedNames.SelectMany(person => person.AliasesByChapter.SelectMany(pair =>
            pair.Value.Select(chapter => (Alias:Fold(pair.Key), Chapter:chapter, person.Name))))
            .ToLookup(item => item.Alias);
        var collected=new Dictionary<string,Attestations>();
        var recognizers=new Dictionary<string,ActorMatcher>();
        string? LocalName(string name, int chapter)
        {
            var key = Fold(name);
            if (ignored.Contains(key)) return null;
            return localNames.Contains(key) ? localNames[key].SingleOrDefault(item => item.Chapter == chapter).Name : name;
        }
        void Record(string name, Focus focus)
        {
            var key = Fold(name);
            if (!collected.TryGetValue(key, out var item)) collected[key] = item = new(name);
            item.Paragraphs.Add(focus.Line.Paragraph.Id);
            if (!item.ByChapter.TryGetValue(focus.Chapter, out var old) || old.Score < focus.Score)
                item.ByChapter[focus.Chapter] = focus;
        }
        foreach(var section in sections)
        {
            token.ThrowIfCancellationRequested();
            foreach(var line in section.Lines)
            foreach(var (hits,spoken) in new[] {(SpeechOrAction.Matches(line.Narrative),false),(SpeakerAfter.Matches(line.Narrative),true)})
            foreach(Match hit in hits)
            {
                var prefix=line.Sentence[..hit.Index].TrimEnd();
                if(spoken && (prefix.Length==0 || !"”’\"'?!.,—»".Contains(prefix[^1]) || !prefix.Any(ch=>"“”\"‘«".Contains(ch))))continue;
                if(!spoken && Regex.IsMatch(prefix,@"\b(from|at|like|by|about|called|of|to|magazine|gazette|newspaper)$",RegexOptions.IgnoreCase))continue;
                var name=CleanName(hit.Groups["name"].Value);
                if(name is null || !spoken && Modifier().IsMatch(line.Narrative[..hit.Index]))continue;
                var key=Fold(name);
                if (!spoken && uncertain.Contains(key)) continue;
                var chapter = section.Chapter.Number;
                var actor = LocalName(name, chapter);
                if (actor is null) continue;
                if(!recognizers.TryGetValue(key,out var matcher))recognizers[key]=matcher=new ActorMatcher([name]);
                var score=matcher.Score(line);
                if(score==0)continue;
                var verb = hit.Groups["verb"].Value;
                if (!spoken && !EncounterAction.IsMatch(verb)) continue;
                if (!spoken && SourcePhrases.PlacementVerb().IsMatch(verb) &&
                    SourcePhrases.Placement(line.Sentence, line.Paragraph.Text)?.Actor != hit.Groups["name"].Value) continue;
                Record(actor, new(chapter, line, score));
                // A direct addressee can have a viewpoint even when the
                // manuscript never gives them a line. Do not copy dialogue
                // about an exchange into the cast as a second exchange.
                if (!spoken && Listener(line,hit,verb) is {} recipient &&
                    LocalName(recipient, chapter) is { } listener && Fold(listener) != Fold(actor))
                {
                    Record(listener, new(chapter, line, 1, name));
                }
            }
        }
        var discovered=collected.Values.OrderByDescending(a=>Personal(a.Name).Split(' ').Length)
            .ThenByDescending(a=>a.ByChapter.Count).ToList();
        var compounds=discovered.Select(a=>Personal(a.Name)).Where(s=>s.Contains(' ')).Distinct().ToList();
        var featured=scenes.Select(s=>s.Viewpoint).ToHashSet();
        var existingRoles=featured.ToHashSet();
        var additions=new Dictionary<string,Dictionary<int,Focus>>();
        var encounters=new Dictionary<string,HashSet<string>>();
        var byChapter=sections.ToDictionary(s=>s.Chapter.Number);
        foreach(var item in discovered)
        {
            var key=Personal(item.Name);
            var variants=compounds.Where(c=>c.Split(' ').Contains(key)).ToArray();
            if(variants.Length==1)key=variants[0];
            var exact=cast.Where(c=>c.Id!=BaselineId && c.Aliases.Append(c.Name).Any(name=>Personal(name)==key)).ToArray();
            var reviewed=reviewedNames.FirstOrDefault(r=>r.Aliases.Append(r.Name).Any(a=>Fold(a)==Fold(item.Name)));
            if(reviewed is not null)
            {
                var keys=reviewed.Aliases.Append(reviewed.Name).Select(Fold).ToHashSet();
                var identified=cast.FirstOrDefault(c=>c.Id!=BaselineId && keys.Contains(Fold(c.Name)));
                // A verified identity wins over a common surname or a shared title.
                exact=identified is null ? [] : [identified];
            }
            else
            {
                var literal=cast.Where(c=>c.Id!=BaselineId && c.Aliases.Append(c.Name).Any(a=>Fold(a)==Fold(item.Name))).ToArray();
                if(literal.Length==1)exact=literal;
            }
            if(reviewed is null && exact.Length==0 && key.Contains(' '))
            {
                // Relate a longer recorded name to an existing short form only if the
                // short form does not belong to another competing full name in this manuscript.
                exact=cast.Where(c=>c.Id!=BaselineId && c.Aliases.Append(c.Name).Select(Personal)
                    .Any(n=>key.Split(' ').Contains(n) && compounds.Count(other=>other.Split(' ').Contains(n))==1)).ToArray();
            }
            if(exact.Length>1)continue;
            if(variants.Length>1&&!key.Contains(' ')&&exact.Length==0)continue;
            if(exact.Length==0 && !key.Contains(' ') && cast.Any(c=>c.Aliases.Append(c.Name).Select(Personal).Any(n=>n.Contains(' ')&&n.Split(' ').Contains(key))))continue;
            var found=exact.SingleOrDefault();
            if(found is null)
            {
                var anchor=Cite(item.ByChapter.Values.First().Line);
                found=new(castId(item.Name),item.Name,[],$"Named in the manuscript as {item.Name}.",
                    "Follow the concerns expressed in this person's own words and actions.","An attributed source moment: "+anchor.Quote,[anchor]);
                if(cast.Any(c=>c.Id==found.Id))continue;
                cast.Add(found);
            }
            foreach(var paragraph in item.Paragraphs)
            {
                if(!encounters.TryGetValue(paragraph,out var people))encounters[paragraph]=people=[];
                people.Add(found.Id);
            }
            if(existingRoles.Contains(found.Id))continue;
            if(!additions.TryGetValue(found.Id,out var times))additions[found.Id]=times=[];
            foreach(var focus in item.ByChapter.Values)
                if(!times.TryGetValue(focus.Chapter,out var old) || old.Score<focus.Score)times[focus.Chapter]=focus;
        }

        // A reviewed character can speak under a lower-case title or perform a verb
        // outside the name recognizer's shorter list of common actions.
        foreach (var identity in reviewedNames)
        {
            var canonical = identity.Aliases.Append(identity.Name).Select(Fold).ToHashSet();
            var person = cast.FirstOrDefault(c => canonical.Contains(Fold(c.Name)));
            if (person is null)
            {
                var id = castId(identity.Name);
                if (cast.Any(c => c.Id == id)) continue;
                person = new(id, identity.Name, identity.Aliases, $"Named in the manuscript as {identity.Name}.", "", "", identity.Evidence);
                cast.Add(person);
            }
            if (existingRoles.Contains(person.Id)) continue;
            foreach (var section in sections)
            {
                var spellings = identity.Aliases.Append(identity.Name).Concat(identity.AliasesByChapter
                    .Where(p => p.Value.Contains(section.Chapter.Number)).Select(p => p.Key));
                var matcher = new ActorMatcher(spellings, reviewed: true);
                var focus = section.Lines.Select(l => (Line:l, Score:matcher.Score(l)))
                    .Where(x => x.Score > 0).OrderByDescending(x => x.Score).FirstOrDefault();
                if (focus.Line is null) continue;
                if (!additions.TryGetValue(person.Id, out var chapters)) additions[person.Id] = chapters = [];
                chapters.TryAdd(section.Chapter.Number, new(section.Chapter.Number,focus.Line,focus.Score));
            }
        }

        // Reviewed, unambiguously named people can have source forms absent from the statistical
        // name index (e.g. an identifiable person addressed by a consistent role in the excerpt).
        var witnesses = new LocalWitnesses(cast, sourceIndex);
        foreach(var person in cast.Where(p=>p.Id!=BaselineId&&!existingRoles.Contains(p.Id)))
        {
            if (!additions.TryGetValue(person.Id, out var castScenes)) continue;
            foreach(var focus in castScenes.Values.OrderBy(f=>f.Chapter))
            {
                var scene=CharacterScene(person.Id,person.Name,focus,byChapter[focus.Chapter]);
                var people=encounters.GetValueOrDefault(focus.Line.Paragraph.Id);
                var present = people == null ? [] : witnesses.At(scene, people).Take(6).ToList();
                if(present.Count>0 && focus.Line.Paragraph.Text.Length<=2000)
                {
                    var other=cast.Single(c=>c.Id==present[0]);
                    var choice = focus.AddressedBy is { } speaker
                        ? new SceneChoice($"Acknowledge {speaker}", $"{person.Name} acknowledges {speaker} before the conversation moves on.", "", null, null, "", "")
                        : new SceneChoice($"Let {other.Name} respond first", $"{person.Name} waits a moment.", "", null, null, "", "");
                    scene=scene with { Present=present, Choices=[..scene.Choices, choice] };
                }
                scenes.Add(scene);
            }
        }
    }

    private static string? Listener(Line line,Match hit,string verb)
    {
        int end=hit.Index+hit.Length;
        if (verb is "said" or "replied" or "whispered" or "called")
        {
            if (!line.Sentence.AsSpan(end).StartsWith(" to ",StringComparison.Ordinal)) return null;
            end+=3;
        }
        else if (verb is not ("asked" or "told" or "addressed" or "spoke to")) return null;
        var recipient=Addressee.Match(line.Narrative[end..]).Groups["name"];
        if (!recipient.Success) return null;
        int length=end+recipient.Index+recipient.Length-hit.Index;
        if (ParticipationImport.Nonlocal(line.Narrative) ||
            !line.Narrative.AsSpan(hit.Index,length).SequenceEqual(line.Sentence.AsSpan(hit.Index,length))) return null;
        return CleanName(recipient.Value);
    }

    private static string? CleanName(string value)
    {
        var words=value.Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(words.Length==0 || value.Length>100 || value.Contains('’') || value.Contains('\'') ||
            words.Any(w=> w.ToUpperInvariant()==w || w.Any(char.IsDigit)))return null;
        while(words.Length>1 && Connectors.Contains(Fold(words[0])))words=words[1..];
        var personal=words.Where(w=>!Ranks.Contains(Fold(w))).ToArray();
        if(personal.Length==0||personal.Any(w=>NotNames.Contains(w)||NonPersons.Contains(Fold(w))))return null;
        return string.Join(' ',words);
    }
    private static readonly HashSet<string> Ranks=new(["prince","princess","count","countess","sir","lady","doctor","dr.","general","captain","colonel","mrs.","mr.","miss","madame","mademoiselle","monsieur","emperor","king","duke","lieutenant","marshal"]);
    private static readonly HashSet<string> Connectors=new(["then","when","whenever","and","but","while","before","after","soon","later","now","if","there","the","only","though","as","until","poor","so","again","beside","directly","where"]);
    private static readonly HashSet<string> NonPersons=new(["gazette","governor","stream","river","street","streets","road","lake","mount","mountain","village","town","son","daughters","princesses","january","february","march","april","may","june","july","august","september","october","november","december","friday","monday","tuesday","wednesday","thursday","saturday","sunday","guard","guards","grand","master","having","being","his","him","her","our","its","others","other","everything","grandfather","company","god","majesty","heaven","morning","ladyship","excellency","grace","highness","whom","whose","nobody","somebody","anyone","someone","both","nothing","thus","godfather","mamma","papa","heavens"]);
    private static string Personal(string value)=>string.Join(' ',Fold(value).Split(' ',StringSplitOptions.RemoveEmptyEntries).Where(t=>!Ranks.Contains(t)));
}
