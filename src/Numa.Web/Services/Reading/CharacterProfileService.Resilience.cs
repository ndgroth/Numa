using Numa.Core;

namespace Numa.Web.Services;

public sealed partial record ProfileDashboard
{
    internal ProfileStrain Strain { get; private set; } = null!;
    internal IReadOnlyList<ProfilePrinciple> Principles { get; private set; } = [];

    internal void IncludeResilience(BookEdition book, Reading state)
    {
        Strain = ProfileTimeline.Strain(book, state, ActorId);
        Principles = ProfileTimeline.Principles(book, state, ActorId, TargetId);
    }
}
