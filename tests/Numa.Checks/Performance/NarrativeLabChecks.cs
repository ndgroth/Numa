using Numa.Intelligence;

namespace Numa.Checks;

internal static class NarrativeLabChecks
{
    internal static void Run()
    {
        var lab=new Numa.Intelligence.BlindEvaluation();
        EvaluationCandidate[] options=[new("Model A","On the river."),new("Model B","By the river."),new("Original","Near the river.")];
        lab.Start(options);
        Check.That(lab.CanVote && lab.Revealed.Count==0 && lab.Standings.Count==0 &&
            lab.Passages.Order().SequenceEqual(options.Select(c=>c.Text).Order()),"Blind labels escaped.");
        var good=new EvaluationScores(4,5,4,5,4,5);
        var bad=new EvaluationScores(1,1,1,1,1,0);
        Check.Throws<ArgumentException>(()=>lab.Vote(2,[good,good,bad]),"Invalid score accepted.");
        Check.That(lab.Standings.Count==0 && lab.CanVote,"An invalid vote partly applied.");
        var first=lab.Passages[0];
        lab.Vote(0,[good,good,good]);
        Check.That(!lab.CanVote && lab.Revealed[0].Text==first &&
            lab.Standings.Single(s=>s.Wins==1).Label==lab.Revealed[0].Label,"Ballot order or winner changed.");
        Check.Throws<InvalidOperationException>(()=>lab.Vote(0,[good,good,good]),"Counted the same vote twice.");
        lab.Start(options[..2],"Journal","French");
        lab.Vote(null,[good,good]);
        Check.That(lab.Standings.Sum(s=>s.Ties)==2 && lab.Standings.Sum(s=>s.Samples)==5 &&
            lab.Standings.All(s=>s.Average==4.5),"Comparison totals were wrong.");
        Check.That(lab.Details.Count==5 && lab.Details.Count(d=>d.Task=="Journal" && d.Language=="French" &&
            d.Scores is [4,5,4,5,4,5])==2,"A ballot crossed task or language boundaries.");
        lab.Clear();
        Check.That(!lab.CanVote && lab.Rounds==0 && lab.Standings.Count==0 && lab.Revealed.Count==0 &&
            lab.Passages.Count==0 && lab.Details.Count==0,"Clearing a session left evaluation data.");
        Check.Throws<ArgumentException>(()=>lab.Start([options[0],options[0]]),"Duplicate model was eligible.");
        var paired=options.Take(2).Select((o,i)=>o with {Measurement=new(i+90,22,44,i>0)}).ToArray();
        var batch=new WritingRound(1,"Journal","English","short","The quay is quiet.",paired);
        lab.LoadRound(System.Text.Json.JsonSerializer.Serialize(batch,System.Text.Json.JsonSerializerOptions.Web));
        Check.That(lab.CanVote && lab.Revealed.Count==0 && lab.Details.Count==0,"A timed draft was unblinded early.");
        lab.Vote(null,[good,good]);
        Check.That(lab.Revealed.OrderBy(c=>c.Label).SequenceEqual(paired),"Timing was detached from its model.");
        lab.Clear();
        Console.WriteLine("Passed blinded comparisons, scoring, tie handling and cleanup.");
    }
}
