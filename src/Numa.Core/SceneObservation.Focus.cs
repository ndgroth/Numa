using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class SceneObservation
{
    private sealed record Focus(string Target,string? Detail,bool French);
    private sealed record Description(string Name,string Excerpt);

    // Keep the entire request in this grammar. Never salvage just a few words
    // from a denied, conditional, instrumental or multi-action instruction.
    [GeneratedRegex(@"^(?:(?:please|let me|i(?: would like to| want to| try to| am)?|i'd like to|can i|could i)\s+)?(?:(?:carefully|closely|more closely)\s+)?(?:look(?:ing)?(?: closely| carefully)? (?:at|over)|take a (?:closer |careful |good )?look at|study(?:ing)?|inspect(?:ing)?|observ(?:e|ing)|watch(?:ing)?|examin(?:e|ing)|investigat(?:e|ing)|check(?:ing)?|what (?:do|can) i (?:see|notice) (?:on|about))\s+(?<object>.+?)(?:\s+(?:very |more )?(?:closely|carefully|in detail|again))?$",RegexOptions.CultureInvariant)]
    private static partial Regex EnglishFocus();

    [GeneratedRegex(@"^(?:(?:je(?: veux| voudrais| souhaite)?|puis-je|j'aimerais)\s+|j')?(?:regard(?:e|er|ez)|inspect(?:e|er|ez)|observ(?:e|er|ez)|examin(?:e|er|ez)|(?:é|e)tudi(?:e|er|ez)|scrut(?:e|er|ez)|guett(?:e|er|ez)|v(?:é|e)rifi(?:e|er|ez)|analys(?:e|er|ez)|(?:jette|jeter) un (?:coup d'œil|coup d'oeil) (?:sur|à)|que (?:vois-je|puis-je voir) sur)(?: attentivement| soigneusement| de près)?\s+(?<object>.+?)(?:\s+(?:attentivement|soigneusement|de (?:plus )?près|en détail|à nouveau))?$",RegexOptions.CultureInvariant)]
    private static partial Regex FrenchFocus();

    [GeneratedRegex(@"^(?:(?:the|an?|this|that|these|those|le|la|les|un|une|des|ce|cet|cette|ces)\s+|l')",RegexOptions.CultureInvariant)]
    private static partial Regex Determiner();

    [GeneratedRegex(@"^[\p{L}\p{M}][\p{L}\p{M}\p{Nd}]*(?:[ '’-][\p{L}\p{M}\p{Nd}]+){0,11}$",RegexOptions.CultureInvariant)]
    private static partial Regex Phrase();

    [GeneratedRegex(@"\b(?:not|no|never|don't|cannot|without|instead|except|if|and|or|then|also|while|before|after|please|with|using|under|behind|inside|through|hidden|unseen|secret|invisible|possible|imaginary|pretend|imagine|else|anything|nothing|something|everything|it|them|him|her|this|that|there|here|around|ne|pas|jamais|sans|sauf|surtout|si|et|ou|puis|ensuite|avec|sous|derrière|caché\p{L}*|invisible\p{L}*|ailleurs|rien|ça|lui|tout|tous|toutes|ceci|cela|ici)\b",RegexOptions.CultureInvariant)]
    private static partial Regex Unsupported();

    private static Focus? ParseFocus(string request)
    {
        if (request.Length>180 || request.Any(char.IsControl)) return null;
        var text = request.Trim().TrimEnd('.', '?', '!').Trim().Replace('’','\'').ToLowerInvariant();
        var match=EnglishFocus().Match(text);
        var french=!match.Success;
        if (french) match=FrenchFocus().Match(text);
        if (!match.Success) return null;
        var target=match.Groups["object"].Value;
        var separator=french ? " à la recherche de " : " for ";
        var split=target.IndexOf(separator,StringComparison.Ordinal);
        string? detail=null;
        if (split>0)
        {
            detail=Determiner().Replace(target[(split+separator.Length)..],"");
            target=target[..split];
        }
        target=Determiner().Replace(target,"");
        static bool Noun(string phrase) => phrase.Length is >=2 and <=80 && Phrase().IsMatch(phrase) &&
            !Unsupported().IsMatch(phrase) && !FunctionWord(Key(phrase));
        return Noun(target) && (detail==null || Noun(detail)) ? new(target,detail,french) : null;
    }

    private static string Key(string value) => string.Concat(value.Replace('’','\'').ToLowerInvariant()
        .Normalize(NormalizationForm.FormD).Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark));

    private static bool SameTarget(string target,string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var key=Key(Determiner().Replace(name.ToLowerInvariant().Replace('’','\''),""));
        return key==target || key.EndsWith(" "+target,StringComparison.Ordinal) ||
            target.EndsWith(" "+key,StringComparison.Ordinal) || key.StartsWith(target+" ",StringComparison.Ordinal) ||
            target.StartsWith(key+" ",StringComparison.Ordinal);
    }

    // A purpose or owner in the request can be uncertain even when the object
    // itself is plainly visible. Only offer the exact supported inspection.
    public static ClarificationNeeded? SuggestInspection(BookEdition book,WorldGuide guide,Reading state,
        string request,string? visible,IReadOnlyList<StoryAction> allowed)
    {
        if(request.Length is 0 or >180 || visible is not {Length:>0 and <=24000} ||
            book.FindScene(state.SceneId)?.At(state) is not {} scene || !ReaderIntentions.Available(scene,state) ||
            ReaderIntentions.Freedom(state)==NarrativeFreedom.Faithful || !WorldRules.CanSense(scene,scene.ViewpointId,"sight") ||
            ParseFocus(request) is not {} focus)return null;
        var target=focus.Target;
        var owner=target.IndexOf("'s ",StringComparison.Ordinal);
        if(focus.Detail!=null)
        {
            if(target.EndsWith(" closely",StringComparison.Ordinal))target=target[..^8].TrimEnd();
        }
        else if(!focus.French && owner>0 && target[..owner].Split(' ') is {Length:<=2} words &&
            words.All(w=>!Boundary(w) && !FunctionWord(w)))target=target[(owner+3)..];
        else return null;
        var plain=focus with {Target=target,Detail=null};
        if(target.Length<2 || FunctionWord(Key(target)) || !Accessible(scene,state,plain) ||
            FindDescriptions(scene,visible,plain).Select(d=>d.Name).DistinctBy(Key).Take(2).ToArray() is not [var subject] ||
            Key(subject)!=Key(target) || CharacterReality.Concealed(scene,state,subject))return null;

        var message=focus.French ? "Seul cet élément est visible. Voulez-vous l’examiner ?" :
            "I can verify the object but not every detail. Choose an inspection?";
        var command=focus.French ? "Examiner "+subject : "Examine "+subject;
        var labels=allowed.Take(64).Where(a=>a.Label.Length<=160 && StoryEngine.MatchAction(allowed,a.Label)==a.Id &&
            CommandPhrasing.Parse(a.Label,false) is {Verb:"read" or "lire" or "inspect" or "examiner"} &&
            a.Aliases.Append(a.Label).Any(s=>ParseFocus(s) is { Detail:null } f && Key(f.Target)==Key(target)))
            .Select(a=>a.Label).Distinct().Take(StoryEngine.MaximumSuggestions).ToArray();
        if(labels.Length>0)return new(labels,message);
        if(focus.Detail!=null && ObserveDetail(book,guide,scene,state,visible,plain,suggest:false)!=null)
            return new([command],message);
        return null;
    }

    private static bool Accessible(Scene scene,Reading state,Focus focus)
    {
        var target=Key(focus.Target);
        bool Same(string? name) => SameTarget(target,name);
        if (scene.World?.OutOfReach.Any(id=>scene.InitialPlacements.Any(i=>i.Id==id && Same(i.Name)) ||
                scene.Possessions.Any(i=>i.Id==id && Same(i.Name)))==true ||
            state.PersonalItems.Any(i=>Same(i.Name) && (i.Consumed || i.Container!=null ||
                !IncidentalActions.VisibleInScene(scene,i) || i.Placement is { Preposition:"in" }))) return false;
        if (focus.Detail==null)
        {
            var matches=IncidentalActions.SurfaceObjects(scene,state).Where(i=>Same(i.Name)).Select(i=>i.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
            if (matches.Length>1 && matches.All(name=>Key(name)!=target))
                throw new ClarificationNeeded(matches.Select(name=>"Examine "+name).ToArray());
        }
        return true;
    }

    private static (StoryAction Action,Reading State)? ObserveDetail(BookEdition book,WorldGuide guide,Scene scene,
        Reading state,string? visible,Focus focus,bool source=false,bool suggest=true)
    {
        if (!source && !ReaderIntentions.Available(scene,state) || ReaderIntentions.Freedom(state)==NarrativeFreedom.Faithful) return null;
        visible ??= SceneContinuity.Passage(scene,state);
        if (string.IsNullOrWhiteSpace(visible) || visible.Length>(source ? 64000 : 24000)) return null;
        string target=Key(focus.Target);
        bool Same(string? name) => SameTarget(target,name);

        // A visible word alone does not supersede a prepared inspection,
        // restricted guide entry, changed location or a closed container.
        bool Reserved(string label) => ParseFocus(label) is { } inspection && Same(inspection.Target);
        if (scene.Actions.Concat(book.Rules.Where(r=>r.AppliesTo(scene)).Select(r=>r.Action))
            .Any(a=>Reserved(a.Label) || a.Aliases.Any(Reserved))) return null;
        var entries=guide.EntriesAt(scene.Id).Where(e=>Same(e.Name) || Same(e.InspectAs) ||
            e.InspectAliases.Any(alias=>Same(alias) || Reserved(alias))).ToArray();
        if (entries.Length>1 || entries.Length!=0 && (entries.Any(e=>e.InspectAs!=null) ||
            entries.Except(guide.VisibleIn(book,scene,state)).Any())) return null;
        ItemContinuity? physical=null;
        Description[] Evidence(Focus detail) => FindDescriptions(scene,visible,detail)
            .Where(d=>!CharacterReality.Concealed(scene,state,d.Excerpt) &&
                PassageSafety.Check(book,scene,state,d.Excerpt,visiblePassage:"",
                    items:physical ??= ItemContinuity.For(scene,state,visible,true,style:book.NarrativeStyle))==null)
            .DistinctBy(d=>Key(d.Name)).Take(4).ToArray();
        var evidence=Evidence(focus);
        // A visible object does not establish its owner. Only offer the
        // visible name, preserving each adjective and requiring confirmation.
        var split=focus.Target.IndexOf("'s ",StringComparison.Ordinal);
        if (evidence.Length==0 && !focus.French && focus.Detail==null && split>0 &&
            focus.Target[..split].Split(' ') is { Length:<=2 } owner && owner.All(w=>!Boundary(w) && !FunctionWord(w)) &&
            focus.Target[(split+3)..] is { Length:>1 } plain && !FunctionWord(Key(plain)))
        {
            var candidate=focus with { Target=plain };
            if (Accessible(scene,state,candidate) && Evidence(candidate) is [{ } item] && Key(item.Name)==Key(plain))
                throw new ClarificationNeeded(["Examine "+item.Name],"I can see the object, but I cannot verify its owner. Examine this one?");
        }
        if (evidence.Length==0)
        {
            // A shared movement or related word form is a cue for a question,
            // never a sufficient basis for choosing another object silently.
            if (suggest && RelatedSubject(visible,focus) is {} subject &&
                ParseFocus("Examine "+subject) is {} candidate && Accessible(scene,state,candidate))
            {
                (StoryAction Action,Reading State)? offered;
                try { offered=ObserveDetail(book,guide,scene,state,visible,candidate,source,suggest:false); }
                catch(ClarificationNeeded) { return null; }
                if(offered is {} answer)
                    throw new ClarificationNeeded([answer.Action.Label],
                        "I can’t verify that exact description. Examine this visible detail instead?");
            }
            return null;
        }
        if (evidence.Length>1)
        {
            var secondary=focus.Detail==null ? "" : (focus.French ? " à la recherche de " : " for ")+focus.Detail;
            var options=evidence.Select(d=>d.Name).Where(name=>Key(name)!=target)
                .Select(name=>(focus.French ? "Examiner " : "Examine ")+name+secondary).ToArray();
            if (options.Length>1) throw new ClarificationNeeded(options);
            return null;
        }
        var excerpt=evidence[0].Excerpt;
        var name=evidence[0].Name;
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{scene.Id}\0{scene.ViewpointId}\0{name}\0{excerpt}")));
        var prior=state.Studies.FindLast(s=>s.Key==key && s.SceneId==scene.Id && s.ActorId==scene.ViewpointId &&
            (!source || s.Interpretation==null));
        var study=prior ?? new(state.Revision+1,scene.Id,scene.ViewpointId,key,name,"passage",excerpt,null);
        return source ? WorldStudy.Cite(book,state,study,visible,focus.French) : WorldStudy.Record(book,state,study,focus.French);
    }
}
