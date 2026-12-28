namespace Numa.Core;

public sealed partial class ScenePerson
{
    private bool reviewedSpeech, reviewedHearing, reviewedSight;
    internal bool LocalAddress { get; private set; }
    internal bool ReviewedSpeaker => reviewedSpeech;

    internal ScenePerson WithContact(ScenePerson review, bool local)
    {
        var copy = (ScenePerson)MemberwiseClone();
        copy.reviewedSpeech = review.CanConverse;
        copy.reviewedHearing = review.HearsSpeech;
        copy.reviewedSight = review.ObservesActions;
        copy.LocalAddress = copy.Masked = local;
        copy.displayName = review.Name;
        copy.displayAliases = [];
        copy.subjectName = review.SubjectName;
        return copy;
    }
    private string? displayName;
    private List<string>? displayAliases;
    private string? subjectName;
    internal bool Masked { get; private set; }

    internal ScenePerson AsKnown(CharacterExperience? identity,CharacterExperience? viewpoint)
    {
        if (LocalAddress || identity==null && viewpoint==null) return this;
        var person = (ScenePerson)MemberwiseClone();
        person.subjectName = viewpoint?.Detail;
        if (identity != null)
        {
            person.Masked = identity.State != "recognized";
            person.displayName = identity.Detail;
            person.displayAliases = [..identity.Aliases ?? []];
        }
        return person;
    }
}

public sealed partial class Scene
{
    private Scene? originalRoster;
    private IReadOnlyDictionary<string, IReadOnlyList<string>>? departures;

    // A reviewed address can add a conversation to an existing passage.
    // It does not retroactively redact a reveal in a published choice.
    internal bool AddedAfterPublication(string id, StoryAction action) =>
        originalRoster != null && !originalRoster.People.Exists(p => p.Id == id) &&
        originalRoster.Actions.Exists(a => ReferenceEquals(a, action));

    internal Scene WithDepartures(IReadOnlyDictionary<string, IReadOnlyList<string>> limits)
    {
        var copy = (Scene)MemberwiseClone();
        copy.departures = limits;
        return copy;
    }

    internal bool LeftDuringVisit(Reading state, string actorId)
    {
        if (departures == null || state.SceneId != Id) return false;
        int revision = state.Revision;
        foreach (var turn in state.Turns.TakeLast(4096).Reverse())
        {
            if (turn.Revision != revision-- || turn.FromSceneId != Id || turn.SceneId != Id) break;
            if (turn.Minute <= state.Minute && turn.Attempt?.Result is not ("failure" or "partial") &&
                turn.Interior == null && departures.TryGetValue(turn.ActionId, out var people) &&
                people.Contains(actorId) && Actions.FirstOrDefault(a => a.Id == turn.ActionId) is { } action &&
                PersonalSignal.Performed(this, action, turn)) return true;
        }
        return false;
    }
    internal Scene WithContacts(IReadOnlyList<ScenePerson> additions)
    {
        // The register already confirms the exact role in this chapter.
        // A shorter form of that name can identify the same person. A
        // different name or a job title cannot confer that knowledge.
        static bool Named(string display, string? role)
        {
            if (string.IsNullOrWhiteSpace(role)) return false;
            var words = StoryEngine.NormalizeWords(role).Split(' ');
            var name = StoryEngine.NormalizeWords(display).Split(' ');
            return name.Length > 0 && name.All(part => words.Contains(part)) &&
                (name.Contains(words[^1]) || name.Contains(words[0]) && words[0].Length >= 3);
        }
        var copy = (Scene)MemberwiseClone();
        copy.originalRoster = this;
        copy.currentPeople = [.. People];
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var person in additions)
        {
            if (string.IsNullOrWhiteSpace(person.Id) || person.Id == ViewpointId ||
                !ids.Add(person.Id) || !person.HearsSpeech)
                throw new InvalidDataException("Invalid reviewed contact.");
            int position = copy.currentPeople.FindIndex(p => p.Id == person.Id);
            bool local = !Named(person.Name, CastProfiles?.GetValueOrDefault(person.Id)?.Name) ||
                !string.IsNullOrEmpty(person.SubjectName) && !Named(person.SubjectName, ViewpointName);
            if (position >= 0)
                copy.currentPeople[position] = People[position].WithContact(person, local);
            else
                copy.currentPeople.Add(new ScenePerson
                {
                    Id = person.Id, Name = person.Name, SubjectName = person.SubjectName
                }.WithContact(person, local));
        }
        return copy;
    }
    private List<ScenePerson>? currentPeople;
    internal Scene Canonical => basis ?? this;
    internal ScheduleIndex? Schedules { get; set; }

    // At publication verify a way forward even when every scheduled
    // participant has left. Use the same cast rules as a live turn.
    internal HashSet<string>? ScheduleDependentActions()
    {
        if (Schedules == null || Ending) return null;
        var empty = new Reading { SceneId = Id };
        var projected = (Scene)MemberwiseClone();
        projected.basis = this;
        projected.currentPeople = People.Where(p => !Schedules.Scheduled(p.Id)).ToList();
        return Actions.Where(action => !CharacterReality.Eligible(projected, empty, action))
            .Select(action => action.Id).ToHashSet(StringComparer.Ordinal);
    }

    private Scene ProjectCast(Reading state,Scene? copy)
    {
        if (departures == null && Schedules == null && World?.Reality is not { Identities.Count:>0 } and not { Encounters.Count:>0 } &&
            (People.Count==0 || state.ExperienceHistory.Count==0)) return copy ?? this;
        var roster = new List<ScenePerson>();
        var changed = false;
        foreach (var person in People)
        {
            if (!CharacterReality.ActorPresent(this,state,person.Id)) { changed=true; continue; }
            var known = person.AsKnown(CharacterReality.Identity(state,ViewpointId,person.Id),
                CharacterReality.Identity(state,person.Id,ViewpointId));
            roster.Add(known);
            changed |= !ReferenceEquals(known,person);
        }
        if (!changed) return copy ?? this;
        copy ??= (Scene)MemberwiseClone();
        copy.basis = this;
        copy.currentPeople = roster;
        return copy;
    }
}

public static partial class CharacterReality
{
    internal static CharacterExperience? Identity(Reading state,string viewer,string subject) =>
        state.ExperienceHistory.FindLast(e=>e.Kind=="identity" && e.ActorId==viewer && e.SubjectId==subject &&
            e.Revision<=state.Revision && e.Minute<=state.Minute);

    public static bool Masked(Scene scene,Reading state,string actorId) =>
        scene.Canonical.People.Exists(p => p.Id == actorId && p.LocalAddress) ||
        Identity(state,scene.ViewpointId,actorId) is { State:not "recognized" };

    public static bool CastChanged(Scene scene,Reading state) =>
        scene.Canonical.People.Any(p=>Masked(scene,state,p.Id) || !ActorPresent(scene,state,p.Id));

    public static bool ActorPresent(Scene scene,Reading state,string actorId)
    {
        if (actorId==scene.ViewpointId) return true;
        if (scene.Schedules != null && !scene.Schedules.Available(state, actorId, scene, state.Minute)) return false;
        return InEncounter(scene, state, actorId);
    }

    internal static bool InEncounter(Scene scene, Reading state, string actorId)
    {
        if (actorId==scene.ViewpointId) return true;
        if (!scene.Canonical.People.Any(p=>p.Id==actorId) || scene.Canonical.LeftDuringVisit(state,actorId)) return false;
        var first = scene.World?.Reality?.Encounters.FirstOrDefault(e=>e.ActorId==actorId && e.Kind is "enter" or "exit");
        if (first == null) return true;
        var last = state.ExperienceHistory.FindLast(e=>e.SceneId==scene.Id && e.Kind=="encounter" &&
            e.SubjectId==actorId && e.State is "enter" or "exit" &&
            e.Revision<=state.Revision && e.Minute<=state.Minute);
        return last == null ? first.Kind!="enter" : last.State=="enter";
    }

    public static bool Interrupted(Reading state) =>
        state.ExperienceHistory.AsEnumerable().Reverse().TakeWhile(e=>e.Revision==state.Revision)
            .Any(e=>e.Kind=="encounter" && e.State=="interrupt" ||
                e.State=="expired" && e.Narrative is { VisibleToReader:true,Automatic:false });

    public static string ContactId(Scene scene,ScenePerson person) =>
        person.Masked ? $"alias:{scene.Canonical.People.FindIndex(p=>p.Id==person.Id)}" : person.Id;

    public static string Contact(Scene scene,string target) =>
        target.StartsWith("alias:",StringComparison.Ordinal)
            ? scene.People.Find(p=>p.Masked && ContactId(scene,p)==target)?.Id ??
                throw new InvalidOperationException("That contact is no longer available.")
            : target;

    internal static bool Concealed(Scene scene,Reading state,string text,bool hideAbsent=true,string? remoteContact=null) =>
        Concealed(scene, state, text, hideAbsent, remoteContact, null);

    private static bool Concealed(Scene scene, Reading state, string text, bool hideAbsent, string? remoteContact,
        StoryAction? publishedAction)
    {
        if (state.ExperienceHistory.Count==0 && scene.World?.Reality==null && scene.Schedules==null &&
            !scene.Canonical.People.Exists(p => p.LocalAddress)) return false;
        string? normalized = null;
        bool Names(string name) => (normalized ??= " "+StoryEngine.MatchText(text)+" ")
            .Contains(" "+StoryEngine.MatchText(name)+" ",StringComparison.Ordinal);
        foreach (var person in scene.Canonical.People)
        {
            var active = scene.People.Find(p=>p.Id==person.Id);
            if (active!=null && !active.Masked ||
                active==null && (!hideAbsent || remoteContact == person.Id) && !Masked(scene,state,person.Id)) continue;
            if (publishedAction != null && active is { LocalAddress: true } &&
                scene.Canonical.AddedAfterPublication(person.Id, publishedAction) &&
                Identity(state,scene.ViewpointId,person.Id) is not { State: not "recognized" }) continue;
            foreach (var name in person.Aliases.Append(person.Name).Append(scene.CastProfiles?.GetValueOrDefault(person.Id)?.Name).OfType<string>())
                if (!name.Equals(active?.Name,StringComparison.OrdinalIgnoreCase) &&
                    active?.Aliases.Contains(name,StringComparer.OrdinalIgnoreCase)!=true && Names(name)) return true;
        }
        return false;
    }

    internal static bool Eligible(Scene scene,Reading state,StoryAction action)
    {
        if (!NarrativeDepth.Eligible(scene,state,action)) return false;
        var rules = scene.World?.Reality;
        if (rules==null && state.ExperienceHistory.Count==0 && scene.Schedules==null &&
            !scene.Canonical.People.Exists(p => p.LocalAddress)) return true;
        bool Missing(string id) => scene.Canonical.People.Any(p=>p.Id==id) && !scene.People.Any(p=>p.Id==id);
        var recipient = Correspondence.RemoteContact(state, scene.ViewpointId, action);
        bool Hidden(string text) => Concealed(scene, state, text, true, recipient, action);
        if (action.Speech.Any(s=>Missing(s.CharacterId)) || action.Account!=null && Missing(action.Account.SpeakerId) ||
            action.Exchange!=null && Missing(action.Exchange.PersonId) || action.EmotionalEffect!=null && Missing(action.EmotionalEffect.CharacterId) ||
            action.Handoff!=null && (Missing(action.Handoff.FromId) || Missing(action.Handoff.ToId)) ||
            Hidden(action.Label) || Hidden(action.Passage) || action.Aliases.Any(Hidden)) return false;
        return rules?.Gates.Any(g=>g.ActionId==action.Id && !Meets(state,scene.ViewpointId,g.Requires)) != true;
    }
}
