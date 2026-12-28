using Microsoft.JSInterop;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class Read
{
    private Dictionary<string,int> narrativeLevels=new(StringComparer.Ordinal);
    private string? treatmentKey;
    private bool alternateWording;
    private string? treatmentText;
    private string? TreatmentPage=>treatmentText==null ? null : treatmentKey+(alternateWording ? "-live" : "");
    private ReadingTreatment? ShownTreatment => view?.Treatments?.Options.FirstOrDefault(o=>o.Key==treatmentKey);
    private async Task LoadLevelsAsync()
    {
        try
        {
            var stored=await JS.InvokeAsync<Dictionary<string,int>?>("numaTreatmentLevels.read");
            narrativeLevels=CleanLevels(stored);
        }
        catch(JSException) {narrativeLevels=new(StringComparer.Ordinal);}
    }

    private static Dictionary<string,int> CleanLevels(IReadOnlyDictionary<string,int>? levels)=>
        (levels ?? new Dictionary<string,int>()).Where(p=>p.Value is >=0 and <=3 &&
            (p.Key=="all" || LiteraryTreatment.Kinds.ContainsKey(p.Key)))
            .ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);

    private async Task SaveLevelsAsync(Dictionary<string,int> preferences)
    {
        if (busy || review!=null || checkingReview || view?.Treatments==null) return;
        narrativeLevels=CleanLevels(preferences);
        SelectTreatment(view.Treatments.Select(narrativeLevels.GetValueOrDefault("all"),narrativeLevels),false);
        try { await JS.InvokeVoidAsync("numaTreatmentLevels.save",narrativeLevels); }
        catch(JSException) { error="These reading settings apply to this page. Browser storage is unavailable."; }
    }

    private void ApplyTreatment(ReadingTreatment? selected,bool live)
    {
        treatmentKey=selected?.Key;
        alternateWording=live && selected?.Rephrased!=null;
        treatmentText=selected==null ? null : view?.Treatments?.Read(selected,alternateWording);
    }

    private void SelectTreatment(ReadingTreatment? selected,bool live)
    {
        if (busy || review!=null || checkingReview || view?.Treatments is not {} options ||
            selected!=null && !options.Options.Contains(selected)) return;
        preferOriginal=true;
        brief=false;
        ApplyTreatment(selected,live);
        ResetPresentation();
    }

    private async Task Rephrase(ReadingTreatment option)
    {
        if (busy || review!=null || checkingReview || !signedIn || !option.CanRephrase ||
            view?.Treatments?.Options.Contains(option)!=true || option!=ShownTreatment) return;
        var id=view.Id;
        var turn=view.History.Count;
        await Update((library,current)=>library.RephraseAsync(current.Id,current.Revision,option.Kind,option.Level));
        if (view?.Id==id && view.History.Count==turn && ShownTreatment is {Rephrased:not null} changed &&
            changed.Key==option.Key) SelectTreatment(changed,true);
    }
}
