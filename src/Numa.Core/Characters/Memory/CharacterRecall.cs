using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class CharacterRecall
{
    // Rank only what this viewpoint actually experienced. In a conversation the other
    // speaker can use shared lines, without inheriting the viewpoint's private memories.
    public static IEnumerable<string> For(Scene scene, Reading reading, string? request = null, string? conversationWith = null,
        bool inCurrentEncounter = true, int? beforeRevision = null) =>
        Rank(scene, reading, request, conversationWith, inCurrentEncounter, beforeRevision).OrderBy(result => result.Index)
            .Select(result => KnowledgeHistory.Describe(reading,result.Memory));

    internal static IEnumerable<CharacterMemory> Candidates(Scene scene, Reading reading, string? conversationWith, int? beforeRevision) =>
        reading.CharacterMemories.Where(Access(scene, reading, conversationWith, beforeRevision));

    private static Func<CharacterMemory, bool> Access(Scene scene, Reading reading, string? conversationWith, int? beforeRevision)
    {
        // A persistent cast ID is not evidence that these people recognize each
        // other. While either identity is uncertain, share only exchanges since
        // the latest change of identity. The boundary turn itself may contain
        // speech that preceded the change. Personal recall stays independent.
        int UnknownSince(string observer, string subject) =>
            CharacterReality.Identity(reading, observer, subject) is { State: not "recognized" } identity
                ? identity.Revision : -1;
        var after = conversationWith == null ? -1 : Math.Max(UnknownSince(scene.ViewpointId, conversationWith),
            UnknownSince(conversationWith, scene.ViewpointId));
        // A group conversation can leave two independent memories of a third
        // person's words. Match the actual turn, speaker and expression. A blank
        // unfamiliar-speech receipt never qualifies, even after learning later.
        static bool Received(CharacterMemory m) => m.Kind is "heard-from" or "overheard-speech" or "observed-signal";
        var lost=conversationWith==null || reading.Concepts.Count==0 ? null :
            reading.CharacterMemories.Where(m=>m.CharacterId==conversationWith && !ReadingConcepts.Remembered(reading,m))
                .Select(m=>(m.Revision,m.Item)).ToHashSet();
        var shared = conversationWith == null || reading.SocialHistory.Count == 0 ? null :
            reading.CharacterMemories.Where(m=>m.CharacterId == conversationWith && Received(m) &&
                ReadingConcepts.Remembered(reading,m))
                .Select(m=>(m.Revision,m.SubjectId,m.Item)).ToHashSet();
        var corrections = conversationWith != null ? null : reading.CharacterMemories
            .Where(m => m.CharacterId == scene.ViewpointId && m.Kind == "account-correction" && m.Topic != null &&
                m.ReportedBy == null &&
                (beforeRevision == null || m.Revision < beforeRevision) && m.Revision <= reading.Revision &&
                ReadingConcepts.Remembered(reading,m))
            .GroupBy(m => m.Topic!).ToDictionary(g => g.Key, g => g.Max(m => m.Revision));
        var superseded=CorrectionHistory.Excluded(reading,scene.ViewpointId,beforeRevision);
        return m => m.CharacterId == scene.ViewpointId && m.Revision > after && ReadingConcepts.Remembered(reading,m) &&
            !superseded(m) &&
            !(IsAccount(m) && m.Topic != null && corrections?.GetValueOrDefault(m.Topic) > m.Revision) &&
            lost?.Contains((m.Revision,m.Item))!=true && (beforeRevision is null || m.Revision < beforeRevision) && (conversationWith is null ||
            m.SubjectId == conversationWith && m.Kind is "said-to" or "heard-from" or "sent-signal" or "observed-signal" ||
            shared != null && Received(m) && shared.Contains((m.Revision,m.SubjectId,m.Item)));
    }

    internal static IReadOnlyList<(CharacterMemory Memory, int Score, int Index)> Rank(Scene scene, Reading reading,
        string? request, string? conversationWith, bool inCurrentEncounter, int? beforeRevision,
        MemorySalience? salience = null)
    {
        var terms = Words().Matches(request ?? "").Select(m => m.Value).Take(48).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var accessible = Access(scene, reading, conversationWith, beforeRevision);
        IEnumerable<string> Mentions(CharacterMemory m) => Words().Matches(m.Item).Select(w=>w.Value)
            .Where(terms.Contains).Distinct(StringComparer.OrdinalIgnoreCase);
        // A rare name or object should outweigh routine words shared by many lines.
        // Count only this person's accessible conversations, independently of language.
        var frequency = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var associations = new Dictionary<string,int>(StringComparer.Ordinal);
        static IEnumerable<string> Keys(CharacterMemory m)
        {
            if (m.Topic is { Length:>0 } topic) yield return "topic/"+topic;
            if (m.ItemId is { } item) yield return "item/"+item;
            if (m.EventId is { } cause) yield return "event/"+cause;
            if (m.Fixture is { } fixture) yield return "fixture/"+fixture;
            if (m.TriggerActionId is { } action) yield return m.SceneId+"/"+action;
        }
        var accessibleCount = 0;
        if (terms.Count>0)
            foreach (var m in reading.CharacterMemories.Where(accessible))
            {
                accessibleCount++;
                var hits=0;
                foreach (var word in Mentions(m)) { frequency[word]=frequency.GetValueOrDefault(word)+1;hits++; }
                if (hits==0) continue;
                foreach (var k in Keys(m))
                    if (associations.Count<1024 || associations.ContainsKey(k))
                        associations[k]=Math.Max(associations.GetValueOrDefault(k),Math.Min(hits,3));
            }
        // Follow one more link through a shared topic, event, fixture or object.
        // Expand only from records already available to this exact audience.
        if (associations.Count!=0)
        {
            var indirect=new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in reading.CharacterMemories.Where(accessible))
            {
                if (!Keys(m).Any(associations.ContainsKey)) continue;
                foreach (var k in Keys(m)) if (indirect.Count<1024) indirect.Add(k);
            }
            foreach (var k in indirect) associations.TryAdd(k,0);
        }
        var nearby = inCurrentEncounter ? scene.People.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal) : [];
        if (conversationWith == null)
            salience ??= new MemorySalience(reading, scene.ViewpointId, beforeRevision: beforeRevision);
        var best = new List<(CharacterMemory Memory, int Score, int Index)>();
        for (var i = reading.CharacterMemories.Count-1; i>=0; i--)
        {
            var m = reading.CharacterMemories[i];
            if (!accessible(m)) continue;
            int strength = salience?.Strength(m) ?? 12;
            if (strength <= 0 && !IsAccount(m)) continue;
            var score = (nearby.Contains(m.SubjectId) ? 4 : 0) + (m.SceneId==scene.Id ? 2 : 0) +
                Math.Clamp((strength - 12) / 3, -4, 6);
            if (m.Kind is "emotional-encounter" or "noticed-attempt" or "loaned-item") score++;
            if (associations.Count!=0)
                score+=Keys(m).Select(k=>associations.TryGetValue(k,out int n) ? 8+n*4 : 0).DefaultIfEmpty().Max();
            if (terms.Count>0)
                score += Mentions(m).Select(w=>(int)(6*Math.Log2(1.0*accessibleCount/frequency[w])))
                    .OrderDescending().Take(3).Sum();
            if (best.Count==8 && score<=best[^1].Score || best.Any(b=>b.Memory.SubjectId==m.SubjectId &&
                b.Memory.Kind==m.Kind && b.Memory.Item==m.Item)) continue;
            int position=best.FindIndex(b=>b.Score<score);
            if (position<0) best.Add((m,score,i)); else best.Insert(position,(m,score,i));
            if (best.Count>8) best.RemoveAt(8);
        }
        return best;
    }

    [GeneratedRegex(@"[\p{L}\p{Nd}]{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
