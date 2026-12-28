using Numa.Core;

namespace Numa.Web.Services;

public sealed partial record ProfileDashboard
{
    internal Lazy<ProfileInterior> InnerLife { get; private set; } = null!;
    internal void IncludeInnerLife(BookEdition book, Reading state) =>
        InnerLife = new(() => ProfileTimeline.InnerLife(book, state, ActorId, TargetId));
}
