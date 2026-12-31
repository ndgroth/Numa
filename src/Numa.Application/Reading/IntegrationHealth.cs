using Numa.Core;

namespace Numa.Web.Services;

public sealed record CapabilityHealth(string Name,bool Available,bool Supported,bool AuthorAllowed,bool ReaderEnabled,
    string Status,string Detail,int Observed,IReadOnlyList<string> Dependencies);

// A dependency here is a required service, not every possible consultation.
// The latter can be bidirectional. Only this prerequisite graph must be acyclic.
internal static class IntegrationAudit
{
    internal sealed record Gate(string Name,bool Available=true,bool Supported=true,bool Allowed=true,
        bool Enabled=true,bool Waiting=false,string? Problem=null,string? Note=null,string[]? Needs=null);

    internal static IReadOnlyList<CapabilityHealth> Evaluate(IEnumerable<Gate> definitions,ReadingAiActivity activity)
    {
        var gates=definitions.ToDictionary(g=>g.Name,StringComparer.Ordinal);
        var checkedGates=new Dictionary<string,CapabilityHealth>(StringComparer.Ordinal);
        var visiting=new HashSet<string>(StringComparer.Ordinal);
        CapabilityHealth Visit(string name)
        {
            if (checkedGates.TryGetValue(name,out var done)) return done;
            if (!gates.TryGetValue(name,out var g) || !visiting.Add(name))
                throw new InvalidOperationException("Missing or circular integration dependency.");
            var deps=g.Needs ?? [];
            var blockers=deps.Select(Visit).Where(c=>c.Status is not ("Ready" or "Active")).ToArray();
            visiting.Remove(name);
            var events=activity.Exchanges.Where(e=>e.Recipient==name).OrderByDescending(e=>e.StartedAt).ToArray();
            var jobs=activity.Jobs.Where(j=>!j.Distributed && j.Agent==name).OrderByDescending(j=>j.QueuedAt).ToArray();
            var observed=events.Length+jobs.Count(j=>!j.ExchangeId.HasValue || !events.Any(e=>e.Id==j.ExchangeId));
            var status=(!g.Available ? ("Unavailable","Service missing on this host.") :
                !g.Supported ? ("Unsupported","This edition lacks the required material.") :
                !g.Allowed ? ("Restricted","Outside the author’s permissions for this passage.") :
                !g.Enabled ? ("Disabled","Off for this reading or mode.") :
                g.Problem!=null ? ("Degraded",g.Problem) :
                blockers.Length>0 ? ("Waiting","Requires "+string.Join(", ",blockers.Select(b=>b.Name))+".") :
                events.Any(e=>e.Status==AgentExchangeStatus.Waiting) || jobs.Any(j=>j.Status is AiJobStatus.Queued or AiJobStatus.Running)
                    ? ("Active","In progress on this host.") :
                events.FirstOrDefault()?.Status==AgentExchangeStatus.Failed || jobs.FirstOrDefault()?.Status==AiJobStatus.Failed
                    ? ("Degraded","The most recent observed request failed.") :
                g.Waiting ? ("Waiting",g.Note ?? "Waiting for eligible evidence.") :
                ("Ready",g.Note ?? (observed>0 ? "Recent activity recorded." : "Eligible. No activity in the retained window.")));
            return checkedGates[name]=new(name,g.Available,g.Supported,g.Allowed,g.Enabled,status.Item1,status.Item2,observed,deps);
        }
        return gates.Keys.Select(Visit).ToArray();
    }

    internal static IReadOnlyList<CapabilityHealth> Inspect(PublishedBook edition,SavedRun save,ReadingAiActivity activity,
        bool inference,bool planner,bool durable,string? localModel,ModelResidency? residency)
    {
        var book=edition.Book;
        var scene=edition.Scene(save.State.SceneId);
        var settings=save.Generation ?? GenerationSettings.Authored;
        bool dynamicMode=settings.Mode==GenerationMode.FullyDynamic && settings.Valid();
        bool local=settings.Model==ReadingModelOption.LocalId;
        bool rewrite=AuthorialIntegrity.CanRewrite(book,scene);
        bool hasCast=book.Characters.Count!=0 || book.Scenes.Any(s=>s.People.Count!=0);
        bool hasPlans=book.EventRules.Any(e=>e.Initiative!=null) || save.State.SocialHistory.Count!=0;
        bool plansEnabled=ReaderIntentions.Freedom(save.State)==NarrativeFreedom.Free;
        bool mediaPage=!PovChoices.IsPicker(book,scene) && save.State.Branch==null;
        bool here=scene.ViewpointId!="source-narrator" && mediaPage;
        bool personal=book.AuthorPolicy?.PersonalityChanges!=false;
        var actorAllowed=book.AuthorPolicy?.AutonomousBehaviour!=false && !AuthorialIntegrity.Protected(book,scene);
        string Name(AgentRole role)=>AgentNames.Display(role);
        var gates=new List<Gate>
        {
            new("Selected model",inference && (!local || !string.IsNullOrEmpty(localModel)),
                Enabled:settings.Mode!=GenerationMode.Authored && settings.Valid(),
                Problem:local && residency?.Loaded==null ? "Local residency could not be confirmed." : null,
                Note:local ? residency?.Loaded==true ? "Resident on this host." : "Configured. A load may be required." :
                    "Configured route. No paid probe was made."),
            new("Chapter worker",planner,Enabled:settings.ReconcilePassages),
            new("Passage correction",Allowed:rewrite,Enabled:dynamicMode && settings.ReconcilePassages,
                Waiting:!here,Needs:["Selected model",Name(AgentRole.Continuity)]),
            new("Literary interventions",Allowed:rewrite,Enabled:dynamicMode && settings.LiteraryDirector,
                Waiting:!here,Needs:["Selected model",Name(AgentRole.Director)]),
            new("Durable local reviews",durable,Enabled:local && (settings.CharacterJournal || settings.ReviewProfiles ||
                settings.ReviewMemories),Needs:["Selected model"],Note:"Configured. Worker liveness requires an observed claim."),
            new("Conditional correspondence",Supported:book.AuthorPolicy?.ClosingRules?.Any(r=>r.Kind is "letter" or "reply" or "message")==true,
                Allowed:book.AuthorPolicy?.Epilogue==true,Waiting:!scene.Ending,Note:scene.Ending ? "Depends on the earned conditions." : "Requires a reached ending."),
            new("Shared observations",Supported:edition.SharedStories.Any(s=>s.Version==3),
                Waiting:true,Note:"Available in a shared reading with an authored route.")
        };
        foreach (var role in Enum.GetValues<AgentRole>())
        {
            var name=Name(role);
            Gate Model(bool enabled,bool allowed=true)=>new(name,Allowed:allowed,Enabled:enabled,Needs:["Selected model"]);
            gates.Add(role switch
            {
                AgentRole.Optimizer=>Model(local && settings.PrepareChoices,rewrite),
                AgentRole.Prose or AgentRole.Reviewer=>Model(settings.Mode!=GenerationMode.Authored,rewrite),
                AgentRole.Continuity=>new(name,Waiting:!mediaPage,Note:"Local checks include object custody and sound masking. Passage correction has a separate permission."),
                AgentRole.Director=>new(name,Waiting:!here,Note:"Local guidance includes pacing and chapter priority. Literary interventions have a separate permission."),
                AgentRole.Journal=>Model(settings.CharacterJournal,rewrite),
                AgentRole.PersonalEdition or AgentRole.Divergence=>new(name,Allowed:rewrite,
                    Enabled:settings.ReconcilePassages,Waiting:!here || scene.Ending,Needs:["Chapter worker"]),
                AgentRole.Quality or AgentRole.LongForm or AgentRole.Opportunities or AgentRole.Omissions or
                    AgentRole.Irony or AgentRole.Payoff=>new(name,Allowed:rewrite,Enabled:settings.LiteraryDirector,
                    Waiting:!here || save.State.Revision<2,Needs:[Name(AgentRole.Director)]),
                AgentRole.Agency=>new(name,Supported:hasPlans,Allowed:actorAllowed,Enabled:plansEnabled,Waiting:!here),
                AgentRole.Propagation or AgentRole.Relationships or AgentRole.Emotions or AgentRole.Planning=>
                    new(name,Supported:hasCast,Allowed:personal && actorAllowed,Enabled:plansEnabled,
                        Waiting:!here || scene.People.Count==0),
                AgentRole.Chronology=>new(name,Supported:edition.SharedStories.Any(s=>s.Version==3),
                    Waiting:true,Note:"Runs on shared transitions."),
                AgentRole.Ending=>new(name,Supported:book.Scenes.Any(s=>s.Ending),Allowed:rewrite,
                    Waiting:!scene.Ending,Note:scene.Ending ? "Closing evidence can be reviewed." : "Waiting for the final passage."),
                AgentRole.Intentions=>new(name,Waiting:!IntentionManager.CanManage(book,scene,save)),
                AgentRole.Interpretation or AgentRole.Expectations or AgentRole.Resistance or AgentRole.Conversation=>
                    new(name,Supported:hasCast,Allowed:personal,Waiting:!here || scene.People.Count==0),
                AgentRole.PeerDialogue=>new(name,Supported:book.EventRules.Any(e=>e.Exchange!=null ||
                    e.Initiative?.Relay!=null || e.Initiative?.Inquiry!=null),Allowed:actorAllowed,Enabled:plansEnabled),
                AgentRole.ParallelActivity=>new(name,Supported:book.EventRules.Count>0,Allowed:actorAllowed,
                    Waiting:!here || save.State.Revision==0),
                AgentRole.Simulation=>new(name,Waiting:!here || save.State.Revision==0),
                AgentRole.Reflection=>new(name,Waiting:!here,Note:"Private evidence is reviewed on request."),
                AgentRole.Series=>new(name,Supported:book.Volumes!=null,Waiting:!scene.Ending),
                AgentRole.Media=>new(name,Waiting:!mediaPage,Note:"Plans media for the visible part of a reading."),
                AgentRole.SoundEstimator=>new(name,Waiting:!mediaPage || !WorldRules.CanSense(scene,scene.ViewpointId,"hearing"),
                    Needs:[Name(AgentRole.Media)],Note:"Uses the page mix, with word timing and playback variation."),
                AgentRole.PhotoEstimator=>new(name,Waiting:!mediaPage || !WorldRules.CanSense(scene,scene.ViewpointId,"sight"),
                    Needs:[Name(AgentRole.Media)],Note:"Estimates scene and inset placement without generating artwork."),
                AgentRole.Author=>new(name,Note:book.AuthorPolicy==null ? "Legacy defaults. No edition policy." : "Edition policy loaded."),
                AgentRole.Causality=>new(name,Waiting:!here || save.State.Revision<1,Needs:[Name(AgentRole.Memory)]),
                AgentRole.Characters or AgentRole.Social=>new(name,Supported:hasCast,Waiting:!here),
                AgentRole.Memory or AgentRole.World or AgentRole.Threads or AgentRole.ReaderInterpreter=>
                    new(name,Waiting:!here),
                AgentRole.Orchestrator or AgentRole.Evaluation=>new(name),
                _=>throw new InvalidOperationException("An agent lacks its integration health definition.")
            });
        }
        return Evaluate(gates,activity);
    }
}
