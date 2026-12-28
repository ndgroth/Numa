using Numa.Core;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal static partial class CastNetwork
{
    // One lexical scan. Resolve spellings through the same speaker index as
    // dialogue, including its ambiguity decisions for first and last names.
    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}]+(?:[-’'][\p{L}\p{M}\p{Nd}]+)*",RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    // An editorial caller looking for a recurring exchange needs the actual
    // sentences, including ones between the first and last co-mention in
    // the network's display sample. No direction or relationship is implied.
    internal static IEnumerable<(int Chapter,SourceParagraph Paragraph,string[] Names)> CoMentions(
        StudioDraft draft,ImportedBook source,CancellationToken token)
    {
        var groups=draft.Groups!=null && GroupReview.Valid(draft,source) ? draft.Groups : null;
        var index=new Index(draft,source,groups);
        foreach (var chapter in source.Chapters)
        {
            index.Begin(chapter.Number);
            foreach (var paragraph in chapter.Paragraphs)
            {
                token.ThrowIfCancellationRequested();
                if (paragraph.Text.Length>4096) continue;
                var names=index.Mentioned(chapter.Number,paragraph.Text,token);
                if (names.Length>1) yield return (chapter.Number,paragraph,names);
            }
        }
    }

    private sealed class Index
    {
        private readonly StudioDraft draft;
        private readonly ParticipationImport participants;
        private readonly Dictionary<string,CastProfile> roles;
        private readonly Dictionary<string,CastPersonIdentity> actors;
        private readonly Dictionary<string,string> primary;
        private readonly Dictionary<(string?,string?),Person> people=[];
        private readonly Dictionary<string,Person?> resolved=new(StringComparer.Ordinal);
        private readonly HashSet<string> labels=new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<char,int[]> lengths;
        private SpeechAttribution.SpeakerIndex speakers=null!;
        private readonly Dictionary<(int,int),Pair> pairs=[];
        private readonly Dictionary<string,Group> groups=[];
        private readonly ILookup<string,WholeBookFinding>? conflicts;
        private readonly int chapterCount;
        private int paragraphs,skipped,chapterPosition,section;

        internal Index(StudioDraft draft,ImportedBook source,GroupStudy? approved)
        {
            this.draft=draft;
            chapterCount=source.Chapters.Count;
            participants=new(draft,source);
            if (draft.Literary?.WholeBook is {} whole && draft.Literary.SourceHash==source.Sha256 &&
                WholeBookAnalysis.Valid(whole,source))
                conflicts=whole.Findings.Where(f=>f.Decision=="supported" && f.Category=="conflict")
                    .ToLookup(f=>f.Later.ParagraphId,StringComparer.Ordinal);
            roles=draft.Cast.Where(p=>p.Id!=FullBookCompiler.BaselineId).ToDictionary(p=>p.Id);
            actors=(draft.CastIdentities?.People ?? []).DistinctBy(a=>a.ActorId).ToDictionary(a=>a.ActorId);
            primary=(draft.CastIdentities?.Roles ?? []).Where(r=>r.ActorId!=null && roles.ContainsKey(r.RoleId))
                .GroupBy(r=>r.ActorId!).ToDictionary(g=>g.Key,g=>g.First().RoleId);
            foreach (var person in roles.Values)
            foreach (var value in person.Aliases.Prepend(person.Name))
            {
                var name=value.Trim();
                if (name.Length is 0 or >160) continue;
                labels.Add(name);
                var parts=name.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length<2) continue;
                foreach (var part in new[]{parts[0],parts[^1]})
                    if (char.IsUpper(part[0]) && !SpeechAttribution.SpeakerIndex.IsTitle(part)) labels.Add(part);
            }
            // A collective can act as a grammatical subject. Once the group
            // is identified, its label alone no longer names a person here.
            if (approved!=null)
            {
                labels.Remove(approved.First.Name);
                labels.Remove(approved.Second.Name);
            }
            lengths=labels.GroupBy(s=>char.ToUpperInvariant(s[0]))
                .ToDictionary(g=>g.Key,g=>g.Select(s=>s.Length).Distinct().OrderDescending().ToArray());
        }

        internal void Begin(int chapter)
        {
            section=(int)(6L*chapterPosition++/chapterCount);
            speakers=participants.Speakers.At(chapter);
            resolved.Clear();
        }

        private Person? Resolve(int chapter,string id)
        {
            if (resolved.TryGetValue(id,out var previous)) return previous;
            if (!participants.Resolved(chapter,id) || !roles.TryGetValue(id,out var profile)) return resolved[id]=null;
            var actor=draft.CastIdentities?.ActorFor(id,chapter);
            (string?,string?) key=actor==null ? (null,id) : (actor,null);
            if (!people.TryGetValue(key,out var node))
            {
                var role=actor==null ? id : primary.GetValueOrDefault(actor,id);
                var name=actor==null ? profile.Name : actors.GetValueOrDefault(actor)?.Name ?? roles[role].Name;
                people.Add(key,node=new(role,name,people.Count));
            }
            return resolved[id]=node;
        }

        private void Scan(int chapter,string text,Dictionary<Person,int> positions,CancellationToken token)
        {
            var lookup=labels.GetAlternateLookup<ReadOnlySpan<char>>();
            int until=0;
            foreach (var word in Words().EnumerateMatches(text))
            {
                token.ThrowIfCancellationRequested();
                int start=word.Index;
                if (start<until || !lengths.TryGetValue(char.ToUpperInvariant(text[start]),out var sizes)) continue;
                foreach (int length in sizes)
                {
                    if (length>text.Length-start) continue;
                    int end=start+length;
                    if (end<text.Length && char.IsLetterOrDigit(text[end]) ||
                        length<word.Length && !(length+2==word.Length && text[end] is '’' or '\'' && text[end+1]=='s'))
                        continue;
                    if (!lookup.TryGetValue(text.AsSpan(start,length),out var label)) continue;
                    // Never fall back to a fragment of an ambiguous full name.
                    until=end;
                    if (!(char.IsLower(text[start]) && char.IsUpper(label[0])) &&
                        speakers.Identify(label) is {} role && Resolve(chapter,role) is {} person)
                        positions.TryAdd(person,start);
                    break;
                }
            }
        }

        internal string[] Mentioned(int chapter,string text,CancellationToken token)
        {
            var positions=new Dictionary<Person,int>();
            Scan(chapter,text,positions,token);
            return positions.Count is >=2 and <=6
                ? positions.Keys.OrderBy(p=>p.Index).Select(p=>p.Name).ToArray() : [];
        }

        internal void Visit(int chapter,SourceParagraph paragraph,IEnumerable<Note> notes,CancellationToken token)
        {
            paragraphs++;
            var positions=new Dictionary<Person,int>();
            Scan(chapter,paragraph.Text,positions,token);
            if (positions.Count==0) return;
            var reviewed=new HashSet<Person>();
            var accepted=new List<(Person Actor,Person? Target,NetworkMoment Moment)>();
            foreach (var note in notes)
            {
                if (note.Chapter!=0 && note.Chapter!=chapter || Resolve(chapter,note.Actor) is not {} actor ||
                    !positions.ContainsKey(actor) || !paragraph.Text.Contains(note.Source.Quote,StringComparison.Ordinal)) continue;
                var target=note.Target==null ? null : Resolve(chapter,note.Target);
                if (note.Target!=null && (target==null || actor==target || !positions.ContainsKey(target))) continue;
                var moment=new NetworkMoment(chapter,note.Source,note.Kind,actor.Name,target?.Name,note.Interpretation);
                accepted.Add((actor,target,moment));
                if (note.Reviewed) reviewed.Add(actor);
            }

            NetworkMoment Mention(int start,string kind)
            {
                var text=paragraph.Text;
                if (text.Length>240)
                {
                    int left=Math.Clamp(start-60,0,text.Length-240);
                    if (char.IsLowSurrogate(text[left])) left++;
                    int right=Math.Min(left+240,text.Length);
                    if (char.IsHighSurrogate(text[right-1])) right--;
                    text=text[left..right];
                }
                return new(chapter,new(paragraph.Id,text.Trim()),kind);
            }

            foreach (var (person,start) in positions)
                person.Record(Mention(start,"Mention"),reviewed.Contains(person),section);
            var ordered=positions.Keys.OrderBy(p=>p.Index).ToArray();
            if (ordered.Length>12) skipped++;
            else
            {
                for (int i=0;i<ordered.Length;i++)
                for (int j=i+1;j<ordered.Length;j++)
                {
                    var x=ordered[i];
                    var y=ordered[j];
                    if (!pairs.TryGetValue((x.Index,y.Index),out var pair))
                    {
                        if (!participants.DistinctPeople(chapter,x.RoleId,y.RoleId)) continue;
                        pair=new(x,y,new());
                        pairs.Add((x.Index,y.Index),pair);
                        x.Partners++;
                        y.Partners++;
                    }
                    pair.History.Visit(Mention(Math.Min(positions[x],positions[y]),"Co-mention"));
                }
            }
            Group? group=null;
            if (ordered.Length is >=3 and <=6 && ordered.All(x=>ordered.All(y=>x==y ||
                pairs.ContainsKey((Math.Min(x.Index,y.Index),Math.Max(x.Index,y.Index))))))
            {
                var key=string.Join(",",ordered.Select(p=>p.Index));
                if (!groups.TryGetValue(key,out group)) groups.Add(key,group=new(ordered,new()));
                group.History.Visit(Mention(positions.Values.Min(),"Co-mention"));
                // A reviewed conflict belongs to the passage. No one in
                // the group is assigned a side on the strength of a name.
                foreach (var finding in conflicts?[paragraph.Id] ?? [])
                {
                    var cited=new Dictionary<Person,int>();
                    Scan(chapter,finding.Later.Quote,cited,token);
                    if (ordered.All(cited.ContainsKey))
                        group.History.Review(new(chapter,finding.Later,"Reviewed conflict in this passage",
                            Interpretation:finding.Interpretation));
                }
            }
            foreach (var (actor,target,moment) in accepted)
            {
                actor.History.Review(moment);
                if (target==null) continue;
                if (pairs.TryGetValue((Math.Min(actor.Index,target.Index),Math.Max(actor.Index,target.Index)),out var pair))
                    pair.History.Review(moment);
                group?.History.Review(moment);
            }
        }

        internal CastNetworkReport Report(int chapters)
        {
            var ranked=people.Values.Where(p=>p.History.Chapters!=0)
                .OrderByDescending(p=>p.History.Chapters).ThenByDescending(p=>p.Partners)
                .ThenBy(p=>p.RoleId,StringComparer.Ordinal).ToArray();
            var needs=ranked.Where(p=>p.Gap!=null).OrderBy(p=>p.Reviewed).ToArray();
            // One opportunity per person before a second passage for anyone.
            var focus=needs.Take(48).SelectMany(p=>p.Focus().Select((f,i)=>(f,i)))
                .OrderBy(x=>x.i).Select(x=>x.f).Take(48).ToArray();
            var recurring=groups.Values.Where(g=>g.History.Chapters>=2).ToArray();
            var comparisons=pairs.Values.OrderByDescending(p=>p.History.Directed)
                .ThenByDescending(p=>p.History.Chapters).ThenByDescending(p=>p.History.Paragraphs)
                .Take(256).Select(p=>new NetworkPair(p.Left.Name,p.Right.Name,p.History.Chapters,
                    p.History.Paragraphs,p.History.Sample())).ToArray();
            var sets=recurring.OrderByDescending(g=>g.History.Directed).ThenByDescending(g=>g.History.Chapters)
                .Take(64).Select(g=>new NetworkGroup(g.People.Select(p=>p.Name).ToArray(),
                    g.History.Chapters,g.History.Paragraphs,g.History.Sample())).ToArray();
            return new(chapters,paragraphs,ranked.Length,ranked.Count(p=>p.History.Chapters>=2),
                pairs.Count,pairs.Values.Count(p=>p.History.Directed),recurring.Length,needs.Length,skipped,
                ranked.Take(256).Select(p=>p.Row()).ToArray(),comparisons,sets,focus);
        }
    }
}
