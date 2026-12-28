using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal static partial class LiterarySignals
{
    internal static readonly IReadOnlyDictionary<string,string> Dimensions=LiterarySpecialists.ThemeAreas
        .Concat([("interpretation","Editorial focus"),("expression","Voice and pacing"),("feeling","Emotion"),
            ("violence","Violence"),("attention","Sensory evidence"),("attachment","Affection")])
        .ToDictionary(t=>t.Item1,t=>t.Item2,StringComparer.Ordinal);

    private static readonly ILookup<string,string> Vocabulary=LiterarySpecialists.SearchTerms()
        .ToLookup(t=>t.Term,t=>t.Id,StringComparer.OrdinalIgnoreCase);

    private static string Dimension(string kind)=>kind switch
    {
        "psychology" or "reflection" or "aftermath" or "memory"=>"adaptation",
        "emotion"=>"feeling","affection"=>"attachment","intimacy"=>"intimacy",
        "physical" or "material"=>"embodiment","sensory" or "association"=>"attention",
        "symbolism"=>"symbolism",_=>"expression"
    };

    internal static void Opening(Scene scene,List<LiteraryMark> marks)
    {
        foreach (var t in scene.Treatments ?? [])
            marks.Add(new(Dimension(t.Kind),LiteraryOrigin.Authored,
                $"{LiteraryTreatment.Kinds[t.Kind]} · level {t.Level}"+(t.AfterAction!=null ? " · after a decision" :
                    t.Earlier==null ? "" : " · requires an earlier decision"),t.Cue));
        if (scene.ContentNotice is {} notice)
        {
            if (notice.SexualContent>0) marks.Add(new("intimacy",LiteraryOrigin.Authored,
                $"Sexual content notice · level {notice.SexualContent}",notice.Text));
            if (notice.Violence>0) marks.Add(new("violence",LiteraryOrigin.Authored,
                $"Violence notice · level {notice.Violence}",notice.Text));
        }
        if (scene.Direction is {} style)
        {
            foreach (var (key,value) in style.Techniques)
            {
                var area=(key,value) switch
                {
                    ("tradition","consensual power exchange")=>"dominance",
                    ("tradition","adult romance" or "erotic fiction")=>"intimacy",
                    ("tradition","material study") or ("material","foreground")=>"embodiment",
                    ("material","recurring motif")=>"symbolism",("sensory",_)=>"attention",
                    ("judgment",_)=>"vice",("phase","aftermath" or "long-term change") or ("psychology",_)=>"adaptation",
                    _=>"expression"
                };
                var kind=(key,value) switch
                {
                    ("phase","immediate response" or "aftermath" or "long-term change")=>"aftermath",
                    ("phase","anticipation") or ("anticipation",_)=>"pace",
                    ("sensory","detailed")=>"sensory",("psychology","interior" or "conflicting feelings")=>"psychology",
                    ("material","foreground")=>"material",("material","recurring motif")=>"symbolism",
                    ("dialogue","conversation-led")=>"dialogue",("intensity","intense")=>"emotion",
                    ("tradition","gothic fiction" or "domestic suspense")=>"atmosphere",
                    _=>null
                };
                marks.Add(new(area,LiteraryOrigin.Authored,$"Technique · {key} · {value}",style.Cue,ReviewKind:kind));
            }
        }
        foreach (var item in scene.World?.Body?.Wardrobe ?? [])
            Article(item,null,marks,false,null);
        foreach (var cue in scene.LiteraryCues.Where(c=>c.Kind is "motive" or "relationship" or "belief" or "promise"))
            marks.Add(new(cue.Kind is "belief" or "motive" ? "adaptation" : "boundaries",
                LiteraryOrigin.Authored,"Published cue · "+cue.Kind,cue.Quote));
        if (scene.Actions.Any(a=>a.EmotionalEffect!=null))
            marks.Add(new("feeling",LiteraryOrigin.Authored,"A decision carries an emotional consequence",null));
        if (scene.ViewpointId!=FullBookCompiler.BaselineId && ExpansionAssessment.HasExchange(scene))
        {
            // A response after an attributed conversation can be reviewed
            // without treating the exchange as permission or adding dialogue.
            int after=scene.Speech.Max(line=>line.Start+line.Length);
            var tail=scene.Passage.AsSpan(after).TrimStart();
            int stop=tail.IndexOf("\n\n");
            if (stop>=0) tail=tail[..stop];
            if (tail.Length is >=6 and <=240)
            {
                var cue=tail.ToString();
                if (!SpeechAttribution.QuotationRanges(cue).Any() && LiteraryTreatment.Insertion(scene.Passage,cue).HasValue)
                    marks.Add(new("expression",LiteraryOrigin.Authored,"Narration after an attributed exchange",
                        cue,ReviewKind:"dialogue"));
            }
        }
    }

    internal static void Article(Wearable item,string? use,List<LiteraryMark> marks,bool unlinked,string? sense)
    {
        var origin=use==null ? LiteraryOrigin.Authored : LiteraryOrigin.Proposal;
        var label=use==null ? item.Name : $"{item.Name} · {use}";
        marks.Add(new("embodiment",origin,label,item.Evidence,unlinked ? null : "Article name · "+item.Name,"material"));
        if (!string.IsNullOrWhiteSpace(item.Category))
            marks.Add(new("embodiment",origin,"Article category · "+item.Category,item.Evidence,"Category · "+item.Category));
        if (!string.IsNullOrWhiteSpace(item.Material))
            marks.Add(new("embodiment",origin,"Material · "+item.Material,item.Evidence,"Material · "+item.Material));
        if (item.Sound!=null || item.Sensations?.Count>0 || sense!=null)
            marks.Add(new("attention",origin,sense!=null ? $"Sensory cue · {sense}" :
                item.Sound!=null ? "Authored sound" : "Physical sensation",item.Evidence,ReviewKind:"sensory"));
        if (item.Association!=null)
            marks.Add(new("attention",origin,"Viewpoint association",item.Evidence,ReviewKind:"association"));
    }

    internal static void Participation(ParticipationDecision step,List<LiteraryMark> marks)
    {
        marks.Add(new("boundaries",LiteraryOrigin.Authored,$"{step.Scope.Activity} · {step.Kind}",step.Evidence));
        if (step.Roles is {} roles)
        {
            marks.Add(new("dominance",LiteraryOrigin.Authored,"Negotiated roles",step.Evidence));
            if (roles.Intimate) marks.Add(new("intimacy",LiteraryOrigin.Authored,"Intimate scope",step.PartnerEvidence));
        }
        if (step.Kind is "pressured" or "imposed" or "ignored")
            marks.Add(new("authority",LiteraryOrigin.Authored,"Pressure or a disregarded boundary",step.Evidence));
    }

    internal static void Relationship(CastRelationship relationship,List<LiteraryMark> marks)
    {
        if (relationship.ConflictingRegisterEntry!=null || relationship.SubjectId==null) return;
        foreach (var (trait,rating) in relationship.Levels.Where(p=>ResponseReview.Strength(p.Value)>0))
        {
            var area=trait switch
            {
                "cruelty" or "sadism" or "desireToInflictPain" or "humiliation"=>"cruelty",
                "femdom" or "domination"=>"dominance","coercion" or "disregard" or "trust"=>"boundaries",
                _=>null
            };
            if (area!=null)
                marks.Add(new(area,LiteraryOrigin.Profile,$"Directed profile · {trait} · {rating}",null));
        }
    }

    [GeneratedRegex(@"[\p{L}\p{M}]+",RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    // Surface words produce a question, never a factual rating, approval
    // or observation in the reading. Retain one exact excerpt per dimension.
    internal static void Wording(string text,List<LiteraryMark> marks,CancellationToken token)
    {
        var seen=new HashSet<string>();
        int examined=0;
        foreach (var word in Words().EnumerateMatches(text))
        {
            if ((++examined&255)==0) token.ThrowIfCancellationRequested();
            if (word.Length is <3 or >48) continue;
            string value=text.Substring(word.Index,word.Length);
            var key=System.Text.Ascii.IsValid(value) ? value : StudioSource.Key(value);
            foreach (var area in Vocabulary[key])
            {
                if (!seen.Add(area)) continue;
                int begin=Math.Max(0,word.Index-54),end=Math.Min(text.Length,word.Index+word.Length+75);
                if (begin>0 && char.IsLowSurrogate(text[begin])) begin--;
                if (end<text.Length && char.IsHighSurrogate(text[end-1])) end++;
                marks.Add(new(area,LiteraryOrigin.Wording,"Word to inspect · "+value,text[begin..end],
                    "Wording · "+value.ToLowerInvariant(),Word:value.ToLowerInvariant()));
            }
        }
    }
}
