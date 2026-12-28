using System.Text.Json.Serialization;

namespace Numa.Core;

// An option may advance one person's interests at another's expense.
// The choice itself makes no promise and grants no knowledge to either side.
public sealed record InitiativeAlignment(string BackId,string RivalId);

public sealed partial record Initiative
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public InitiativeAlignment? Alignment { get; init; }

    internal void ValidateAlignment(BookEdition book,StoryEventRule rule,Scene site)
    {
        if (Alignment is not { } sides) return;
        bool Other(string id) => !string.IsNullOrWhiteSpace(id) && id != rule.ActorId &&
            id != site.ViewpointId && site.People.Any(p => p.Id == id);
        if (book.FormatVersion < BookEdition.SocietyFormat || rule.ActorId == site.ViewpointId ||
            sides.BackId == sides.RivalId || !Other(sides.BackId) || !Other(sides.RivalId))
            throw new BookValidationException($"'{rule.Id}' needs two distinct local parties for a format 37 alignment.");
    }

    internal decimal? AlignmentScore(Reading perspective,string actor)
    {
        if (Alignment is not { } sides) return 0;
        if (!StrategyStep.WillCooperate(perspective,actor,sides.BackId) ||
            CharacterReality.Identity(perspective,actor,sides.RivalId) is { State:not "recognized" })
            return null;

        // The acting character can weigh loyalties and reports they received.
        // Neither another person's attitude nor a future receipt is available.
        int Standing(string person)
        {
            var opinion = SocialDynamics.Attitude(perspective,actor,person);
            return opinion.Willingness + opinion.Reputation;
        }
        return Math.Clamp(Standing(sides.BackId)-Standing(sides.RivalId),-10,10);
    }
}
