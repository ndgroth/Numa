using static Numa.Intelligence.AgentRole;

namespace Numa.Intelligence;

// Fixed dispatch rules shared by the operation-specific handlers and the
// inspection tools. A rule never grants inference or installs a handler.
internal sealed record AgentRoute(string When,AgentExchangeKind Kind,AgentRole Recipient,string Topic,
    IReadOnlyList<AgentRole> Senders)
{
    internal bool ReadOnly { get; init; }
}

public sealed record AgentContact(string When,string Sender,string Recipient,string Purpose,
    AgentExchangeKind Kind,AgentExchangeStatus? LastStatus,int Observed);

internal static class AgentDirectory
{
    private static readonly List<AgentRoute> routes=[];

    private static AgentRoute Question(string when,AgentRole to,string topic,params AgentRole[] from) =>
        Add(when,AgentExchangeKind.Question,to,topic,from);

    // Only leaf questions which examine immutable inputs can repeat on an
    // interrupted read. Model grants, child calls and notices never inherit it.
    private static AgentRoute Read(string when,AgentRole to,string topic,params AgentRole[] from) =>
        Add(when,AgentExchangeKind.Question,to,topic,from,true);

    private static AgentRoute Notice(string when,AgentRole to,string topic,params AgentRole[] from) =>
        Add(when,AgentExchangeKind.Notification,to,topic,from);

    private static AgentRoute Add(string when,AgentExchangeKind kind,AgentRole to,string topic,AgentRole[] from,bool readOnly=false)
    {
        AgentBus.Validate(to,topic,from);
        if (string.IsNullOrWhiteSpace(when) || from.Distinct().Count()!=from.Length ||
            routes.Any(r=>r.Kind==kind && r.Recipient==to && r.Topic==topic))
            throw new InvalidOperationException("The agent directory contains an invalid or duplicate route.");
        var route=new AgentRoute(when,kind,to,topic,Array.AsReadOnly(from)){ReadOnly=readOnly};
        routes.Add(route);
        return route;
    }

    // After a confirmed turn
    internal static readonly AgentRoute AssessInteraction=Question("After a confirmed turn",
        Characters,"Assess witnessed behaviour",Social);
    internal static readonly AgentRoute AssessmentAccepted=Notice("After a confirmed turn",
        Orchestrator,"Apply confirmed profile evidence",Social);
    internal static readonly AgentRoute TurnCommittedSocial=Notice("After a confirmed turn",
        Social,"Interaction confirmed",Orchestrator);
    internal static readonly AgentRoute ConnectionAccepted=Notice("After a confirmed turn",
        Orchestrator,"Save reviewed connection",Memory);
    internal static readonly AgentRoute RecallInteraction=Question("After a confirmed turn",
        Memory,"Find a witnessed connection",Journal);
    internal static readonly AgentRoute TurnCommittedMemory=Notice("After a confirmed turn",
        Memory,"Check earlier experiences",Orchestrator);
    internal static readonly AgentRoute EntryAccepted=Notice("After a confirmed turn",
        Orchestrator,"Save reviewed reflection",Journal);
    internal static readonly AgentRoute TurnCommittedJournal=Notice("After a confirmed turn",
        Journal,"Reflect on a confirmed decision",Orchestrator);

    // Before accepting a journal entry
    internal static readonly AgentRoute CheckEntry=Question("Before accepting a journal entry",
        Reviewer,"Verify the reflection against witnessed events",Journal);

    // When the writer needs clarification
    internal static readonly AgentRoute EarlierExperience=Read("When the writer needs clarification",
        Memory,"Check an earlier experience",Prose);
    internal static readonly AgentRoute ObservableItems=Read("When the writer needs clarification",
        World,"Locate visible belongings",Continuity);
    internal static readonly AgentRoute CurrentConditions=Question("When the writer needs clarification",
        Continuity,"Check current physical constraints",Prose);
    internal static readonly AgentRoute PublicBehaviour=Question("When the writer needs clarification",
        Characters,"Check witnessed behaviour",Prose);
    internal static readonly AgentRoute EditorialFocus=Read("When the writer needs clarification",
        Director,"Clarify narrative emphasis",Prose);

    // When preparing future chapters
    internal static readonly AgentRoute KeepRange=Read("When preparing future chapters",
        PersonalEdition,"Retain and prioritize this reading’s passages",Director);
    internal static readonly AgentRoute Consequences=Read("When preparing future chapters",
        Divergence,"Prioritize changed storylines across chapters",Director);
    internal static readonly AgentRoute Coverage=Question("When preparing future chapters",
        Director,"Select upcoming scenes for this viewpoint",Continuity);
    internal static readonly AgentRoute RecallChapters=Read("When preparing future chapters",
        Memory,"Locate earlier decisions that affect later passages",Continuity);
    internal static readonly AgentRoute Openings=Read("When preparing future chapters",
        World,"Resolve openings against current conditions",Continuity);
    internal static readonly AgentRoute Review=Question("When preparing future chapters",
        Reviewer,"Verify changes to this chapter",Continuity);
    internal static readonly AgentRoute ConfirmedHead=Notice("When preparing future chapters",
        Continuity,"Reconcile upcoming chapters with the saved reading",Orchestrator);
    internal static readonly AgentRoute ExtendRange=Read("When preparing future chapters",
        PersonalEdition,"Extend this reading’s chapter coverage",Director);

    // When a chapter plan is ready
    internal static readonly AgentRoute PlanReady=Notice("When a chapter plan is ready",
        Orchestrator,"Private chapter plan ready",Continuity);

    // Before a creative intervention
    internal static readonly AgentRoute Permission=Question("Before a creative intervention",
        Author,"Check the author’s permissions for this action",Orchestrator);

    // On a custom request
    internal static readonly AgentRoute CompatiblePhrases=Question("On a custom request",
        Memory,"Find unambiguous wording among visible choices",ReaderInterpreter);
    internal static readonly AgentRoute MatchRequest=Question("On a custom request",
        ReaderInterpreter,"Match the request to a visible choice",Orchestrator);
    internal static readonly AgentRoute VisibleConditions=Question("On a custom request",
        World,"Identify observable conditions for this request",ReaderInterpreter);
    internal static readonly AgentRoute InterpretRequest=Question("On a custom request",
        ReaderInterpreter,"Interpret the request in context",Orchestrator);

    // During a conversation
    internal static readonly AgentRoute ListenerStance=Question("During a conversation",
        Social,"Check how this listener can respond",Characters);
    internal static readonly AgentRoute RelationshipDelivery=Question("During a conversation",
        Relationships,"Review shared turning points and repairs",Social);
    internal static readonly AgentRoute QualifyReport=Question("During a conversation",
        Propagation,"Check the speaker’s basis for reported claims",Social);
    internal static readonly AgentRoute ActiveProject=Question("During a conversation",
        Agency,"Check progress and time remaining on personal projects",Planning);
    internal static readonly AgentRoute ListenerPressure=Question("During a conversation",
        Planning,"Check existing obligations",Emotions);
    internal static readonly AgentRoute ListenerDelivery=Question("During a conversation",
        Emotions,"Resolve outward expression",Social);
    internal static readonly AgentRoute ReadConduct=Question("During a conversation",
        Interpretation,"Weigh this listener’s own observations",Social);
    internal static readonly AgentRoute CheckPattern=Question("During a conversation",
        Expectations,"Recheck expectations against recent conduct",Interpretation);
    internal static readonly AgentRoute CheckAppeal=Question("During a conversation",
        Resistance,"Check boundaries and practical constraints",Social);
    internal static readonly AgentRoute OtherActivity=Question("During a conversation",
        ParallelActivity,"Check the listener’s story clock",Resistance);
    internal static readonly AgentRoute PriorContact=Question("During a conversation",
        PeerDialogue,"Check receipt of earlier peer exchanges",ParallelActivity);
    internal static readonly AgentRoute ResumeConversation=Question("During a conversation",
        Conversation,"Check the last delivered reply",Social);

    // When a reader changes an intention
    internal static readonly AgentRoute Amend=Question("When a reader changes an intention",
        Intentions,"Review this reader’s private intention",Orchestrator);

    // At the ending
    internal static readonly AgentRoute PivotalChoices=Question("At the ending",
        Memory,"Find decisions that shaped the ending",Ending);
    internal static readonly AgentRoute CloseReading=Question("At the ending",
        Ending,"Prepare a reflection on this reading",Orchestrator);

    // When weighing a callback
    internal static readonly AgentRoute FollowUp=Question("When weighing a callback",
        Memory,"Resume confirmed narrative handoffs",Payoff);
    internal static readonly AgentRoute Rank=Question("When weighing a callback",
        Payoff,"Weigh timing, earlier choices and unresolved promises",Opportunities);

    // When a passage or reflection needs evidence
    internal static readonly AgentRoute TraceCauses=Read("When a passage or reflection needs evidence",
        Causality,"Trace dependencies for this passage",Memory);
    internal static readonly AgentRoute EarlierDecisions=Question("When a passage or reflection needs evidence",
        Memory,"Find relevant earlier decisions",Continuity,Director,Journal,Opportunities);
    internal static readonly AgentRoute PresentOpportunities=Read("When a passage or reflection needs evidence",
        World,"Check opportunities still open here",Threads);
    internal static readonly AgentRoute VisibleThreads=Question("When a passage or reflection needs evidence",
        Threads,"Connect the current scene to unfinished business",Director,Journal);
    internal static readonly AgentRoute CharacterVoice=Read("When a passage or reflection needs evidence",
        Characters,"Check the viewpoint’s voice",Director,Journal,Continuity);

    // On reaching a new passage
    internal static readonly AgentRoute CorrectArrival=Question("On reaching a new passage",
        Continuity,"Reconcile the reached passage",Orchestrator);
    internal static readonly AgentRoute CheckCorrection=Question("On reaching a new passage",
        Reviewer,"Verify the proposed corrections",Continuity);
    internal static readonly AgentRoute DirectArrival=Question("On reaching a new passage",
        Director,"Consider pacing and earlier choices",Orchestrator);
    internal static readonly AgentRoute CheckBeat=Question("On reaching a new passage",
        Reviewer,"Verify the literary suggestion",Director);

    // When considering a literary intervention
    internal static readonly AgentRoute WitnessedDifferences=Question("When considering a literary intervention",
        Irony,"Compare witnessed statements with direct observations",Opportunities);
    internal static readonly AgentRoute Unanswered=Question("When considering a literary intervention",
        Omissions,"Check witnessed opportunities and expiry",Opportunities);
    internal static readonly AgentRoute Find=Question("When considering a literary intervention",
        Opportunities,"Find meaningful recurrences and unfinished business",Director);

    // When composing or reviewing prose
    internal static readonly AgentRoute ComposeOutcome=Question("When composing or reviewing prose",
        Prose,"Compose the resolved action",Orchestrator);
    internal static readonly AgentRoute DirectOutcome=Question("When composing or reviewing prose",
        Director,"Set pace and voice",Prose);
    internal static readonly AgentRoute RecallForOutcome=Question("When composing or reviewing prose",
        Memory,"Recall relevant events",Prose);
    internal static readonly AgentRoute ExpressOutcome=Question("When composing or reviewing prose",
        Characters,"Choose viewpoint and expression",Prose);
    internal static readonly AgentRoute VisibleBehaviour=Question("When composing or reviewing prose",
        Social,"Identify observable reactions",Characters);
    internal static readonly AgentRoute CheckDraftContinuity=Question("When composing or reviewing prose",
        Continuity,"Verify the draft against the outcome",Prose);
    internal static readonly AgentRoute CheckPossessions=Question("When composing or reviewing prose",
        World,"Confirm object positions and custody",Continuity);
    internal static readonly AgentRoute ReviewDraft=Question("When composing or reviewing prose",
        Reviewer,"Assess the proposed prose",Prose);
    internal static readonly AgentRoute RequestRevision=Question("When composing or reviewing prose",
        Prose,"Plan a targeted revision",Reviewer);

    // When a reminder is requested
    internal static readonly AgentRoute ConsiderReminder=Question("When a reminder is requested",
        Reflection,"Assess a private reminder",Orchestrator);

    // When continuing a linked volume
    internal static readonly AgentRoute ContinueSeries=Question("When continuing a linked volume",
        Series,"Reconcile the approved links between volumes",Orchestrator);

    // Before saving a decision
    internal static readonly AgentRoute AssessTurn=Question("Before saving a decision",
        Simulation,"Check downstream effects before committing",Orchestrator);

    // When opening the evaluation lab
    internal static readonly AgentRoute CompareWording=Read("When opening the evaluation lab",
        Evaluation,"Prepare blind comparisons of reached wording",Orchestrator);

    // After the displayed page settles
    internal static readonly AgentRoute PlaceArtwork=Read("After the displayed page settles",
        PhotoEstimator,"Assess the visible scene and inset anchors",Media);
    internal static readonly AgentRoute PlanPageMix=Read("After the displayed page settles",
        SoundEstimator,"Estimate cue timing, loops and layer variation",Media);
    internal static readonly AgentRoute AssessPage=Question("After the displayed page settles",
        Media,"Plan media for the displayed words",Orchestrator);

    // After mixing the approved audio
    internal static readonly AgentRoute EstimateMix=Question("After mixing the approved audio",
        SoundEstimator,"Check cue placement and playback layers",Media);

    // While preparing visible choices
    internal static readonly AgentRoute PreparationOrder=Read("While preparing visible choices",
        Optimizer,"Plan local work for visible choices",Orchestrator);

    // When checking literary quality
    internal static readonly AgentRoute CompareChapters=Question("When checking literary quality",
        LongForm,"Compare delivered scenes and chapters with the author’s voice",Quality);
    internal static readonly AgentRoute EvaluatePassages=Question("When checking literary quality",
        Quality,"Check recent passages for voice drift and repetition",Director,Reviewer);

    // When the reader requests sound
    internal static readonly AgentRoute AudibleSources=Question("When the reader requests sound",
        World,"Identify audible sources on this page",Media);
    internal static readonly AgentRoute Mix=Question("When the reader requests sound",
        Continuity,"Check masking, weather and stopped sounds",Media);
    internal static readonly AgentRoute SelectCues=Question("When the reader requests sound",
        Media,"Direct sound for this page",Orchestrator);
    internal static readonly AgentRoute Texture=Question("When the reader requests sound",
        Media,"Refine the approved sound layers",Orchestrator);

    // When a group confirms a move
    internal static readonly AgentRoute CheckTime=Question("When a group confirms a move",
        Chronology,"Verify shared time against the confirmed decision",World);
    internal static readonly AgentRoute Resolve=Question("When a group confirms a move",
        World,"Apply the current reader’s confirmed move",Orchestrator);

    internal static readonly AgentRoute MapEdition=Question("During edition preparation",
        Geography,"Resolve cited settings and check map coverage",Orchestrator);

    internal static IReadOnlyList<AgentRoute> All { get; }=routes.AsReadOnly();

    internal static IReadOnlyList<AgentContact> Describe(IReadOnlyList<AgentExchange> exchanges)
    {
        // Match the exact task. An answer to a memory lookup must not imply
        // that the same agent has reviewed a journal or a future chapter.
        var observed=exchanges.ToLookup(e=>(e.Sender,e.Recipient,e.Topic,e.Kind));
        var result=new List<AgentContact>();
        foreach (var route in All)
        foreach (var role in route.Senders)
        {
            var sender=AgentNames.Display(role);
            var recipient=AgentNames.Display(route.Recipient);
            var events=observed[(sender,recipient,route.Topic,route.Kind)];
            result.Add(new(route.When,sender,recipient,route.Topic,route.Kind,
                events.MaxBy(e=>e.StartedAt)?.Status,events.Count()));
        }
        return result.AsReadOnly();
    }
}
