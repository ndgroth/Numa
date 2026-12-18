using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class SceneObservation
{
    public static (StoryAction Action, Reading State)? TryObserve(BookEdition book, WorldGuide guide, Reading state,
        string request,string? visiblePassage=null)
    {
        if (request.Length is 0 or >600 || request.Any(char.IsControl) || state.Branch!=null ||
            state.BookId!=book.Id || state.Edition!=book.Edition || ReadingWorld.Position(state)>=0) return null;
        var text = request.Trim().TrimEnd('.', '?', '!').TrimEnd().ToLowerInvariant();
        // Only a prepared source intervention can advance its marker and clip
        // the earlier journal entry to the words that were actually read.
        if (book.FindScene(state.SceneId)?.At(state) is not { Ending:false,Interventions.Count:0 } scene) return null;
        if (ReaderIntentions.Available(scene,state) && ReaderIntentions.Freedom(state)!=NarrativeFreedom.Faithful &&
            PersonalInventory(book,scene,state,text) is { } inventory) return inventory;
        if (text.StartsWith("i ",StringComparison.Ordinal)) text = text[2..].TrimStart();
        var sense = scene.World == null ? null : text switch
        {
            "listen" or "listen carefully" or "listen closely" or "what can i hear" or "what do i hear" => "hearing",
            "écoute" or "écouter" or "écouter attentivement" or "écoute attentivement" or
                "j'écoute" or "j’écoute" or "j'écoute attentivement" or "j’écoute attentivement" or "que puis-je entendre" or
                "qu’est-ce que j’entends" or "qu'est-ce que j'entends" or "que dois-je entendre" or "que puis-je écouter" => "hearing",
            "sniff" or "smell" or "what can i smell" or "what do i smell" or "sentir l’air" or "sentir l'air" or
                "je hume l’air" or "je hume l'air" or "quelles odeurs puis-je distinguer" => "smell",
            "what can i feel" or "que puis-je sentir au toucher" => "touch",
            _ => scene.World.Perceptions.Select(c=>c.Sense).FirstOrDefault(s =>
                text.Equals($"use {s}",StringComparison.OrdinalIgnoreCase) || text.Equals($"utiliser {s}",StringComparison.OrdinalIgnoreCase))
        };
        var anySense=text is "what do i notice" or "que puis-je percevoir" or "qu’est-ce que je remarque" or "qu'est-ce que je remarque";
        var survey = anySense || text is "look around" or "look around me" or "look around the room" or "take a look around" or
            "what can i see" or "what do i see" or "inspect around me" or "survey my surroundings" or "inspect the surroundings";
        var frenchSurvey = text is "regarder autour de moi" or "je regarde autour de moi" or "observer les environs" or
            "j’observe les environs" or "j'observe les environs" or "que puis-je voir" or "que vois-je" or "que puis-je percevoir" or
            "qu’est-ce que je remarque" or "qu'est-ce que je remarque";
        if (frenchSurvey && ReaderIntentions.Available(scene,state)) survey=true;
        var focus = !survey && sense==null && ReaderIntentions.Available(scene,state) ? ParseFocus(request) : null;
        var target = InspectionTarget(text) ?? (focus is { Detail:null } ? focus.Target : null);
        if (!survey && target is null && sense == null && focus==null) return null;
        var requested = sense ?? (anySense ? null : "sight");
        if (requested != null && !WorldRules.CanSense(scene,scene.ViewpointId,requested))
            throw new InvalidOperationException("That sense is unavailable here. Try asking what you notice.");
        var visible = guide.VisibleIn(book, scene, state);
        string passage;
        string label;
        string? recalled = null;
        bool locationBound = false;
        if (sense != null)
        {
            var cues = WorldRules.Observations(scene,state,sense).Take(4).ToArray();
            if (cues.Length == 0 && scene.World!.Perceptions.Any(c=>c.Sense.Equals(sense,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("The current conditions obscure that observation.");
            if (cues.Length == 0) return null;
            passage = recalled = string.Join(" ",cues);
            label = sense=="hearing" && text.Contains("écout",StringComparison.Ordinal) ? "Écouter" : $"Use {sense}";
        }
        else if (survey)
        {
            var visual = WorldRules.CanSense(scene,scene.ViewpointId,"sight")
                ? SceneContinuity.VisibleConditions(book,scene,state).Concat(visible.Select(entry => entry.Description)) : [];
            var details = WorldRules.Observations(scene,state,requested).Concat(visual).Distinct().ToArray();
            if (details.Length==0 && !WorldRules.CanSense(scene,scene.ViewpointId,"sight")) return null;
            var previousLooks = state.Turns.Count(turn => turn.FromSceneId == scene.Id && turn.ActionId == "survey-scene");
            var skip = details.Length == 0 ? 0 : (int)(3L * previousLooks % details.Length);
            passage = details.Length == 0 ? SceneContinuity.Passage(scene,state) :
                string.Join("\n\n", details.Skip(skip).Concat(details.Take(skip)).Take(3));
            var placed = IncidentalActions.DescribePlacements(scene,state,french:frenchSurvey).ToArray();
            if (placed.Length > 0) passage += "\n\n" + string.Join(" ", placed);
            label = frenchSurvey ? "Regarder autour de moi" : requested == null && scene.World != null ? "Notice the surroundings" : "Look around";
        }
        else
        {
            // An authored inspection keeps its own conditions, discoveries and consequences.
            if (focus!=null && !Accessible(scene,state,focus)) return null;
            if (target==null)
                return ObserveDetail(book,guide,scene,state,visiblePassage,focus!);
            var french=focus?.French==true || PlacementQuery().Match(text).Groups["fr"].Success;
            var matches = visible.Where(e => string.Equals(WithoutArticle(e.Name), target, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            var inside = LooksInside(text);
            var placed = IncidentalActions.DescribePlacements(scene,state,target,inside,french:french).ToArray();
            locationBound = placed.Length != 0;
            var description = matches is [{ InspectAs: null } detail] ? detail.Description : null;
            if (description is null && placed.Length == 0)
                return focus==null ? null : ObserveDetail(book,guide,scene,state,visiblePassage,focus);
            passage = string.Join(" ", placed.Prepend(description).OfType<string>());
            recalled = string.Join(" ", IncidentalActions.DescribePlacements(scene,state,target,inside,remembered:true,french:french).Prepend(description).OfType<string>());
            label = french ? $"Examiner {target}" : $"Examine {target}";
        }
        var action = new StoryAction { Id = survey ? "survey-scene" : "observe-surroundings", Label = label, Passage = passage };
        var next = StoryEngine.ApplyResolved(book, state, action);
        if (recalled is not null && !next.CharacterMemories.Any(m => m.CharacterId == scene.ViewpointId &&
            m.Kind == "observed-detail" && m.Item == recalled && KnowledgeHistory.Current(next,m)))
        {
            var memory = new CharacterMemory(scene.ViewpointId, scene.ViewpointId, "observed-detail", recalled, scene.Id, next.Revision)
                { LocationBound = book.FormatVersion >= 18 && locationBound, ObservedAt = book.FormatVersion >= 18 ? next.Minute : null };
            next = next with { CharacterMemories = [.. next.CharacterMemories, memory] };
        }
        return (action, next);
    }

    public static string? InspectionTarget(string request)
    {
        var text = request.Trim().TrimEnd('.', '?', '!').TrimEnd().ToLowerInvariant();
        var query=PlacementQuery().Match(text);
        if (query.Success) return query.Groups["target"].Value;
        var prefix = new[] { "look at ", "inspect inside ", "inspect ", "examine ", "find ", "look for ", "look in ", "look inside ", "look on " }
            .FirstOrDefault(p => text.StartsWith(p, StringComparison.Ordinal));
        return prefix is null ? null : WithoutArticle(text[prefix.Length..]);
    }

    public static bool LooksInside(string request) =>
        PlacementQuery().Match(request.Trim().TrimEnd('.','?','!').TrimEnd()).Groups["inside"].Success;

    [GeneratedRegex(@"^(?:(?:i )?(?:look|inspect|check|what is|what['’]s|what can i see) (?:(?<inside>in|inside)|on) (?:the )?|(?<fr>(?:(?:je )?regard(?:er|e|ez)|inspecter|que vois-je|qu['’]y a-t-il|que trouve-t-on) (?:(?<inside>dans|à l['’]intérieur de)|sur) (?:(?:le|la|les) |l['’])?))(?<target>[\p{L}\p{N}'’ -]{1,60})$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlacementQuery();

    [GeneratedRegex(@"^(?:(?:(?:what['’]s|what is|what do i have) in|(?:i )?(?:look|check|inspect) (?:in|inside)) my |(?<fr>(?:qu['’]y a-t-il|qu['’]est-ce que j['’]ai|qu['’]ai-je|(?:je )?regard(?:er|e|ez)) dans (?:ma|mon|mes) ))(?<container>[\p{L}\p{N}'’ -]{1,60})$",RegexOptions.CultureInvariant)]
    private static partial Regex StorageQuery();

    public static IEnumerable<string> VisibleInventory(Scene scene, Reading state) =>
        scene.Id == state.SceneId && ReaderIntentions.Available(scene,state) &&
        ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful
            ? InventoryLines(scene.At(state),state,null) : [];

    private static IEnumerable<string> InventoryLines(Scene scene, Reading state, string? container) =>
        state.PersonalItems.Where(i => !i.Consumed && i.HolderId == scene.ViewpointId && i.Placement == null &&
            (i.Container == null || scene.Capabilities?.CanUseStorage != false) &&
            (container == null || string.Equals(i.Container,container,StringComparison.OrdinalIgnoreCase)))
            .OrderBy(i => i.Container,StringComparer.Ordinal).ThenBy(i => i.Name,StringComparer.Ordinal).Take(40)
            .Select(i => i.Container != null ? $"{i.Container} · {i.Name}" : i.Name);

    private static (StoryAction Action,Reading State)? PersonalInventory(BookEdition book,Scene scene,Reading state,string text)
    {
        var query=StorageQuery().Match(text);
        var french=query.Groups["fr"].Success || text is "qu’est-ce que je transporte" or "qu'est-ce que je transporte" or
            "qu'ai-je sur moi" or "qu’ai-je sur moi" or "faire l’inventaire" or "faire l'inventaire" or "vérifier mon inventaire";
        if (!query.Success && !french && text is not ("what am i carrying" or "what do i have on me" or
            "check my inventory" or "i check my inventory" or "inspect my belongings" or "what's in my inventory")) return null;
        var storage=scene.Capabilities?.CanUseStorage!=false;
        if (query.Success && !storage)
            throw new InvalidOperationException("This character cannot use personal storage here.");
        var container=query.Groups["container"].Value;
        var lines=InventoryLines(scene,state,query.Success ? container : null).ToArray();
        if (query.Success && lines.Length==0 && !scene.Containers.Contains(container,StringComparer.OrdinalIgnoreCase)) return null;
        var label=french ? "Vérifier mon inventaire" : "Check my inventory";
        if (query.Success) label+=" · "+container;
        var action=new StoryAction
        {
            Id="observe-surroundings",Label=label,IsReaderControl=true,
            Passage=lines.Length==0 ? french ? "Aucun objet répertorié." : "No recorded items." : string.Join("\n",lines)
        };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    private static string WithoutArticle(string text) => text.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? text[4..] : text;
}
