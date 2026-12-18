using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Evidence is always in the published encounter or one exact choice. The
// dossier carries locators and checksums, never an extra copy of private text.
internal sealed partial class EditionReanalysis(BookEdition source,WorldGuide guide)
{
    internal sealed record Citation(string File,string Scene,string Field,string? ActionId,int Start,int Length,
        string TextSha256,string Feature,string Basis,string Target);
    private sealed record Statement(int Offset,string Text);
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly List<Citation> citations=[];
    private readonly Dictionary<string,FactDefinition> facts=source.Facts.ToDictionary(f=>f.Id,StringComparer.Ordinal);
    private readonly HashSet<string> empty=new(StringComparer.Ordinal);
    private readonly Dictionary<string,int> skipped=new(StringComparer.Ordinal);
    private readonly HashSet<string> changed=new(StringComparer.Ordinal);
    private readonly HashSet<string> sharedNames=source.Scenes.Where(s=>!string.IsNullOrWhiteSpace(s.ViewpointName))
        .GroupBy(s=>s.ViewpointName!.Split(' ')[0],StringComparer.OrdinalIgnoreCase)
        .Where(g=>g.DistinctBy(s=>s.ViewpointId).Skip(1).Any()).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
    private readonly bool hasReservedActions=source.Rules.Any(r=>r.Action.Id.StartsWith("law.",StringComparison.Ordinal));

    private static string Digest(string text)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static string Key(Scene scene,string role,string source)=>"derived-"+Digest($"{scene.Id}\n{role}\n{source}")[..24];

    internal object Report(StoryPackage original,StoryPackage after,int replayed)=>new
    {
        version=2, book=after.Book.Id,method="local",input="published edition",
        sourceEdition=original.Book.Edition,bookSha256=Convert.ToHexString(original.BookDigest.Span),
        worldDigest=Convert.ToHexString(original.WorldDigest.Span),candidate=after.Book.Edition,
        candidateBookSha256=Convert.ToHexString(after.BookDigest.Span),candidateWorldDigest=Convert.ToHexString(after.WorldDigest.Span),
        totalScenes=source.Scenes.Count,enrichedScenes=changed.Count,skipped,verifiedPaths=replayed,
        features=citations.CountBy(e=>e.Feature).ToDictionary(),
        coverage=new
        {
            sensory=after.Book.Scenes.Count(s=>s.World?.Requirements.Any(r=>r.Sense!=null)==true),
            laws=after.Book.Scenes.Count(s=>s.World?.Laws is {Count:>0}),
            character=after.Book.Scenes.Count(s=>s.World?.Reality!=null),
            social=after.Book.Scenes.Count(s=>s.World?.Social!=null),
            body=after.Book.Scenes.Count(s=>s.World?.Body!=null),
            opportunities=after.Book.Scenes.Sum(s=>s.World?.Opportunities?.Count ?? 0),
            contexts=after.Book.Scenes.Sum(s=>s.World?.Contexts?.Count ?? 0),
            episodes=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Episode!=null)),
            documents=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Document!=null)),
            initiatives=after.Book.EventRules.Count(e=>e.Initiative!=null),
            inquiries=after.Book.EventRules.Count(e=>e.Initiative?.Inquiry!=null),
            decisionInquiries=after.Book.EventRules.Count(e=>e.Initiative?.Inquiry?.Decision!=null),
            interruptibleActivities=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Timing?.Activity!=null)),
            inspections=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Inspection!=null)),
            deductionGraphs=after.Book.Scenes.Count(s=>CharacterReality.Requires20(s.World?.Reality)),
            deductions=after.Book.Scenes.Sum(s=>s.World?.Reality?.Deductions.Count ?? 0),
            linkedClues=after.Book.Scenes.Sum(s=>s.World?.Reality?.Impressions.Count(i=>i.CarryFrom!=null) ?? 0),
            evidenceDiscussions=after.Book.Scenes.Sum(s=>s.World?.Reality?.Deductions.Count(d=>d.Discussion?.Persuasion!=null) ?? 0),
            acknowledgementActions=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Message?.Acknowledgement!=null)),
            activeJobOptions=after.Book.EventRules.Count(e=>e.Forecast?.Schedule?.Execution!=null),
            conditionalReplies=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Message?.Replies!=null)),
            calculations=after.Book.Scenes.Sum(s=>s.World?.Reality?.Calculations?.Count ?? 0),
            ranges=after.Book.Scenes.Sum(s=>s.World?.Reality?.Calculations?.Count(c=>c.Left.Range || c.Right.Range) ?? 0),
            investigations=after.Book.Scenes.Sum(s=>s.World?.Reality?.Investigations?.Count ?? 0),
            goalMethods=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Method!=null)),
            searches=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Inspection?.Search!=null)),
            confidences=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Message?.Confidence!=null || a.Discretion!=null)),
            workReviews=after.Book.EventRules.Count(e=>e.Forecast?.Schedule?.Execution?.Rework!=null),
            assertions=after.Book.Scenes.Sum(s=>s.World?.Reality?.Claims?.Sum(c=>c.Assertions.Count) ?? 0),
            observedStates=after.Book.Observations?.Count ?? 0,
            corrections=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Message?.Corrects!=null)),
            scheduledPlans=after.Book.EventRules.Count(e=>e.Forecast?.Schedule!=null),
            answers=after.Book.Scenes.Sum(s=>s.World?.Social?.Conversations.Sum(r=>r.Answers?.Count ?? 0) ?? 0),
            roles=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Team?.Kind=="offer")),
            carriers=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Carrier!=null || a.Message?.CarrierId!=null ||
                a.Message?.AttachmentId!=null || a.Document?.CarrierId!=null)),
            dated=after.Book.Scenes.Sum(s=>s.Actions.Count(a=>a.Account?.ValidForMinutes!=null || a.Message?.ValidForMinutes!=null)),
            capacity=after.Book.Scenes.Count(s=>s.Capabilities!=null),
            routes=after.Book.Scenes.Count(s=>s.World?.Routes.Count>0),
            reach=after.Book.Scenes.Count(s=>s.World?.OutOfReach.Count>0 || s.World?.Requirements.Any(r=>r.ItemId!=null)==true)
        },
        citations, review, comparisons, alternativeChanges, reasoningReview, historyReview
    };

    internal bool Enrich(string file,JsonObject node)
    {
        var scene=source.FindScene(node["id"]!.GetValue<string>())!;
        sceneFiles[scene.Id]=file;
        void Skip(string reason)=>skipped[reason]=skipped.GetValueOrDefault(reason)+1;
        if(scene.Ending || scene.ViewpointId=="source-narrator" || scene.Id=="choose-viewpoint" || scene.Interventions.Count>0)
        {
            Skip("non-playable or segmented");
            return false;
        }
        // Never synthesize a replacement for a declared profile, even a
        // partial one. The Studio draft retains authority over that scene.
        if(scene.World!=null) { Skip("existing world"); return false; }
        var entries=citations.Count;
        var world=new SceneWorld();
        void Cite(string feature,string target,string field,string text,string? action=null,int offset=0,string basis="inferred") =>
            citations.Add(new(file,scene.Id,field,action,offset,text.Length,Digest(text),feature,basis,target));
        var requirements=new List<ActionRequirement>();
        var laws=new List<WorldLaw>();
        var routes=new List<SpatialRoute>();
        var impressions=new List<Impression>();
        var witnesses=new List<SocialExperience>();
        var allowLaws=!hasReservedActions && scene.Actions.All(a=>!a.Id.StartsWith("law.",StringComparison.Ordinal));
        var local=scene.Actions.Where(a=>a.To==null || a.To==scene.Id).ToArray();
        // Keep one route without any dynamic prerequisites. Prefer a real
        // onward choice that would not gain a physical requirement anyway.
        var fallback=scene.Actions.Where(a=>a.Requires.Count==0 && a.Forbids.Count==0 && a.Held==null &&
                a.Object==null && a.Exchange==null && a.Handoff==null && a.Pursuit==null &&
                a.BeliefRequires==null && a.ArcRequires.Count==0 && a.SituationRequires.Count==0 && a.SituationChanges.Count==0)
            .OrderByDescending(a=>a.To!=null && a.To!=scene.Id).ThenByDescending(a=>Sense(a.Label)==null)
            .ThenByDescending(a=>!Posture().IsMatch(a.Passage)).FirstOrDefault();
        var stable=scene.Arrivals.Count==0 && scene.LocationClaims.Count==0 && scene.SituationClaims.Count==0 &&
            scene.Fixtures.Count==0 && scene.InitialPlacements.Count==0;
        var statements=Statements(scene.Passage).ToArray();
        // Restrict all publicly displayed principles to guide material already
        // visible here without a visit, possession or knowledge prerequisite.
        var principles=allowLaws && stable && scene.Actions.Any(a=>a.Requires.Count!=0)
            ? guide.ForScene(scene.Chapter,scene.Id,empty,empty).Where(e=>e.PhysicalItemId==null)
                .SelectMany(e=>Statements(e.Description).Select(s=>(Entry:e,Line:s)))
                .Where(e=>Dependency().IsMatch(e.Line.Text)).Take(32).ToArray() : [];

        foreach(var action in scene.Actions)
        {
            if(action.To!=null && source.FindScene(action.To)?.ViewpointId!=scene.ViewpointId)continue;
            if(action.To!=null && source.FindScene(action.To) is { } destination &&
                (destination.PlaceId??destination.Location)!=(scene.PlaceId??scene.Location) &&
                action.Minutes is >0 and <=1440 && routes.Count<64 && Movement().IsMatch(action.Label))
            {
                routes.Add(new(action.Id,action.Minutes));
                Cite("timed-route",destination.Id,"label",action.Label,action.Id,basis:"authored");
            }
            var sense=Sense(action.Label);
            var held=action.Held is { } possession && possession.HolderId==scene.ViewpointId &&
                scene.Possessions.Any(item=>item.Id==possession.ItemId) ? possession.ItemId : null;
            if(fallback!=null && action!=fallback && (sense!=null || held!=null) && requirements.Count<64)
            {
                requirements.Add(new(action.Id){Sense=sense,ItemId=held});
                if(sense!=null) Cite("sense",sense,"label",action.Label,action.Id);
                if(held!=null) Cite("held-item",held,"held.itemId",held,action.Id,basis:"authored");
            }

            // Compile an exact prerequisite expressed in the passage only if
            // the action and inventory identity each have one local binding.
            if(!allowLaws || laws.Count>=8 || !stable || scene.Actions.Count<2 ||
                scene.Actions.Count(a=>a.Label.Equals(action.Label,StringComparison.OrdinalIgnoreCase))!=1) continue;
            if(action.Requires.Count!=0 && principles.Length!=0)
            {
                var links=principles.Select(e=>(e.Entry,e.Line,Dependency:BoundItem(scene,action,e.Line.Text)))
                    .Where(e=>e.Dependency!=null).Take(2).ToArray();
                if(links is [var link])
                {
                    laws.Add(new(Key(scene,"prerequisite",action.Id),link.Line.Text)
                        // With no fallback the authored Requires field already
                        // enforces this fact. The public law only supplies context.
                        {Governs=fallback==null?[]:[action.Id],RequiresFact=link.Dependency});
                    citations.Add(new("guide",scene.Id,"entries/"+link.Entry.Id+"/description",action.Id,
                        link.Line.Offset,link.Line.Text.Length,Digest(link.Line.Text),fallback==null?"item-context":"item-law","inferred",link.Dependency!));
                    continue;
                }
            }
            if(fallback==null || action==fallback)continue;
            var found=statements.Select(s=>(Statement:s,Rule:ToolRequirement(s.Text,scene,action)))
                .Where(e=>e.Rule!=null).Take(2).ToArray();
            if(found is [var match])
            {
                laws.Add(match.Rule!);
                Cite("tool-law",match.Rule!.RequiresTool!,"passage",match.Statement.Text,action.Id,match.Statement.Offset);
            }
        }

        foreach(var action in local)
        {
            var response=Recall().IsMatch(action.Label) ? "recollection" :
                Reflect().IsMatch(action.Label) ? "impression" : null;
            if(impressions.Count<24 && response!=null && Plain(action.Passage,240))
            {
                var key=Key(scene,"reaction",action.Id);
                impressions.Add(new(key,scene.ViewpointId,response,action.Passage){ActionId=action.Id});
                Cite(response,key,"action.passage",action.Passage,action.Id);
            }
            if(action.WitnessSummary is not { } summary || !Plain(summary,240))continue;
            foreach(var person in scene.People.Where(p=>p.Id!=scene.ViewpointId &&
                (p.ObservesActions || p.HearsSpeech && action.Audible)))
            {
                if(witnesses.Count>=24) break;
                // The core additionally requires this exact observer to have
                // received a non-masked memory on the committed turn. No
                // attitude jump, ability or comprehension is implied.
                witnesses.Add(new(action.Id,person.Id,summary));
                Cite("witness",person.Id,"witnessSummary",summary,action.Id,basis:"authored");
            }
        }

        if(stable)
        {
            foreach(var line in statements)
            {
                if(impressions.Count>=24 || !Plain(line.Text,240))continue;
                var kind=Experience(scene,line.Text);
                if(kind==null) continue;
                var key=Key(scene,kind,line.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var sense=kind is "sight" or "hearing" ? kind : null;
                impressions.Add(new(key,scene.ViewpointId,sense!=null?"impression":kind,line.Text){Sense=sense});
                Cite(sense==null?kind:"perceived",key,"passage",line.Text,offset:line.Offset);
            }

            if(scene.Capabilities==null && scene.Possessions.Count==0 && source.PhysicalItems.Count==0 &&
                scene.Actions.All(a=>a.Handoff==null && a.Exchange==null && a.Held==null))
            {
                // A local limit remains textual unless the narrator explicitly
                // states an absolute block on all carrying. Failing to see one
                // detail in dim light does not remove a character's sight.
                var limits=statements.Where(s=>s.Text.Length<=180 && Predicate(scene,s.Text) is { } predicate &&
                    (BlockedCarrying().IsMatch(s.Text) || LocalLimit().IsMatch(predicate)))
                    .DistinctBy(s=>s.Text,StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
                var blocked=limits.Any(s=>BlockedCarrying().IsMatch(s.Text));
                if(limits.Length>0 && (!blocked || !statements.Any(s=>CanCarry().IsMatch(s.Text))))
                {
                    node["capabilities"]=JsonSerializer.SerializeToNode(new ViewpointCapabilities
                        {CanCarry=blocked?false:null,Limits=limits.Select(s=>s.Text).ToArray()},Json);
                    foreach(var restriction in limits)
                        Cite("physical-limit",BlockedCarrying().IsMatch(restriction.Text)?"canCarry":"context","passage",
                            restriction.Text,offset:restriction.Offset);
                }
            }
            var body=fallback==null?null:Body(scene,statements,fallback);
            if(body is { } bodyRule)
            {
                world=world with {Body=bodyRule.Profile};
                Cite("body",bodyRule.Profile.Key,"passage",bodyRule.Proof.Text,offset:bodyRule.Proof.Offset);
                foreach(var demand in bodyRule.Profile.Demands)
                    Cite("posture",demand.EndPosture!,"action.passage",local.Single(a=>a.Id==demand.ActionId).Passage,demand.ActionId);
            }
        }

        // A declared object may be visible through glass but impossible to
        // pick up. Cues must name the exact item and the viewpoint.
        if(scene.Arrivals.Count==0 && scene.LocationClaims.Count==0 && scene.SituationClaims.Count==0)
        {
            var unreachable=new List<string>();
            foreach(var p in scene.InitialPlacements)
            {
                if(unreachable.Count>=32 || scene.InitialPlacements.Count(x=>x.Name.Equals(p.Name,StringComparison.OrdinalIgnoreCase))!=1)continue;
                var proof=statements.FirstOrDefault(x=>Unreachable(x.Text,p.Name));
                if(proof==null)continue;
                unreachable.Add(p.Id);
                Cite("out-of-reach",p.Id,"passage",proof.Text,offset:proof.Offset);
            }
            world=world with {OutOfReach=unreachable};
        }
        if(entries==citations.Count){ Skip("no unambiguous supported feature"); return false; }
        world=world with
        {
            Requirements=requirements,Routes=routes,
            Laws=laws.Count==0?null:laws,
            Reality=impressions.Count==0?null:new(){Impressions=impressions},
            Social=witnesses.Count==0?null:new(){Experiences=witnesses}
        };
        if(world.IsValid)node["world"]=JsonSerializer.SerializeToNode(world,Json);
        else if(citations.Skip(entries).Any(e=>e.Feature!="physical-limit"))
            throw new InvalidDataException("A derived scene rule did not pass validation.");
        changed.Add(scene.Id);
        return true;
    }

    private static IEnumerable<Statement> Statements(string passage)
    {
        // Exclude quotations and any sentence that crosses a line break.
        var quotes=SpeechAttribution.QuotationRanges(passage).Select(r=>r.GetOffsetAndLength(passage.Length)).ToArray();
        int start=0,quote=0;
        while(start<passage.Length)
        {
            int stop=passage.IndexOfAny(['.','!','?','\n','。','！','？'],start);
            if(stop<0)yield break;
            while(start<stop && char.IsWhiteSpace(passage[start]))start++;
            while(quote<quotes.Length && quotes[quote].Offset+quotes[quote].Length<=start)quote++;
            if(passage[stop]=='.' && stop-start is >=6 and <=299 && (quote>=quotes.Length || quotes[quote].Offset>stop))
            {
                var candidate=passage[start..(stop+1)];
                if(Plain(candidate,300) && (!Conditional().IsMatch(candidate) || RememberedPromise().IsMatch(candidate)))
                    yield return new(start,candidate);
            }
            start=stop+1;
        }
    }

    private static bool Plain(string text,int maximum) => text.Length>0 && text.Length<=maximum && text==text.Trim() &&
        !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit) &&
        text.IndexOfAny(['"','“','”','«','»','‘','{','}'])<0;

    private string? Predicate(Scene scene,string statement)
    {
        // Attribute a subjective line only to its explicit grammatical subject.
        // No gender or human body is inferred from a character's identity.
        var head=statement.Split(' ',4,StringSplitOptions.RemoveEmptyEntries);
        if(head.Length<3)return null;
        var remainder=statement;
        if(head[0] is "I" or "Je") remainder=statement[(head[0].Length+1)..];
        else if(statement.StartsWith("J’",StringComparison.Ordinal) || statement.StartsWith("J'",StringComparison.Ordinal))remainder=statement[2..];
        else if(scene.ViewpointName is {Length:>0} name && statement.StartsWith(name+" ",StringComparison.Ordinal))remainder=statement[(name.Length+1)..];
        else if(scene.ViewpointName is {Length:>0} person && !sharedNames.Contains(head[0]) &&
            person.StartsWith(head[0]+" ",StringComparison.Ordinal) && head[0].Length>2 &&
            !scene.People.Any(p=>p.Name.Split(' ')[0]==head[0])) remainder=statement[(head[0].Length+1)..];
        else return null;
        return remainder;
    }

    private string? Experience(Scene scene,string statement)
    {
        if(Predicate(scene,statement) is not { } remainder)return null;
        if(Memory().IsMatch(remainder))return "recollection";
        if(Impression().IsMatch(remainder))return "impression";
        if(Saw().IsMatch(remainder))return "sight";
        if(Heard().IsMatch(remainder))return "hearing";
        return null;
    }

    private static string? Sense(string label) => Seeing().IsMatch(label) ? "sight" :
        Hearing().IsMatch(label) ? "hearing" : null;

    private static bool Unreachable(string line,string name) =>
        line.Equals($"The {name} is out of my reach.",StringComparison.OrdinalIgnoreCase) ||
        line.Equals($"I cannot reach the {name}.",StringComparison.OrdinalIgnoreCase) ||
        line.Equals($"Je ne peux pas atteindre le {name}.",StringComparison.OrdinalIgnoreCase) ||
        line.Equals($"Je ne peux pas atteindre la {name}.",StringComparison.OrdinalIgnoreCase);

    private string? BoundItem(Scene scene,StoryAction action,string text)
    {
        var match=Dependency().Match(text);
        if(!match.Success || text.Contains(" or ",StringComparison.OrdinalIgnoreCase) ||
            text.Contains(" ou ",StringComparison.OrdinalIgnoreCase))return null;
        var target=StoryEngine.MatchText(match.Groups["target"].Value).Split(' ')[^1];
        var tool=StoryEngine.MatchText(match.Groups["tool"].Value);
        var label=StoryEngine.MatchText(action.Label).Split(' ');
        if(tool.Length<3 || target.Length<3 || target==tool || !label.Contains(target) || !label.Contains(tool))
            return null;
        var names=action.Requires.Select(id=>facts[id]).Where(f=>f.Kind=="item" && FactVisibility.ForViewpoint(f,scene))
            .Where(f=>StoryEngine.MatchText(f.Label).Split(' ').Any(token=>token==tool || token==tool+"s")).Take(2).ToArray();
        return names is [var name] ? name.Id : null;
    }

    private static WorldLaw? ToolRequirement(string line,Scene scene,StoryAction action)
    {
        var tool=scene.Possessions.Where(item =>
            line.Equals($"To {action.Label}, I must hold the {item.Name}.",StringComparison.OrdinalIgnoreCase) ||
            line.Equals($"I must hold the {item.Name} to {action.Label}.",StringComparison.OrdinalIgnoreCase) ||
            line.Equals($"Pour {action.Label}, je dois tenir le {item.Name}.",StringComparison.OrdinalIgnoreCase) ||
            line.Equals($"Pour {action.Label}, je dois tenir la {item.Name}.",StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return tool.Length!=1 ? null : new WorldLaw(Key(scene,"tool",action.Id),line)
            {Governs=[action.Id],RequiresTool=tool[0].Id};
    }

    private static (PhysicalProfile Profile,Statement Proof)? Body(Scene scene,Statement[] lines,StoryAction fallback)
    {
        var matches=lines.Where(s=>Physical().IsMatch(s.Text)).Take(2).ToArray();
        if(matches is not [var line])return null;
        var parts=Physical().Match(line.Text);
        var demands=new List<PhysicalDemand>();
        foreach(var action in scene.Actions.Where(a=>a!=fallback && (a.To==null || a.To==scene.Id)))
        {
            var posture=Posture().Match(action.Passage);
            if(posture.Success && demands.Count<32 && action.Id.Length<=100)
                demands.Add(new(action.Id){EndPosture=posture.Groups["state"].Value});
        }
        var body=new PhysicalProfile(Key(scene,"capacity",line.Text),parts.Groups["posture"].Value,
            int.Parse(parts.Groups["grips"].Value,System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(parts.Groups["effort"].Value,System.Globalization.CultureInfo.InvariantCulture),demands);
        return Embodiment.Valid(body)?(body,line):null;
    }

    [GeneratedRegex(@"^(?:I cannot (?:carry|pick up) anything|Je ne peux rien (?:porter|ramasser))\.$",RegexOptions.CultureInvariant)]
    private static partial Regex BlockedCarrying();
    [GeneratedRegex(@"^(?:I can (?:carry|pick up)|Je peux (?:porter|ramasser))\b",RegexOptions.CultureInvariant)]
    private static partial Regex CanCarry();
    [GeneratedRegex(@"^(?:(?:cannot|can[’']t|can no longer|is unable to|am unable to) (?:see|hear|smell|reach|grasp|lift|carry|stand|walk|run|climb|bend|stretch|kneel|swim|fly)|ne peu[xt] (?:plus|pas) (?:voir|entendre|sentir|atteindre|saisir|porter|soulever|marcher|courir|ramper|voler|nager))\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex LocalLimit();
    [GeneratedRegex(@"^I promised [\p{L}'’ -]{1,60} I would [^,;:]+[.]$",RegexOptions.CultureInvariant)]
    private static partial Regex RememberedPromise();
    [GeneratedRegex(@"^I am (?<posture>[\p{L}-]+) with (?<grips>[0-9]{1,2}) grips? and (?<effort>[0-9]{1,5}) (?:points? of endurance|endurance points?)\.$",RegexOptions.CultureInvariant)]
    private static partial Regex Physical();
    [GeneratedRegex(@"^I (?:am|end up) (?<state>standing|sitting|kneeling|crouching|lying down|seated)\.$",RegexOptions.CultureInvariant)]
    private static partial Regex Posture();
    [GeneratedRegex(@"^(?:remember|recall|remembering|you remember|think back to|se souvenir de|repenser à|se rappeler)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Recall();
    [GeneratedRegex(@"^(?:think about|reflect on|songer à|réfléchir à)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Reflect();
    [GeneratedRegex(@"^(?:see|sees|saw|vois|voit|aperçois|aperçoit)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Saw();
    [GeneratedRegex(@"^(?:heard|hear|hears|entends|entend)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Heard();
    [GeneratedRegex(@"^(?:remember(?:s|ed)?|recall(?:s|ed)?|promised|me souviens|se souvient|se rappelait)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Memory();
    [GeneratedRegex(@"^(?:believe[sd]?|thought|think[s]?|suspect(?:s|ed)?|fear(?:s|ed)?|felt|feels?|hope[sd]?|wonder(?:s|ed)?|ignore|pense|croit|soupçonne|espère|redoute|crains|craint|ressens|ressent)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Impression();
    [GeneratedRegex(@"^(?:look(?: (?:closely|back|up|down))? (?:at|through|toward|towards)|watch (?!over\b|for\b|out\b)|glance (?:at|toward|towards)|stare at|regarder|observer du regard|jeter un coup d[’']œil)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Seeing();
    [GeneratedRegex(@"^(?:listen(?: (?:closely|quietly|carefully))? (?:for|to|as)|écouter|tendre l[’']oreille)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Hearing();
    [GeneratedRegex(@"\b(?:if|unless|would|might|could|imagine|imagin(?:ed|e)|dreamt|perhaps|maybe|suppose|si|peut-être|rêvait|pourrait|devrait)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)]
    private static partial Regex Conditional();
    [GeneratedRegex(@"^(?:the|a|an|le|la|un|une) (?<target>[\p{L} -]{3,70}?) (?:opens with|works with|requires|needs|s[’']ouvre avec|nécessite) (?:the |a |an |le |la |un |une )?(?<tool>[\p{L}-]+)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Dependency();
    [GeneratedRegex(@"^(?:walk|climb|cross|travel|go|return|step|move|ride|drive|marcher|monter|aller|rentrer|revenir) (?:through|into|up|down|to|across|back|out|home|inside|outside|towards?|under|à|vers|sur|dans|au|aux|chez)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Movement();
}
