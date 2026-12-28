using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    // Do not put actor state, scores, evidence or reasons into the provider
    // payload. Even a private discrepancy yields only a stylistic constraint.
    internal static string ViewpointPhrasing(ProfileWritingView view, bool dialogue = false)
    {
        if (view == default) return "";
        var focus = view.Focus switch
        {
            ViewpointFocus.Immediate => "Lead with the nearest visible action or the exact point just raised. Omit optional background. ",
            ViewpointFocus.Detail => "Use one already supplied concrete detail to anchor the phrasing. ",
            ViewpointFocus.Consequence => "Emphasize the practical consequence already present in the evidence. ",
            ViewpointFocus.People => "Give an already observable human response priority over scenery. ",
            _ => ""
        };
        var reasoning = view.Reasoning switch
        {
            ViewpointReasoning.Observe => "Stay with immediate observations. Omit interpretation. ",
            ViewpointReasoning.Qualify => "Keep doubts and qualifications explicit wherever the evidence leaves a question open. ",
            ViewpointReasoning.Compare => "Where a connection is already stated, place the clue before its implication. ",
            ViewpointReasoning.Practical => "Keep the means and the result close together. ",
            _ => ""
        };
        var diction = view.Diction switch
        {
            ViewpointDiction.Familiar => "Use ordinary words in the established register. ",
            ViewpointDiction.Exact => "Prefer the precise verbs and nouns already available here. ",
            ViewpointDiction.Extended => "Allow a longer clause when it clarifies an existing relation. ",
            _ => ""
        };
        var surface = view.RestrainedDisplay || view.Reserved ?
            "Keep the outward delivery restrained. Leave the reason for the tone unstated. " : "";
        var guidance = focus + reasoning + diction + surface;
        if (guidance.Length == 0) return "";
        return "\n" + (dialogue ? "In the spoken line only, within the listener's shared evidence. " :
            "Within the viewpoint's visible evidence and the approved action. ") + guidance +
            "Choose emphasis only. Retain all required facts, limits, and quotations.\n";
    }

    // The critic is independent of the private assessment. It sees only
    // the same grounded resolution and the candidate under review.
    internal const string CharacterReview = """

        Check who could have observed each detail and who actually uttered any promise.
        Reject unsupported certainty, newly invented agreements and abrupt changes of attitude
        with no cause here. A polite answer can coexist with a firm refusal. A public manner
        can differ from private feeling. Never require an explanation of an unspoken motive.
        Allow a change of register if the supplied event, audience or quoted wording supports it.
        """;
}
