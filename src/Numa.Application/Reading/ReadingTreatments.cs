using Numa.Core;

namespace Numa.Web.Services;

public sealed record WordingReceipt(int Version,Guid ReadingId,int Turn,string Kind,int Level,string? Paragraph);

public sealed record ReadingTreatment(string Kind,int Level,string Paragraph,int InsertAt,bool CanRephrase,string? Rephrased)
{
    public string Name => LiteraryTreatment.Kinds[Kind];
    public string Key => $"{Kind}-{Level}";
}

public sealed record ReadingTreatments(string Original,IReadOnlyList<ReadingTreatment> Options)
{
    internal static ReadingTreatments? For(PublishedBook book,SavedRun save)
    {
        if (!book.Book.HasTreatments || !ExpansionPresentation.OriginalVisit(book,save)) return null;
        var scene=book.Scene(save.State.SceneId);
        var last=save.Moments[^1];
        var parts=PassageLayout.Parts(book.Book,save,save.Moments.Count-1);
        var options=new List<ReadingTreatment>();
        if (last.Source=="authored" && parts.Origin.Treatments is {} returns && parts.Turn is {} turn &&
            parts.OutcomeStart==0 && parts.VisibleStart==0 && last.Text.StartsWith(turn.Passage,StringComparison.Ordinal))
        {
            foreach (var t in returns)
                if (t.AfterAction==turn.ActionId && t.CanFollow(book.Book,parts.Origin,save.State) &&
                    LiteraryTreatment.Insertion(turn.Passage,t.Cue) is int point &&
                    (point==last.Text.Length || last.Text.AsSpan(point).StartsWith("\n\n",StringComparison.Ordinal)))
                    options.Add(new(t.Kind,t.Level,t.Paragraph,point,false,null));
        }
        if (scene.Treatments is not {} choices || parts.ArrivalStart is not int at || at<parts.VisibleStart ||
            parts.Scene.Id!=scene.Id || parts.Opening.Passage!=scene.Passage || at>last.Text.Length ||
            !last.Text.AsSpan(at).StartsWith(scene.Passage,StringComparison.Ordinal))
            return options.Count==0 ? null : new(last.Text,options.ToArray());
        foreach(var option in choices)
        {
            if (options.Any(o=>o.Kind==option.Kind && o.Level==option.Level) || !option.Available(book.Book,scene,save.State) ||
                LiteraryTreatment.Insertion(scene.Passage,option.Cue) is not int end) continue;
            int insert=at+end;
            if (insert<last.Text.Length && !last.Text.AsSpan(insert).StartsWith("\n\n",StringComparison.Ordinal)) continue;
            bool dynamic=option.AllowRephrasing && save.Generation is {Mode:GenerationMode.FullyDynamic, Model:not ReadingModelOption.LocalId} settings &&
                settings.Valid() && last.Expansion==null;
            var wording=dynamic && last.Wording is { Version:1,Paragraph:{} paragraph } receipt &&
                receipt.ReadingId==save.State.Id && receipt.Turn==save.State.Revision &&
                receipt.Kind==option.Kind && receipt.Level==option.Level &&
                TreatmentWriting.Acceptable(option,scene.Passage,paragraph) &&
                PassageSafety.AllowsSupplement(book.Book,scene,save.State,paragraph) ? paragraph : null;
            options.Add(new(option.Kind,option.Level,option.Paragraph,insert,
                dynamic && last.Wording==null && save.Generation?.Model != ReadingModelOption.LocalId,wording));
        }
        return options.Count==0 ? null : new(last.Text,options.ToArray());
    }

    // One rendition at a time. Never combine alternatives from different
    // histories or move a decision boundary to fit an extra paragraph.
    public string Read(ReadingTreatment option,bool live=false)
    {
        if (!Options.Contains(option)) throw new InvalidOperationException("This treatment is unavailable here.");
        return Original.Insert(option.InsertAt,"\n\n"+(live ? option.Rephrased ?? option.Paragraph : option.Paragraph));
    }

    public ReadingTreatment? Select(int level,IReadOnlyDictionary<string,int>? levels)
    {
        int Limit(ReadingTreatment option)=>levels?.GetValueOrDefault(option.Kind,level) ?? level;
        return Options.Where(o=>Limit(o) is >=1 and <=3 && o.Level<=Limit(o))
            .OrderByDescending(Limit).ThenByDescending(o=>o.Level).FirstOrDefault();
    }
}

public sealed partial class ReaderLibrary
{
    public async Task<ReadingView> RephraseAsync(Guid id,int revision,string kind,int level,
        CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var owner=await OwnerAsync();
        await RequireGenerationAccountAsync(owner);
        revision=await BeforeMutationAsync(owner,id,revision);
        await using var lease=await creditAccess!.TryLockAsync(owner,id)
            ?? throw new InvalidOperationException("Another choice is being saved for this reading.");
        var row=await store.GetAsync(owner,id);
        var save=row.Save;
        var book=await ForReadingAsync(catalog.For(save), token);
        var moment=save.Moments[^1];
        if (moment.Wording is {} previous && previous.Kind==kind && previous.Level==level &&
            revision>=0 && row.Revision-revision is 0 or 1) return View(book,row);
        CheckRevision(row,revision);
        if (ReadingTreatments.For(book,save)?.Options.Any(o=>o.Kind==kind && o.Level==level && o.CanRephrase)!=true ||
            save.Generation is not {Mode:GenerationMode.FullyDynamic} settings)
            throw new InvalidOperationException("This passage has no approved wording request.");
        var scene=book.Scene(save.State.SceneId);
        var option=scene.Treatments!.Single(t=>t.Kind==kind && t.Level==level);
        var operation=Guid.NewGuid();
        using var work=new ReadingWork(new(owner,id,revision,book.Digest,operation),executor:creditAccess.Executor);
        using var authorization=creditAccess.AuthorizeReading(owner,operation,settings.TurnLimitCents,
            id,settings.ReadingLimitCents,settings.Model);
        var paragraph=await writer.RephraseAsync(book,scene,save.State,option,token);
        var moments=new List<Moment>(save.Moments);
        moments[^1]=moment with {Wording=new(1,id,save.State.Revision,kind,level,paragraph)};
        var result=await SaveAsync(owner,book,save with {Moments=moments},revision);
        return paragraph==null ? result with {GenerationNotice="The new wording was unavailable or failed review. The author’s treatment is still available."} : result;
    }
}
