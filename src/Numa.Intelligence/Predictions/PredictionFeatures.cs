namespace Numa.Intelligence;

// Display labels follow the numeric feature schema. Descriptions never include
// observed strings or context from a contributing reading.
internal static class PredictionFeatures
{
    internal static string Name(PredictionTask task,int index)
    {
        string[] names=task switch
        {
            PredictionTask.RequestDuration => ["Previous run time","Occupied slots","Local route","Local writer",
                "Priority","Prose writer","Reviewer","Token budget"],
            PredictionTask.DraftDuration => ["Expected time","Time variability","Model loaded","Queue depth",
                "Battery","Chapter transition"],
            PredictionTask.ResourcePressure => ["CPU usage","Free RAM","Free VRAM","VRAM measured","Model loaded",
                "Queue depth","Battery"],
            PredictionTask.Choice or PredictionTask.ContextChoice => ["Menu position","Inverse menu size",
                "Topic frequency","Topic share","Exploration preference","Dialogue preference","Travel preference",
                "Exploration","Dialogue","Travel","English","French","Spanish","German","Other language",
                "Speculative fiction","Adventure","History","Mystery","Romance or drama","Horror","Other genre"],
            PredictionTask.ChoiceDuration or PredictionTask.ChoiceApproval => ["Expected time","Model loaded",
                "Label length","Passage length","Exploration","Dialogue","Travel","Revision risk","Queue depth","Token budget"],
            PredictionTask.DraftReuse => ["Topic share","Menu position","Recent reuse","Prior outcomes",
                "Available time","Draft limit","Exploration","Dialogue","Travel"],
            PredictionTask.MemoryRelevance => ["Cue overlap","Evidence overlap","Passage coverage","Evidence length",
                "Recency","Original position"],
            PredictionTask.DraftRejection => ["Draft length","Outcome length","Length change","Source coverage",
                "Speech","Retry"],
            PredictionTask.ContinuityRisk => ["Line count","History length","Causal events","Visible conditions",
                "Skipped events","Linked conditions"],
            PredictionTask.CharacterResponse => ["Utterance length","Shared memories","Reactions","Visible conditions",
                "Line of sight","Signal available"],
            >=PredictionTask.QueueWait and <=PredictionTask.ModelQuality => ["Long trend","Short trend","Observations",
                "Previous run time","Occupied slots","Local route","Priority","Dependency","Token budget",
                task switch { PredictionTask.VramPressure=>"Free VRAM", PredictionTask.ModelQuality=>"Review type", _=>"Prose writer" }],
            PredictionTask.CharacterMotivation or PredictionTask.EmotionalResponse or PredictionTask.RelationshipChange =>
                ["Visible cast","Social encounters","Prior motivations","Emotional encounters","Known attitudes","Exchanges"],
            PredictionTask.ThreadImportance or PredictionTask.ThreadInterest => ["Thread age","Time since change",
                "Developments","Resurfacing","Dormancy","Related options"],
            PredictionTask.CallbackTiming => ["Cue age","Supporting turns","Open threads","Repeated choices","Prior pressure","Evidence overlap"],
            PredictionTask.Pacing => ["Recent turns","Exchanges","Quiet moments","Transitions","Interruptions","Prior pressure"],
            PredictionTask.DialogueRepetition or PredictionTask.ProseRepetition => ["Length","History length","Vocabulary",
                "Last overlap","Peak overlap","Mean overlap"],
            PredictionTask.VoiceConsistency => ["Sentence length change","Long sentence change","Clause break change",
                "Speech change","Shared phrases","Register change"],
            >=PredictionTask.AgentFailure and <=PredictionTask.AgentTransferRisk =>
                ["Agent role","Model permission","Notification","Nested delivery","Prior deliveries","Initial failures",
                 "Mean latency","Prior recovery rate","Concurrent work","Dependency failures","Process CPU","Memory load"],
            PredictionTask.FoleyPreference => ["Library rank","Duration fit","Description match","Surface specified",
                "Surface match","Gesture specified","Gesture match","Volume match","Pace match","Earlier uses"],
            _=>[]
        };
        return (uint)index<(uint)names.Length ? names[index] : $"Feature {index+1}";
    }
}
