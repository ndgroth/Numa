using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ExpansionReviewChecks
{
    internal const string Cue="They held each other as they made love.";
    internal const string First="“I want to make love with you tonight.”";
    internal const string Second="“Yes, that’s what I want too.”";
    internal const string Opening="Both were in their thirties. Lia said, "+First+"\n\nJules replied, "+Second+"\n\n"+Cue;

    internal static PublishedBook Fixture()
    {
        var book=new BookEdition
        {
            Id="tide", Edition="1.0", Title="The Tide", Author="Writer", Cover="cover.jpg",
            FormatVersion=BookEdition.ExpansionFormat, StartScene="room", Description="An evening by the sea.",
            Characters=[new(){ Id="lia", Name="Lia" },new(){ Id="jules", Name="Jules" }],
            IncidentalPolicy=new(), NarrativeStyle=new(){ Perspective="Close third",Tense="Past",Tone="Quiet" },
            Scenes=[
                new() { Id="room",Chapter=1,Title="Evening",Location="The room",ViewpointId="lia",ViewpointName="Lia",
                    People=[new(){ Id="jules",Name="Jules",CanConverse=true,HearsSpeech=true,ObservesActions=true }],
                    Passage=Opening,Speech=[new(Opening.IndexOf(First,StringComparison.Ordinal),First.Length,"lia"),
                        new(Opening.IndexOf(Second,StringComparison.Ordinal),Second.Length,"jules")],
                    Expansion=new(Cue,"jules",First,Second,true,true),
                    Actions=[new(){ Id="out", Label="Open the window", Passage="Lia opened the window.", To="shore" }] },
                new() { Id="shore",Chapter=2,Title="Shore",Location="The shore",ViewpointId="lia",ViewpointName="Lia",
                    Passage="The tide had turned.",Ending=true }
            ]
        };
        book.Validate();
        return new(book,new(),"tide",new Dictionary<string,string>());
    }
}
