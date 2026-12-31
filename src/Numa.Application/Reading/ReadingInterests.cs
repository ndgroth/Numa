using Numa.Core;

namespace Numa.Web.Services;

public sealed record InterestSignal(string Preference,double Recent,double History);
public sealed record ReadingInterests(int Decisions,int Groups,IReadOnlyList<InterestSignal> Signals,
    string? FrequentContact,int Interactions,string? Session)
{
    internal static readonly string[] Names=["Exploration","Dialogue","Moving on","Detailed options",
        "Uncertain outcomes","Investigation","Emotional exchanges"];

    // Only contrast the actual displayed alternatives which passed ConfirmChoice.
    // The title, character identities, sentences and option keys never enter a model.
    internal static ReaderSignal? Choice(PublishedBook book,RecordedTurn step,ReadingPreparation.Selection selection)
    {
        if (selection.Candidates.Length is <2 or >4 || step.Typed || !step.SameViewpoint ||
            step.Turn.ActionId!=selection.Action) return null;
        var options=selection.Candidates;
        int chosen=Array.FindIndex(options,c=>c.Id==selection.Action);
        if (chosen<0) return null;
        var values=new List<double[]>();
        foreach (var option in options)
        {
            var a=step.Origin.Actions.Find(x=>x.Id==option.Id)??book.Book.RulesByAction.GetValueOrDefault(option.Id)?.Action;
            if (a==null || RecordedTurn.IsControl(a) || option.Choice.Length!=10) return null;
            var text=step.Before.Menu?.Find(m=>m.Id==option.Id)?.Label??a.Label;
            // Relative detail is a proxy for complexity. Never inspect undisplayed outcomes.
            var words=text[..Math.Min(text.Length,300)].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            double detail=Math.Min(1,words.Length/18d+words.Count(w=>w.Length>=9)/10d);
            values.Add([option.Choice[7],option.Choice[8],option.Choice[9],detail,
                a.Attempt!=null ? 1:0,a.IsWorldRecall || a.Quiet && a.Topic!=null ? 1:0,
                a.IsEmotionalFollowup || a.EmotionalEffect!=null ? 1:0]);
        }
        var vector=new double[ReaderSignal.Width];
        for (int i=0;i<ReaderSignal.Traits;i++)
        {
            var alternative=(values.Sum(row=>row[i])-values[chosen][i])/(values.Count-1);
            vector[i]=Math.Clamp(.5+.5*(values[chosen][i]-alternative),0,1);
        }
        var domain=PredictionDomain.For(book);
        for (int j=0;j<7;j++) vector[7+j]=domain[5+j];
        return new(vector);
    }

    internal static ReadingInterests? Describe(PublishedBook book,SavedRun save,ReaderTaste[] tastes,PreparationOutlook? timing)
    {
        var (center,groups)=ReaderTaste.Match(tastes);
        if (center==null || save.State.Preference!=ReaderPreference.Adaptive) return null;
        int count=tastes.Sum(x=>x.Decisions);
        var signals=Names.Select((name,i)=>new InterestSignal(name,center[i],
            tastes.Sum(x=>x.History[i]*x.Decisions)/count)).ToArray();
        var state=save.State;
        var scene=book.Scene(state.SceneId);
        var contacts=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=state.Revision;i>=Math.Max(1,state.Revision-47);i--)
        {
            if (RecordedTurn.At(book.Book,save,i) is not { SameViewpoint:true,Typed:false } t ||
                !t.HasVerifiedOrigin(book.Book,save) || !NarrativePredictions.SameScope(book.Book,scene,t.Origin.Id) ||
                !NarrativePredictions.SameScope(book.Book,scene,t.Destination.Id) || t.Turn.Offered is not {Count:>1} menu ||
                !menu.Contains(t.Turn.ActionId) || ActionTiming.WasInterrupted(t.Turn) || t.After.Detour!=null) continue;
            var action=RecordedTurn.AuthoredAction(book.Book,t.Origin,t.Turn.ActionId);
            if (action?.ReplyRecipientId is not {} id || RecordedTurn.IsControl(action) ||
                !NarrativePredictions.SameScope(book.Book,scene,t.Origin.Id,id)) continue;
            contacts[id]=contacts.GetValueOrDefault(id)+1;
        }
        var person=scene.At(state).People.Where(p=>!p.Masked && contacts.GetValueOrDefault(p.Id)>=2)
            .OrderByDescending(p=>contacts[p.Id]).FirstOrDefault();
        var name=person==null ? null : book.Book.Characters.Find(c=>c.Id==person.Id)?.Name;
        return new(count,groups,signals,name,person==null?0:contacts[person.Id],
            timing?.StopProbability is >=.7 ? "A pause is more likely. Limit optional work." :
            timing?.SessionRemainingMs is <60000 ? "Near the usual end of a session." : null);
    }

    // Public genre tags plus private, numeric preferences. Only score
    // owned, available books. Shelf filtering and access stay authoritative.
    internal static double Affinity(double[] center,IReadOnlyList<string> genres)
    {
        if (genres.Count==0) return 0;
        var tags=genres.Take(8).Select(PredictionDomain.Genre).Where(i=>i<11).Distinct().ToArray();
        if (tags.Length==0) return 0;
        double Match(int tag)=>tag switch
        {
            5=>.5*(center[0]+center[3]),
            6=>.5*(center[2]+center[4]),
            7=>center[3],
            8=>.5*(center[0]+center[5]),
            9=>.5*(center[1]+center[6]),
            10=>center[4],
            _=>.5
        };
        return tags.Average(tag=>.4*center[tag+2]+.6*(Match(tag)-.5));
    }
}

public sealed partial class ReadingPredictions
{
    internal async Task<(IReadOnlyList<PersonalInfluence> Weights,ReadingInterests? Interests)> DescribePersonalAsync(
        string owner,PublishedBook book,SavedRun save,PreparationOutlook? timing,CancellationToken token)
    {
        var snapshot=await LoadAsync(owner,save.State,token);
        return snapshot==null ? ([],null) : (Influences(snapshot),ReadingInterests.Describe(book,save,snapshot.Tastes,timing));
    }

    internal async Task<double[]?> ShelfInterestsAsync(string owner,Guid recent,CancellationToken token)
    {
        var snapshot=await LoadOwnedAsync(owner,recent,token);
        return snapshot==null ? null : ReaderTaste.Match(snapshot.Tastes).Center;
    }
}

public sealed partial class ReaderLibrary
{
    public async Task<IReadOnlyDictionary<string,double>> RecommendedBooksAsync(Guid recent,
        IReadOnlyList<BookCard> library,CancellationToken token)
    {
        if (creditAccess?.Learning is not {} learning || recent==Guid.Empty || library.Count<2 ||
            await learning.ShelfInterestsAsync(await OwnerAsync(),recent,token) is not {} center)
            return new Dictionary<string,double>();
        return library.Where(b=>!b.CatalogueOnly && !b.PreviewOnly && b.Genres is {Count:>0})
            .DistinctBy(b=>b.Id).ToDictionary(b=>b.Id,b=>ReadingInterests.Affinity(center,b.Genres!));
    }
}
