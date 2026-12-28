namespace Numa.BookStudio.Pages;

internal static class PrivateDecisionEdit
{
    internal static StudioDraft Apply(StudioDraft draft, int index, IFormCollection form)
    {
        if (!form.ContainsKey("inner.kind")) return draft;
        var scene=draft.Scenes[index];
        var list=(draft.PrivateDecisions ?? []).Where(p=>p.Viewpoint!=scene.Viewpoint || p.Order!=scene.Order).ToList();
        string Text(string name) => form["inner."+name].ToString().Trim();
        int Number(string name) => int.TryParse(Text(name),out var n) ? n :
            throw new InvalidDataException($"Choose a number for {name} in the private decision.");
        int? Optional(string name) => Text(name).Length>0 ? Number(name) : null;
        var weighed=Text("kind")=="weighed";
        var attention=Text("kind")=="attention";
        var adaptation=Text("kind")=="adaptation";
        string? Opt(string name)=>Text(name) is {Length:>0} value ? value : null;
        bool? Recalled(string key)=>Text(key) switch
        {
            ""=>null,"recalled"=>true,"fresh"=>false,
            _=>throw new InvalidDataException("Choose the earlier experience, its absence or either history.")
        };
        PrivateAttentionPlan Focus()
        {
            var decisions=new List<AttentionFollowUp>();
            for (int i=0;i<6;i++)
            {
                var key=$"focus{i}.";
                if (Optional(key+"choice") is int choice)
                    decisions.Add(new(choice,new(Text(key+"path"),Recalled(key+"memory"))));
            }
            bool linked=new[]{"scene","choice","cue","changed","within"}.Any(k=>Opt("focus."+k)!=null);
            return new(Text("focus.sense"),Text("focus.linger"),Text("focus.redirect"),decisions)
            {
                PersonId=Opt("focus.person"),BlockedBy=Opt("focus.weather"),Conceal=Opt("focus.conceal"),
                Recall=linked ? new(Number("focus.scene"),Number("focus.choice"),Text("focus.cue"),
                    Text("focus.changed"),Optional("focus.within")) : null
            };
        }
        PersonalPlan Plan()
        {
            var encounters=new List<PriorEncounter>();
            var decisions=new List<ExpectedDecision>();
            for (int i=0;i<8;i++)
            {
                string key=$"past{i}.";
                if (Text(key+"order").Length==0 && Text(key+"choice").Length==0 &&
                    Text(key+"cue").Length==0 && Text(key+"meaning").Length==0) continue;
                encounters.Add(new(Number(key+"order"),Number(key+"choice"),Text(key+"cue"),
                    Text(key+"effect"),Text(key+"meaning")));
            }
            for (int i=0;i<5;i++)
            {
                string key=$"response{i}.";
                if (Optional(key+"choice") is int choice)
                    decisions.Add(new(choice,new(Text(key+"phase"),Optional(key+"minimum") ?? 1)));
            }
            var reflections=new Dictionary<string,string>();
            foreach (var phase in new[] {"hopeful","wary","conflicted","reconsidered","resolved"})
                if (Text("now."+phase) is {Length:>0} wording) reflections.Add(phase,wording);
            return new(encounters,decisions){Reflections=reflections.Count==0 ? null : reflections};
        }
        var entry=new PrivateDecision(scene.Viewpoint,scene.Order)
        {
            Moment=Text("kind") is {Length:>0} kind ? new(kind,Text("cue"),Text("thought"),Text("hope"),Text("fear"))
                {
                    Desire=Text("desire") is {Length:>0} desire ? desire : null,
                    Perception=kind is "watched" or "study" ? new(Text("subject"),Text("feeling"),Text("otherReading")) : null
                } : null,
            EarlierOrder=Text("kind").Length>0 && !weighed && !attention && !adaptation ? Optional("earlier") : null,
            Adaptation=adaptation ? AdaptationEdit.Read(form) : null,
            ActAdaptation=AdaptationEdit.Condition(form,"inner.arc.required."),
            Attention=attention ? Focus() : null,
            ActAttention=Opt("focus.required") is {} path ? new(path,Recalled("focus.history")) : null,
            Expectation=weighed ? Plan() : null,
            Purpose=Text("kind")=="intended" ? new(Number("move"),Text("gesture"),Text("impression")) : null,
            Suspicion=Text("kind")=="guarded" ? new(Text("person"),Text("alternative")) : null,
            ActCondition=Text("phase") is {Length:>0} phase ? new(phase,Optional("minimum") ?? 1) : null,
            ActAfterOrder=Optional("source"),ActChoice=Optional("act"),
            Reaction=Optional("choice") is int choice ? new(choice,Text("actor"),Text("topic"),Text("evidence"),
                Text("signal"),Text("aim"),Number("value"),Text("caution"),Number("reserve"),Number("delay"),
                Number("follow"),Text("resource"),Number("budget"),Number("expense"),Text("preparation"),
                Text("completion"),Text("defer"),Number("return"),Text("trace"),Text("otherTrace"),
                Number("traceChoice"),Number("otherChoice"))
                { CompletionTrust=Optional("completionTrust") ?? 0, DeferralTrust=Optional("deferralTrust") ?? 0 } : null
        };
        if (entry.Moment!=null || entry.ActChoice!=null || entry.ActAfterOrder!=null || entry.ActCondition!=null ||
            entry.ActAttention!=null || entry.ActAdaptation!=null || entry.Reaction!=null)
            list.Add(entry);
        return draft with { PrivateDecisions=list.Count==0 ? null : list };
    }
}
