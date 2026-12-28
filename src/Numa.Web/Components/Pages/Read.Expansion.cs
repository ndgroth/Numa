using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class Read
{
    [CascadingParameter] private Task<AuthenticationState>? Authentication { get; set; }
    private bool signedIn;
    private bool preferOriginal;
    private bool expanding;
    private bool ConfirmedAdult => signedIn && view is { AudienceAge: >=18 } current &&
        confirmedReading==current.Id && openedNotice==(current.Id,current.Revision);

    // Alternate text has its own pagination. Never reuse authored word
    // windows, source cuts or the user's note offsets with an expansion.
    internal static bool ExpansionEnabled(ReadingView reading,bool confirmedAdult,bool brief) =>
        confirmedAdult && !brief && reading is { AudienceAge: >=18, ExpansionAvailable:true,
            Generation: { Mode:GenerationMode.FullyDynamic,Explicit:true }, Personas.Count:0,
            SourceSegments.Count:0, ChoiceWindows:null };

    private bool CanPresentExpansion => view is {} current && ExpansionEnabled(current,ConfirmedAdult,brief);
    private bool HasSavedExpansion => view is {} current && ExpansionEnabled(current,signedIn && !NeedsConfirmation,false)
        && !string.IsNullOrWhiteSpace(current.ExplicitPassage);
    private bool Expanded => CanPresentExpansion && !preferOriginal && !string.IsNullOrWhiteSpace(view?.ExplicitPassage);
    private bool AlternateText => brief || Expanded || treatmentText!=null;

    private void ToggleExpansion(ReadingView displayed)
    {
        if (busy || review!=null || checkingReview || !ReferenceEquals(displayed,view) ||
            !CanPresentExpansion || string.IsNullOrWhiteSpace(displayed.ExplicitPassage)) return;
        ApplyTreatment(null,false);
        preferOriginal=!preferOriginal;
        ResetPresentation();
    }

    private void ResetPresentation()
    {
        boundPage=null;
        focusScene=true;
        imageRequested=0;
        // The browser may have released the previous image URL, or an old
        // generation request may still be completing after a version switch.
        illustration.Show(null);
        if (!HideArt) illustration.Show(view,sourceSegment,MediaToken);
    }

    private async Task ExpandCurrent(ReadingView displayed)
    {
        if (!CanPresentExpansion || busy || expanding || panel!=ReaderTab.Read ||
            !ReferenceEquals(displayed,view) || !displayed.CanExpand || displayed.ExplicitPassage!=null ||
            displayed.Ended || review!=null || checkingReview) return;
        expanding=true;
        ApplyTreatment(null,false);
        preferOriginal=false;
        try { await Update((library,current)=>library.ExpandAsync(current.Id,current.Revision)); }
        finally { expanding=false; }
    }
}
