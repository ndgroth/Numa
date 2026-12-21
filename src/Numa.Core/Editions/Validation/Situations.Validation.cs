namespace Numa.Core;

public static partial class Situations
{
    public static void Validate(SituationDefinition definition)
    {
        BookValidator.Identifier(definition.Id,"situation.id");
        BookValidator.Identifier(definition.SubjectId,"situation.subjectId");
        if (definition.CounterpartyId is { } other) BookValidator.Identifier(other,"situation.counterpartyId");
        if (definition.SubjectId == definition.CounterpartyId || !Text(definition.Label,120) ||
            definition.Unit is not null && !Text(definition.Unit,40) ||
            definition.Kind is not null && !Text(definition.Kind,80) ||
            definition.Evidence is not null && !Text(definition.Evidence,500) ||
            definition.Minimum > definition.Maximum ||
            definition.InitialValue is decimal initial && !InBounds(definition,initial))
            throw new BookValidationException($"Invalid subject, scale or starting value for '{definition.Id}'.");
        ValidateAudience(definition.Id,definition.KnownTo);
        if (definition.Levels is not { Count: <= 64 })
            throw new BookValidationException($"'{definition.Id}' needs a list of up to 64 levels.");
        decimal? previous = null;
        foreach (var level in definition.Levels)
        {
            if (level is null || !Text(level.Label,180) || level.From <= previous || level.From > definition.Maximum)
                throw new BookValidationException($"'{definition.Id}' needs ordered, distinct level thresholds.");
            previous = level.From;
        }
        if (!definition.ShowValue && (definition.Minimum is null || definition.Levels.Count == 0 ||
            definition.Levels[0].From > definition.Minimum))
            throw new BookValidationException($"'{definition.Id}' needs a named level covering its minimum.");
    }

    public static void Validate(SituationDefinition definition, SituationChange change)
    {
        var operations = (change.Set.HasValue ? 1 : 0) + (change.Initialize.HasValue ? 1 : 0) +
            (change.Delta.HasValue ? 1 : 0) + (change.Close ? 1 : 0) + (change.Observe ? 1 : 0);
        if (definition.Id != change.SituationId || operations != 1 || change.Delta == 0 ||
            (change.Set ?? change.Initialize) is decimal value && !InBounds(definition,value) ||
            change.Follows is decimal expected && (change.Set is null || !InBounds(definition,expected)) ||
            change.Evidence is not null && !Text(change.Evidence,500))
            throw new BookValidationException($"'{definition.Id}' requires exactly one valid situation update.");
        ValidateAudience(definition.Id,change.KnownTo);
    }

    private static void ValidateAudience(string id, IReadOnlyList<string>? audience)
    {
        if (audience is null) return;
        if (audience.Count > 64 || audience.Distinct(StringComparer.Ordinal).Count() != audience.Count)
            throw new BookValidationException($"'{id}' requires up to 64 distinct observers.");
        foreach (var actor in audience) BookValidator.Identifier(actor,"situation.knownTo");
    }

    private static bool Text(string? text,int length) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= length && !text.Any(char.IsControl);
}

internal static partial class BookValidator
{
    private static void ValidateSituations(BookEdition book)
    {
        if (book.Situations is not { Count: <= 2048 } || book.Situations.Count > 0 && book.FormatVersion < 4)
            throw new BookValidationException("Situation definitions require format 4 and a maximum of 2,048 entries.");
        var index = Index(book.Situations,d => d.Id,"situations");
        book.SituationsById = index;
        var cast = book.Characters.Select(c => c.Id).Concat(book.Scenes.Select(s => s.ViewpointId))
            .Concat(book.Scenes.SelectMany(s => s.People.Select(p => p.Id))).ToHashSet(StringComparer.Ordinal);
        void CheckPeople(string id, IReadOnlyList<string>? audience)
        {
            if (audience?.Any(person => !cast.Contains(person)) == true)
                throw new BookValidationException($"'{id}' refers to an unknown situation observer.");
        }
        foreach (var definition in index.Values)
        {
            Situations.Validate(definition);
            if (!cast.Contains(definition.SubjectId) || definition.CounterpartyId is { } other && !cast.Contains(other))
                throw new BookValidationException($"'{definition.Id}' needs an established subject and counterparty.");
            CheckPeople(definition.Id,definition.KnownTo);
        }
        foreach (var scenario in book.Scenarios)
        {
            CheckChanges(scenario.SituationChanges,scenario.Id);
            if (scenario.SituationChanges.Any(c => !c.Initialize.HasValue && !c.Set.HasValue))
                throw new BookValidationException($"'{scenario.Id}' needs explicit starting values.");
        }
        foreach (var scene in book.Scenes)
        {
            foreach (var track in scene.World?.Development ?? [])
                if (track.Condition != null) CheckRequirements([track.Condition],scene.Id);
            foreach (var law in scene.World?.Laws ?? [])
            {
                if (law.RequiresSituation != null) CheckRequirements([law.RequiresSituation],scene.Id);
                if (law.Adjustment is not { } delta) continue;
                CheckChanges([delta.Change(scene)],scene.Id);
                var definition=index[delta.SituationId];
                if (definition.SubjectId!=scene.ViewpointId || !definition.ShowValue ||
                    (delta.Delta<0 ? definition.Minimum==null : definition.Maximum==null))
                    throw new BookValidationException($"'{law.Key}' requires a bounded quantity of the active character.");
            }
            CheckChanges(scene.SituationChanges,scene.Id,onEntry:true);
            if (scene.SituationChanges.Any(c => c.Delta.HasValue))
                throw new BookValidationException($"Use an action or event for relative adjustments in '{scene.Id}'.");
            if (scene.SourceSituations.Count == 0) continue;
            if (scene.ViewpointId != "source-narrator" || scene.Ending || scene.SourceSituations.Count > 256)
                throw new BookValidationException($"Invalid source situations in '{scene.Id}'.");
            var prior = 0;
            var unique = new HashSet<(int,string)>();
            foreach (var point in scene.SourceSituations)
            {
                if (point?.Change is not { } change || point.Quote is not { Length: > 0 and <= 350 } ||
                    point.EndOffset < prior || point.EndOffset < point.Quote.Length || point.EndOffset > scene.Passage.Length ||
                    !scene.Passage.AsSpan(0,point.EndOffset).EndsWith(point.Quote,StringComparison.Ordinal) ||
                    !unique.Add((point.EndOffset,change.SituationId)) ||
                    !change.Initialize.HasValue && !change.Follows.HasValue)
                    throw new BookValidationException($"'{scene.Id}' needs ordered, cited source observations.");
                CheckChanges([change],scene.Id,onEntry:true);
                prior = point.EndOffset;
            }
        }
        foreach (var action in book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action)))
        {
            CheckChanges(action.SituationChanges,action.Id);
            CheckRequirements(action.SituationRequires,action.Id);
            CheckForecast(action.Forecast, action.Id);
        }
        foreach (var rule in book.EventRules)
        {
            CheckChanges(rule.SituationChanges,rule.Id);
            CheckRequirements(rule.SituationRequires,rule.Id);
            if(rule.Crossing is { } condition) CheckRequirements([condition],rule.Id);
            CheckForecast(rule.Forecast, rule.Id);
            if (rule.LocationIndependent && (rule.SituationChanges.Count == 0 || rule.Add.Count > 0 ||
                rule.Remove.Count > 0 || rule.Witnesses.Count > 0 || rule.Discoveries.Count > 0))
                throw new BookValidationException($"'{rule.Id}' needs a physical site for effects beyond situation changes.");
        }

        void CheckForecast(PlanForecast? forecast, string source)
        {
            if (forecast?.Outcomes is { Count: <= 12 } outcomes)
                foreach (var outcome in outcomes)
                    if (outcome?.Situation is { } test) CheckRequirements([test], source);
        }

        void CheckChanges(IReadOnlyList<SituationChange> changes,string source,bool onEntry=false)
        {
            if (changes is not { Count: <= 32 })
                throw new BookValidationException($"'{source}' supports up to 32 situation changes.");
            if (changes.Count == 0) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var change in changes)
            {
                if (change?.SituationId is not { } id || !seen.Add(id) || !index.TryGetValue(id,out var definition))
                    throw new BookValidationException($"'{source}' needs distinct, defined situation changes.");
                Situations.Validate(definition,change);
                if (!onEntry && change.Follows.HasValue)
                    throw new BookValidationException($"'{source}' can only follow earlier source values on scene entry.");
                CheckPeople(id,change.KnownTo);
            }
        }

        void CheckRequirements(IReadOnlyList<SituationRequirement> requirements,string source)
        {
            if (requirements is not { Count: <= 32 })
                throw new BookValidationException($"'{source}' supports up to 32 situation requirements.");
            if (requirements.Count == 0) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in requirements)
                if (r?.SituationId is not { } id || !seen.Add(id) || !index.TryGetValue(id,out var d) ||
                    r.AtLeast > r.AtMost || r.AtLeast > d.Maximum || r.AtMost < d.Minimum ||
                    r.Active == false && (r.AtLeast.HasValue || r.AtMost.HasValue))
                    throw new BookValidationException($"'{source}' needs compatible, defined situation requirements.");
        }
    }
}
