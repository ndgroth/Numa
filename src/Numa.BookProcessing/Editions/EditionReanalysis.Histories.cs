using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.BookStudio;

internal sealed partial class EditionReanalysis
{
    // Private author report. A route contains only commands that actually
    // played in preview. The reader never gets the other branch or its data.
    private sealed record HistoryPath(string? Scenario,string[] Commands);
    private sealed record HistoryPrompt(string Kind,string Scene,string Viewpoint,Citation Source,
        string Proposal,string[] Differences,HistoryPath Control,HistoryPath Alternative,
        string FollowUp,string ResultSha256);
    private sealed record Visit(SavedRun Save,HistoryPath Path);
    private sealed record Profile(HistoryPath Path,string[] Route,Dictionary<string,string> Parts,HashSet<string> Available);
    private sealed record MatchedRoute(string Scene,string? Scenario,string[] Control,string[] Alternative,
        string[] Matched,MatchedComparison Comparison);
    private object? historyReview;

    internal async Task CheckHistoriesAsync(PublishedBook edition,CancellationToken token)
    {
        const int budget=2048, maxDepth=320, maxPrompts=144, matchedBudget=320;
        var book=edition.Book;
        var queue=new PriorityQueue<Visit,(int Priority,int Order)>();
        int serial=0;
        void Enqueue(Visit node)
        {
            var site=edition.Scene(node.Save.State.SceneId);
            // Prioritise scenes with decisions tied to evidence and timed
            // work. Retain insertion order within each band for replay.
            var last=node.Save.State.Turns.LastOrDefault();
            int priority=site.World?.Reality?.Investigations!=null || site.Actions.Any(a=>
                a.Method!=null || a.Team!=null || a.Inspection!=null || a.Discretion!=null) ? 0 : 1;
            if (last!=null && edition.Scene(last.FromSceneId).Actions.FirstOrDefault(a=>a.Id==last.ActionId) is { } move &&
                (move.Message?.Confidence!=null || move.Discretion!=null ||
                 move.Message?.Kind is "understand" or "read" || move.KnowledgeRequires!=null || move.PerspectiveRequires!=null))
                priority=-1;
            queue.Enqueue(node,(priority,serial++));
        }
        var visitsByScene=new Dictionary<string,List<Profile>>(StringComparer.Ordinal);
        var proposals=new List<HistoryPrompt>();
        var paired=new List<MatchedRoute>();
        int reserved=0, unmatched=0;
        var emitted=new HashSet<(string Scene,string Kind,string Follow)>();
        int commands=0, duplicates=0, unavailable=0, limited=0, histories=0;
        void Open(string? scenario)
        {
            var run=PreviewNavigation.Open(edition,edition.StartReading(scenario));
            Enqueue(new(run,new(scenario,[])));
        }
        Open(null);
        foreach (var start in book.Scenarios.Where(s=>Playable(edition.Scene(s.Scene))).Take(192))
            Open(start.Id);

        static string Hash(IEnumerable<string> lines)=>Digest(JsonSerializer.Serialize(
            lines.Distinct().Order(StringComparer.Ordinal).ToArray()));
        Profile View(Visit node,Scene scene,StoryAction[] options)
        {
            var state=node.Save.State;
            var actor=scene.ViewpointId;
            var parts=new Dictionary<string,string>
            {
                ["choices"]=Hash(options.Select(a=>a.Id+"/"+a.Label)),
                ["wording"]=Digest(PassageLayout.VisibleText(edition,node.Save)),
                ["knowledge"]=Hash(CharacterReality.Visible(book,scene,state)
                    .Concat(state.CharacterMemories.AsEnumerable().Reverse().Where(m=>m.CharacterId==actor &&
                        m.Topic!=null && KnowledgeHistory.Current(state,m)).Take(16).Select(m=>m.Topic+"/"+m.Item))),
                ["possessions"]=Hash(state.PersonalItems.Where(p=>p.HolderId==actor && !p.Consumed)
                    .Select(p=>p.Name+"/"+p.Container).Concat(FactVisibility.ForPrompt(book,scene,state)
                        .Where(f=>f.Kind=="item").Select(f=>f.Id))),
                ["relationships"]=Hash(SocialDynamics.Visible(book,scene,state)
                    .Concat(FactVisibility.ForPrompt(book,scene,state).Where(f=>f.Relationship!=null).Select(f=>f.Id))
                    .Concat(scene.People.Where(p=>!CharacterReality.Masked(scene,state,p.Id)).Select(p=>p.Id+"/"+
                        JsonSerializer.Serialize(SocialDynamics.Attitude(state,actor,p.Id))))),
                ["conditions"]=Hash(FactVisibility.ForPrompt(book,scene,state)
                    .Where(f=>f.Kind!="item" && f.Relationship==null).Select(f=>f.Id)
                    .Concat(SceneContinuity.VisibleConditions(book,scene,state))),
                ["commitments"]=Hash(Negotiations.Visible(book,scene,state).Concat(
                    ReaderIntentions.Visible(book,scene,state,options).Select(c=>c.Label))),
                ["time"]=Hash(StoryTime.Visible(book,scene,state).Concat(state.CharacterMemories
                    .Where(m=>m.CharacterId==actor && m.Kind=="event-observation" && KnowledgeHistory.Current(state,m))
                    .Select(m=>m.Item)))
            };
            if (book.Responses != null)
                parts["witnessed choices"] = Hash(state.Turns.Where(t => t.Response != null)
                    .Select(t => JsonSerializer.Serialize(new { t.Revision, t.FromSceneId, t.ActionId, t.Response })));
            if (book.FormatVersion >= BookEdition.PerspectiveFormat)
            {
                var notes = PerspectiveTimeline.Review(edition,node.Save);
                parts["viewpoint evidence"] = Hash(notes.Perspectives
                    .Select(n => JsonSerializer.Serialize(new { n.Chapter,n.Topic,n.Kind,n.Text,n.Other,n.Current })));
                if (book.FormatVersion >= BookEdition.OutlookFormat)
                    parts["character outlook"] = Hash(MatchedHistory.VisibleOutlook(edition,node.Save,notes.Outlook));
            }
            return new(node.Path,state.Turns.Select(t=>t.ActionId).ToArray(),parts,
                options.Select(a=>a.Id).ToHashSet(StringComparer.Ordinal));
        }

        async Task<Visit?> Play(Visit prior,string command)
        {
            token.ThrowIfCancellationRequested();
            if (commands>=budget || prior.Path.Commands.Length>=maxDepth) return null;
            commands++;
            try
            {
                var next=await MatchedHistory.PlayAsync(edition,prior.Save,command,token,allowCustom:true);
                return new(next,new(prior.Path.Scenario,[..prior.Path.Commands,command]));
            }
            catch (InvalidOperationException) { unavailable++; return null; }
        }

        async Task Compare(Profile control,Profile alternative,Scene scene,StoryAction[] options)
        {
            if (control.Path.Scenario!=alternative.Path.Scenario || paired.Count>=12 ||
                paired.Any(p=>p.Scene==scene.Id)) return;
            var left=control.Route;
            var right=alternative.Route;
            int prefix=0, common=Math.Min(left.Length,right.Length);
            while (prefix<common && left[prefix]==right[prefix]) prefix++;
            if (prefix==left.Length && prefix==right.Length) return;
            // Replay shared actions after a fork, then try the same next action
            // even when both branches arrive at this scene by different doors.
            int suffix=0;
            while (suffix<common-prefix && left[^(suffix+1)]==right[^(suffix+1)]) suffix++;
            var follow=options.Where(a=>control.Available.Contains(a.Id))
                .OrderByDescending(a=>book.Responses?.Any(r=>r.Effect.SceneId==scene.Id && r.Effect.ActionId==a.Id)==true)
                .ThenByDescending(a=>a.To!=null && a.To!=scene.Id).FirstOrDefault();
            var matched=right[^suffix..];
            if (follow!=null) matched=[..matched,follow.Id];
            int cost=left.Length+right.Length+(follow==null ? 0 : 2)+2; // include the opportunity probe
            if (reserved+cost>matchedBudget) return;
            reserved+=cost;
            var first=left[..^suffix];
            var second=right[..^suffix];
            try
            {
                var comparison=await MatchedHistory.CompareAsync(edition,control.Path.Scenario,
                    first,second,matched,token);
                paired.Add(new(scene.Id,control.Path.Scenario,first,second,matched,comparison));
            }
            catch (InvalidOperationException) { unmatched++; }
        }

        // Try a few alternatives per eventful scene, leaving room for long
        // main routes. Bound the queue as well as total preview transitions.
        while (commands<budget && queue.TryDequeue(out var visit,out _))
        {
            token.ThrowIfCancellationRequested();
            var state=visit.Save.State;
            var scene=edition.Scene(state.SceneId).At(state);
            if (!Playable(scene) || visit.Path.Commands.Length>=maxDepth) continue;
            var options=StoryEngine.Available(book,state).Where(a=>!a.IsIncidental &&
                (!ReadingControls.Utility(a) || ReadingControls.Continue(a) || ReadingControls.Rejoin(a)) &&
                (scene.Actions.Any(c=>c.Id==a.Id) || book.Rules.Any(r=>r.Action.Id==a.Id) ||
                    a.Id.StartsWith("evidence:",StringComparison.Ordinal)))
                .Where(a=>PassageSafety.Allows(book,scene,state,a.Label)).Take(64).ToArray();
            if (!visitsByScene.TryGetValue(scene.Id,out var prior)) visitsByScene[scene.Id]=prior=[];
            int limit=scene.World?.Reality?.Investigations!=null ? 64 :
                scene.Actions.Any(a=>a.Message!=null || a.Discretion!=null) ? 32 : options.Length>6 ? 18 : 5;
            if (prior.Count>=limit) { limited++; continue; }
            var view=View(visit,scene,options);
            if (prior.Any(v=>view.Parts.All(k=>k.Value==v.Parts[k.Key]))) { duplicates++; continue; }
            // Compare against a nearby fork of the same reading first.
            // Comparing two distant paths can make an option that was
            // always available seem to depend on an unrelated decision.
            int Shared(HistoryPath path)
            {
                if (path.Scenario!=visit.Path.Scenario) return -1;
                int n=0;
                while (n<path.Commands.Length && n<visit.Path.Commands.Length &&
                    path.Commands[n]==visit.Path.Commands[n]) n++;
                return n;
            }
            var control=prior.OrderByDescending(p=>Shared(p.Path))
                .ThenBy(p=>p.Path.Commands.Length).FirstOrDefault();
            prior.Add(view);
            histories++;
            var follow=new Dictionary<string,Visit?>(StringComparer.Ordinal);
            async Task<Visit?> Try(string command)
            {
                if (!follow.TryGetValue(command,out var result))
                    follow[command]=result=await Play(visit,command);
                return result;
            }
            string Input(StoryAction action)=>ReadingControls.Navigation(action) ||
                visit.Save.Moments[^1].Menu?.Any(a=>a.Id==action.Id)==true ?
                action.Id : action.Label;
            if (control!=null) await Compare(control,view,scene,options);
            if (control!=null && proposals.Count<maxPrompts)
            {
                var differences=view.Parts.Where(k=>control.Parts[k.Key]!=k.Value).Select(k=>k.Key).ToArray();
                var visible=SceneContinuity.Passage(scene,state);
                var actual=source.FindScene(scene.Id)!;
                var lines=Statements(actual.Passage).Where(l=>visible.Contains(l.Text,StringComparison.Ordinal) &&
                    PassageSafety.Allows(book,scene,state,l.Text)).Take(40).ToArray();
                async Task Offer(string kind,string instruction,string label,string command,string? expected=null)
                {
                    string key=expected ?? command;
                    if (proposals.Count>=maxPrompts || lines.Length==0 || emitted.Contains((scene.Id,kind,key)) ||
                        proposals.Count(p=>p.Scene==scene.Id && p.Kind==kind)>=3) return;
                    var trial=await Try(command);
                    if (trial==null || expected!=null && trial.Save.State.Turns[^1].ActionId!=expected) return;
                    // Prefer the same citation used to introduce the choice.
                    // Keep the passage offset even if a different reading
                    // enters this scene through another route.
                    var anchor=citations.FirstOrDefault(c=>c.Scene==scene.Id && c.Target==expected &&
                        c.Field=="passage" && c.Feature is "proposed-choice" or "proposed-method");
                    var words=StoryEngine.MatchText(label).Split(' ').Where(w=>w.Length>=4).ToHashSet();
                    var line=lines.MaxBy(s=>StoryEngine.MatchText(s.Text).Split(' ').Count(words.Contains))!;
                    if (anchor!=null)
                    {
                        var excerpt=actual.Passage.Substring(anchor.Start,anchor.Length);
                        if (visible.Contains(excerpt,StringComparison.Ordinal) && PassageSafety.Allows(book,scene,state,excerpt))
                            line=new(anchor.Start,excerpt);
                    }
                    var citation=new Citation(sceneFiles[scene.Id],scene.Id,"passage",null,line.Offset,line.Text.Length,
                        Digest(line.Text),kind,"proposal",label);
                    emitted.Add((scene.Id,kind,key));
                    proposals.Add(new(kind,scene.Id,scene.ViewpointId,citation,instruction,differences,
                        control.Path,visit.Path,command,Digest(trial.Save.Moments[^1].Text)));
                }
                var gained=options.Where(a=>!ReadingControls.Utility(a) && !control.Available.Contains(a.Id)).ToArray();
                foreach (var action in gained.OrderByDescending(a=>a.KnowledgeRequires!=null || a.BeliefRequires!=null ||
                    a.PerspectiveRequires!=null ||
                    a.Team!=null || a.Discretion!=null || a.Id.StartsWith("evidence:",StringComparison.Ordinal) ||
                    a.Message?.Confidence!=null).Take(12))
                {
                    bool guarded=action.KnowledgeRequires!=null || action.BeliefRequires!=null || action.PerspectiveRequires!=null ||
                        action.Requires.Any(id=>book.Facts.Any(f=>f.Id==id && f.Kind is "knowledge" or "clue")) ||
                        scene.World?.Reality?.Gates.Any(g=>g.ActionId==action.Id)==true;
                    bool reaction=action.Account!=null || action.Team!=null || action.Discretion!=null ||
                        action.Message?.Kind=="answer" || action.Id.StartsWith("evidence:",StringComparison.Ordinal);
                    var (kind,proposal)=guarded
                        ? ("evidence","Let the reader cite the new evidence before choosing")
                        : reaction ? ("reaction","Invite a response to the changed relationship or disclosure through")
                        : action.Inspection!=null ? ("discovery","Offer a fresh inspection through")
                        : ("opportunity","Call attention to the newly available option");
                    await Offer(kind,$"{proposal} “{action.Label}”.",action.Label,Input(action),action.Id);
                }
                if (scene.World?.Reality?.Investigations?.Any(i=>i.ActorId==scene.ViewpointId &&
                    CharacterReality.SourceReceipt(scene,state,scene.ViewpointId,i.Trigger)!=null)==true &&
                    differences.Contains("knowledge"))
                    await Offer("discovery","Let the reader compare explanations and choose a test.",
                        "Which test would tell me the most?","Which test would tell me the most?");
                if (differences.Any(s=>s is "possessions" or "knowledge" or "conditions") &&
                    options.FirstOrDefault(a=>!ReadingControls.Utility(a) && a.To!=null && a.To!=scene.Id &&
                        (gained.Contains(a) || a.Method!=null || edition.Scene(a.To).Ending) &&
                        options.Any(o=>o.To!=null && o.To!=scene.Id && o.Id!=a.Id)) is { } exit)
                    await Offer("resolution",$"Offer “{exit.Label}” as another way out of the scene on this route.",
                        exit.Label,Input(exit),exit.Id);
                if (differences.Any(s=>s is "knowledge" or "relationships" or "commitments" or "time") &&
                    (state.Events.Any(e=>e.Outcome==EventOutcome.Pending) || state.Directives.Count>0 ||
                     options.Any(a=>a.Team!=null) || state.SocialHistory.Any(s=>s.Message!=null)))
                {
                    const string wait="wait 15 minutes";
                    var later=await Try(wait);
                    if (later!=null && later.Save.State.SceneId==scene.Id)
                    {
                        var future=View(later,edition.Scene(scene.Id).At(later.Save.State),
                            StoryEngine.Available(book,later.Save.State).ToArray());
                        if (future.Parts.Any(k=>k.Key is not ("choices" or "wording") && k.Value!=view.Parts[k.Key]))
                            await Offer("delay","Revisit the visible consequences after a quarter of an hour.",wait,wait);
                    }
                }
            }

            var used=state.Turns.TakeLast(7).Where(t=>t.FromSceneId==scene.Id).Select(t=>t.ActionId).ToHashSet();
            // Always try new exits. A local action can enable another local
            // action, so allow up to six successive decisions before moving on.
            var sent=state.SocialHistory.LastOrDefault(s=>s.ActorId==scene.ViewpointId &&
                s.Revision==state.Revision && s.Message?.Sender==scene.ViewpointId)?.Message;
            var onward=options.Where(a=>a.To!=null && a.To!=scene.Id &&
                    (!visitsByScene.ContainsKey(a.To) || control!=null && prior.Count<=4 ||
                        sent!=null && edition.Scene(a.To).ViewpointId==sent.Recipient ||
                        options.Count(o=>o.To==a.To)>1 && prior.Count==1))
                .OrderByDescending(a=>edition.Scene(a.To!).World?.Reality?.Investigations!=null)
                .Take(6);
            var local=options.Where(a=>(a.To==null || a.To==scene.Id) && !used.Contains(a.Id))
                .OrderByDescending(a=>a.Discretion!=null || a.Message?.Confidence!=null ||
                    a.Message?.Kind is "read" or "understand")
                .ThenByDescending(a=>a.Team!=null ||
                    a.KnowledgeRequires!=null || a.PerspectiveRequires!=null)
                .ThenByDescending(a=>a.Add.Count>0 || a.SituationChanges.Count>0 || a.Message!=null ||
                    a.Inspection?.Search!=null || a.Team!=null || a.Discretion!=null ||
                    scene.World?.Reality?.Impressions.Any(c=>c.ActionId==a.Id)==true)
                .Take(prior.Count==1 ? 10 : 4);
            foreach (var action in onward.Concat(used.Count<6 ? local : []))
            {
                if (commands>=budget || queue.Count>=256) break;
                if (await Try(Input(action)) is { } child && child.Save.State.Turns[^1].ActionId==action.Id)
                    Enqueue(child);
            }
        }
        historyReview=new
        {
            budget,commands,depth=maxDepth,histories,duplicates,limited,unavailable,
            scenes=visitsByScene.Count,revisited=visitsByScene.Values.Count(v=>v.Count>1),
            kinds=proposals.CountBy(p=>p.Kind).ToDictionary(),proposals,
            matchedHistories=new {budget=matchedBudget,reserved,unmatched,pairs=paired}
        };
    }
}
