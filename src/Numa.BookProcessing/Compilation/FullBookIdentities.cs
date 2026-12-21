using System.Text.Json;

namespace Numa.BookStudio;

// Optional editorial identity links. A register belongs to a single PDF and each link
// must cite the exact source. Keeping this input outside the engine also handles aliases
// introduced by translation, marriage and a character's changing title.
public sealed record SourceCastIdentity(string Name, List<string> Aliases, List<StudioEvidence> Evidence)
{
    public Dictionary<string, int[]> AliasesByChapter { get; init; } = new();
}
public sealed record SourceCastRegister(string Sha256, List<SourceCastIdentity> Characters)
{
    public List<string> IgnoredNames { get; init; } = [];
    public List<SourceEncounter> Encounters { get; init; } = [];
}
public sealed record SourceEncounter(string Name, string? ParagraphId = null, string? Quote = null, int? ExcludeChapter = null);
public static partial class FullBookCompiler
{
    public static SourceCastRegister ReadCastIdentities(string directory,ImportedBook source)
    {
        var path=Path.Combine(directory,"cast-identities.json");
        if(!File.Exists(path))return new(source.Sha256, []);
        var register=JsonSerializer.Deserialize<SourceCastRegister>(File.ReadAllText(path),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if(register is null || register.Sha256!=source.Sha256 || register.Characters is null)
            throw new InvalidDataException("This cast identity register does not belong to the imported source.");
        var words=source.Chapters.SelectMany(c=>c.Paragraphs).ToDictionary(p=>p.Id,p=>p.Text);
        var known=new HashSet<string>();
        foreach(var c in register.Characters)
        {
            if(c is null||string.IsNullOrWhiteSpace(c.Name)||c.Name.Length>120||c.Aliases is null||c.Evidence is not {Count:>0}||
                c.Aliases.Append(c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Any(a=>string.IsNullOrWhiteSpace(a) || a.Length>120 || !known.Add(Fold(a)))||
                c.Evidence.Any(e=>e is null||string.IsNullOrWhiteSpace(e.Quote)||!words.TryGetValue(e.ParagraphId,out var p)||!p.Contains(e.Quote,StringComparison.Ordinal)))
                throw new InvalidDataException("Each cast identity needs distinct names and a verbatim citation from this PDF.");
        }
        var sections = source.Chapters.Select(c => c.Number).ToHashSet();
        var local = new HashSet<(string, int)>();
        if (register.IgnoredNames is null || register.IgnoredNames.Any(n=>string.IsNullOrWhiteSpace(n) || !known.Add(Fold(n))))
            throw new InvalidDataException("A name cannot be both an exclusion and a cast member.");
        foreach (var character in register.Characters)
        {
            if (character.AliasesByChapter is null) throw new InvalidDataException("A chapter alias needs a list of sections.");
            foreach (var (name, chapters) in character.AliasesByChapter)
                if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || known.Contains(Fold(name)) ||
                    chapters is not {Length: > 0} || chapters.Any(n => !sections.Contains(n) || !local.Add((Fold(name), n))))
                    throw new InvalidDataException($"The alias “{name}” must identify one person in each listed section.");
        }
        if (register.Encounters is null) throw new InvalidDataException("A cast register needs a valid encounter list.");
        return register;
    }

    private static void ApplyEncounterNotes(IReadOnlyList<Section> sections, List<CastProfile> cast,
        List<AdaptedScene> scenes, IReadOnlyList<SourceEncounter> notes)
    {
        var source = sections.SelectMany(section => section.Chapter.Paragraphs.Select(paragraph => (section, paragraph)))
            .ToDictionary(item => item.paragraph.Id);
        var reviewed = new HashSet<(string Person, int Section)>();
        foreach (var note in notes)
        {
            if (note is null || string.IsNullOrWhiteSpace(note.Name))
                throw new InvalidDataException("Each reviewed encounter must name a character.");
            var actor = cast.SingleOrDefault(c => c.Id != BaselineId && Fold(c.Name) == Fold(note.Name))
                ?? throw new InvalidDataException($"No cast member matches the encounter for {note.Name}.");
            if (note.ExcludeChapter is int excluded)
            {
                if (note.ParagraphId is not null || note.Quote is not null || !sections.Any(s => s.Chapter.Number == excluded) ||
                    !reviewed.Add((actor.Id, excluded))) throw new InvalidDataException($"Invalid exclusion for {actor.Name} in section {excluded}.");
                scenes.RemoveAll(s => s.Chapter == excluded && s.Viewpoint == actor.Id);
                continue;
            }
            if (note.ParagraphId is null || !source.TryGetValue(note.ParagraphId, out var item) ||
                string.IsNullOrWhiteSpace(note.Quote) || note.Quote.Length > 240 || !item.paragraph.Text.Contains(note.Quote, StringComparison.Ordinal))
                throw new InvalidDataException($"The encounter for {actor.Name} needs a verbatim quotation from the named paragraph.");
            var chapter = item.section.Chapter.Number;
            if (!reviewed.Add((actor.Id, chapter))) throw new InvalidDataException($"Conflicting encounter notes for {actor.Name} in section {chapter}.");
            var paragraph = item.paragraph;
            var line = item.section.Lines.FirstOrDefault(l => l.Paragraph.Id == paragraph.Id && l.Sentence.Contains(note.Quote, StringComparison.Ordinal))
                ?? new Line(paragraph, note.Quote, Fold(note.Quote));
            var scene = CharacterScene(actor.Id, actor.Name, new Focus(chapter, line, 1), item.section);
            var others = cast.Where(c => c.Id != BaselineId && c.Id != actor.Id)
                .Where(c => new ActorMatcher(c.Aliases.Append(c.Name)).Score(line) > 0).Take(4).Select(c=>c.Id).ToList();
            scenes.RemoveAll(s => s.Chapter == chapter && s.Viewpoint == actor.Id && s.SourceContext is not null);
            if (!scenes.Any(s => s.Chapter == chapter && s.Viewpoint == actor.Id))
                scenes.Add(scene with { Evidence = [new(paragraph.Id, note.Quote)], Present = others });
        }
    }
    private static void MergeIdentities(List<CastProfile> cast,List<AdaptedScene> scenes,IReadOnlyList<SourceCastIdentity> identities)
    {
        foreach(var link in identities)
        {
            var names=link.Aliases.Append(link.Name).Select(Fold).ToHashSet();
            // The source register enumerates strong aliases explicitly; don't merge people on surname resemblance.
            var group=cast.Where(p=>p.Id!=BaselineId && names.Contains(Fold(p.Name))).ToList();
            if(group.Count==0)continue;
            var target=group[0];
            var ids=group.Select(c=>c.Id).ToHashSet();
            var active=scenes.Where(s=>ids.Contains(s.Viewpoint)).GroupBy(s=>s.Order)
                .Select(g=>g.OrderBy(s=>s.SourceContext is null ? 0 : 1).ThenByDescending(s=>s.Evidence.Count).First() with {Viewpoint=target.Id}).ToList();
            scenes.RemoveAll(s=>ids.Contains(s.Viewpoint));
            scenes.AddRange(active);
            cast.RemoveAll(c=>c.Id!=target.Id&&ids.Contains(c.Id));
            var pos=cast.FindIndex(c=>c.Id==target.Id);
            cast[pos]=target with {Name=link.Name,Aliases=group.SelectMany(c=>c.Aliases.Append(c.Name)).Concat(link.Aliases)
                .Where(a=>a!=link.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                CharacterDetails=group.SelectMany(c=>c.CharacterDetails).Distinct().Take(CastEvidence.Limit).ToList(),
                Communication=group.SelectMany(c=>c.Communication).Distinct().Take(CastEvidence.Limit).ToList(),
                Evidence=target.Evidence.Concat(link.Evidence).Distinct().ToList()};
            for(var i=0;i<scenes.Count;i++)
            {
                var s=scenes[i];
                var pres=s.Present.Select(id=>ids.Contains(id)?target.Id:id).Where(id=>id!=s.Viewpoint).Distinct().ToList();
                var choices=s.Choices.Select(c=>
                {
                    if (c.EmotionalReaction is { } reaction && ids.Contains(reaction.Effect.CharacterId))
                        c = c with { EmotionalReaction=s.Viewpoint==target.Id ? null :
                            reaction with { Effect=reaction.Effect with { CharacterId=target.Id } } };
                    if(c.RelationshipTo is null||!ids.Contains(c.RelationshipTo))return c;
                    return s.Viewpoint==target.Id ? c with {RelationshipTo=null,RelationshipState=null}: c with {RelationshipTo=target.Id};
                }).ToList();
                var participants=s.Participants.Select(p=>ids.Contains(p.PersonId)?p with {PersonId=target.Id}:p)
                    .Where(p=>pres.Contains(p.PersonId)).DistinctBy(p=>p.PersonId).ToList();
                scenes[i]=s with {Present=pres,Choices=choices,Participants=participants};
            }
        }
        var ambiguous=cast.Where(c=>!c.Name.Contains(' ') && cast.Count(other=>other.Id!=c.Id &&
            Personal(other.Name).EndsWith(" "+Personal(c.Name),StringComparison.Ordinal))>1).Select(c=>c.Id).ToHashSet();
        cast.RemoveAll(c=>ambiguous.Contains(c.Id));
        scenes.RemoveAll(s=>ambiguous.Contains(s.Viewpoint));
    }
}
