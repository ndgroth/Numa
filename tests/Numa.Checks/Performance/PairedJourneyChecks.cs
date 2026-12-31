using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// A single early difference must survive a long identical approach. The
// expected changed and unchanged details are specified outside the engine.
internal static class PairedJourneyChecks
{
    internal static async Task RunAsync()
    {
        foreach (bool french in new[]{false,true}) await FollowAsync(french);
    }

    private static async Task FollowAsync(bool french)
    {
        string Text(string en,string fr)=>french ? fr : en;
        const int distance=54;
        const string changed="f8",steady="k4";
        var beacon=Text("Three green lights mark the fairway.","Trois feux verts indiquent le chenal.");
        var dark=Text("The coast is dark.","La côte est sombre.");
        var outcome=Text("A pilot made it to the harbour.","Le pilote a atteint le port.");
        var book=new BookEdition
        {
            Id="estuary",Edition="1.0",Title="Soundings",Author="Reader team",Description="A night passage.",
            FormatVersion=BookEdition.AuthorPolicyFormat,Cover="cover.png",StartScene="s0",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Past",Perspective="Third",Tone="Quiet"},
            Facts=[new(){Id=changed,Label=Text("Channel marked","Chenal balisé"),Kind="event",ReaderVisible=true},
                new(){Id=steady,Label=Text("Log signed","Journal signé"),Kind="event",ReaderVisible=true}],
            AuthorPolicy=new(){Epilogue=true,EpiloguePassages=new Dictionary<string,string>{{changed,outcome}}}
        };
        for (int i=0;i<distance;i++)
        {
            var next="s"+(i+1);
            book.Scenes.Add(new()
            {
                Id="s"+i,Title="Route "+i,Location="Deck",ViewpointName="Lou",Chapter=Math.Min(i+1,39),
                Passage=Text($"The watch changed at station {i}.",$"La relève arriva au poste {i}."),
                Actions=i==0 ?
                [
                    new(){Id="r3",Label=Text("Connect the terminals","Relier les bornes"),
                        Passage=Text("Lou inserted a copper fuse.","Lou posa un fusible en cuivre."),To=next,Minutes=1,Add=[changed]},
                    new(){Id="p7",Label=Text("Put the tools away","Ranger les outils"),
                        Passage=Text("Lou closed the toolbox.","Lou referma la boîte."),To=next,Minutes=1}
                ] :
                [
                    new(){Id="l"+i,Label=Text("Record the position","Inscrire la position"),
                        Passage=Text($"Lou recorded bearing {i}.",$"Lou nota le relèvement {i}."),To=next,
                        Minutes=1,Add=i==1 ? [steady] : []},
                    new(){Id="m"+i,Label=Text("Take a break","Faire une pause"),
                        Passage=Text("Lou rested.","Lou se reposa."),To=next,Minutes=2}
                ]
            });
        }
        book.Scenes.Add(new(){Id="s"+distance,Title="Landfall",Location="Deck",ViewpointName="Lou",Chapter=40,
            Passage=dark,Ending=true,Arrivals=[new(){Requires=[changed],Passage=beacon}]});
        book.Validate();
        var published=new PublishedBook(book,new(),new string('A',64),new Dictionary<string,string>());
        var reader=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        async Task<SavedRun> Route(bool on)
        {
            var start=StoryEngine.Start(book);
            var save=ReaderTurn.Open(published,start,MenuComposer.Local(published,start));
            for (int i=0;i<distance;i++)
            {
                var choice=i==0 ? on ? "r3" : "p7" : "l"+i;
                var before=save;
                save=await reader.AdvanceAsync(published,before,new(Guid.NewGuid(),i,choice,false,null,null),null);
                Check.That(save.State.Revision==i+1 && save.State.Minute==before.State.Minute+1 &&
                    save.Moments[^1].Menu?.Count is not >4,"A paired reader skipped a turn or exceeded the menu limit.");
                if (i%9==8) save=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(save))!;
            }
            return await EndingAgent.PrepareAsync(published,save);
        }
        var a=await Route(true);
        var b=await Route(false);
        Check.That(a.State.Id!=b.State.Id && a.State.SceneId==b.State.SceneId &&
            a.State.Turns.Zip(b.State.Turns).Count(p=>p.First.ActionId!=p.Second.ActionId)==1 &&
            a.State.Minute==b.State.Minute && a.State.Facts.Contains(steady) && b.State.Facts.Contains(steady) &&
            a.State.Facts.Contains(changed) && !b.State.Facts.Contains(changed) &&
            a.Moments.Skip(2).Take(distance-2).Select(m=>m.Text)
                .SequenceEqual(b.Moments.Skip(2).Take(distance-2).Select(m=>m.Text)) &&
            a.Moments[^1].Text.Contains(beacon) && !b.Moments[^1].Text.Contains(beacon) &&
            b.Moments[^1].Text.Contains(dark) && !a.Moments[^1].Text.Contains(dark) &&
            EndingAgent.Project(published,a)?.Epilogue==outcome && EndingAgent.Project(published,b)?.Epilogue==null &&
            book.Scenes[^1].Passage==dark,"One early action contaminated an unrelated step or lost the ending.");
        Console.WriteLine($"{(french ? "FR" : "EN")} · two 54-turn journeys · one different choice · 52 unchanged passages · chapter 40 arrival and closure verified.");
    }
}
