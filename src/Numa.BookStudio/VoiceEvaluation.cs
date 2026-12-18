using System.Security.Cryptography;
using System.Text;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Offline runs never imply a positive verdict on the quality of generated prose.
// Compare like with like. Never put an arrival, the reader's own words or
// another speaker's lines into the generated sample.
internal sealed class VoiceEvaluation(Action<string,int,int?> flag)
{
    private sealed class Channel(string prefix)
    {
        public readonly Dictionary<(string Viewpoint,string? Speaker),Samples> SamplesByVoice=[];
        public readonly string Prefix=prefix;
        public int Generated,Compared,Windows,Changed,Shifts,Echoes;
        public PassageStyle? Original,Candidate;

        public VoiceSubset Report()=>new(Generated,Compared,Windows,Changed,Shifts,Echoes,Original,Candidate);
    }

    private sealed class Samples
    {
        public readonly List<string> Original=[];
        public readonly List<string> Generated=[];
        public int Start;
        public (int Revision,int Length,int Clauses,int Vocabulary)? PreviousShift;
    }

    private readonly Channel narrative=new(""),dialogue=new("dialogue-"),detours=new("detour-");
    private readonly Dictionary<(Channel,string,string?,string),int> firstUse=[];
    private int generated;

    public void Compare(BookEdition book,Scene origin,Scene destination,ResolvedOpening? reference,Reading state,Moment moment)
    {
        generated++;
        var turn=state.Turns[^1];
        var channel=moment.Detour!=null ? detours :
            turn.ActionId=="speak-to-character" || moment.GeneratedSpeech is { Count:>0 } ? dialogue : narrative;
        channel.Generated++;
        if (reference==null || moment.SourceOffset!=null || moment.Sequence!=null ||
            origin.ViewpointId!=destination.ViewpointId || SocialDynamics.Transcript(state)!=null) return;
        if (channel==detours)
        {
            // Count only text actually read, never offered choices, a return
            // to a chapter, an independent route or a remembered passage.
            if (turn.ActionId=="reader-detour" && moment.Text==turn.Passage &&
                moment.Detour is { Independent:false,Visiting:false,Recollection:false } &&
                moment.Text.Length is >=8 and <=1000 && reference.Passage.Length>=24 &&
                !reference.Passage.Contains(moment.Text,StringComparison.Ordinal))
                Record(detours,origin.ViewpointId,null,reference.Passage,moment.Text,state.Revision);
            return;
        }
        // Locate the exact generated span using the normal layout. If the
        // fixed frame cannot be reproduced, exclude this sample.
        const string marker="\u0001";
        var frame=ReaderActions.ComposePassage(book,origin,destination,state,marker,moment.Request);
        int start=frame.IndexOf(marker,StringComparison.Ordinal);
        if (start<0 || moment.Text.Length<frame.Length ||
            !moment.Text.AsSpan().StartsWith(frame.AsSpan(0,start),StringComparison.Ordinal) ||
            !moment.Text.AsSpan().EndsWith(frame.AsSpan(start+1),StringComparison.Ordinal)) return;
        var text=moment.Text.Substring(start,moment.Text.Length-frame.Length+1);
        if (channel==dialogue)
        {
            if (!WorldRules.CanSense(origin,origin.ViewpointId,"hearing")) return;
            IReadOnlyList<SpokenSpan> lines;
            if (turn.ActionId=="speak-to-character")
            {
                if (text!=turn.Passage || turn.Speech is not [var question,var answer] ||
                    question.CharacterId!=origin.ViewpointId || question.Start!=0 || question.Length<3 ||
                    question.Length>text.Length-2 || answer.Start!=question.Length+2 ||
                    answer.Length!=text.Length-answer.Start) return;
                lines=[answer];
            }
            else
            {
                if (turn.Speech is { Count:>0 } || text==turn.Passage) return;
                lines=moment.GeneratedSpeech ?? [];
            }
            foreach (var group in lines.Take(32).GroupBy(line=>line.CharacterId))
            {
                var speaker=group.Key;
                if (speaker==origin.ViewpointId || !origin.People.Any(p=>CharacterReality.ContactId(origin,p)==speaker) ||
                    CharacterReality.Masked(origin,state,speaker)) continue;
                var original=Quoted(reference.Passage,reference.Speech.Take(128).Where(line=>line.CharacterId==speaker));
                var reply=Quoted(text,group);
                if (original.Length!=0 && reply.Length!=0)
                    Record(dialogue,origin.ViewpointId,speaker,original,reply,state.Revision);
            }
            return;
        }
        text=text.Trim();
        if (reference.Passage.Length<80 || turn.Speech is { Count:>0 } ||
            text.Length is <24 or >2400 || text==turn.Passage) return;
        Record(narrative,origin.ViewpointId,null,reference.Passage,text,state.Revision);
    }

    private static string Quoted(string text,IEnumerable<SpokenSpan> lines)
    {
        var quotes=new StringBuilder();
        foreach (var line in lines.Take(16))
        {
            if (line.Start<0 || line.Length is <3 or >1000 || line.Start>text.Length-line.Length) return "";
            var quote=text.Substring(line.Start,line.Length);
            if (!SpeechAttribution.IsQuotedLine(quote)) return "";
            if (quotes.Length>0 && quotes.Length+quote.Length+1>1000) break;
            if (quotes.Length>0) quotes.Append('\n');
            quotes.Append(quote);
        }
        return quotes.ToString();
    }

    private void Record(Channel channel,string viewpoint,string? speaker,string reference,string text,int revision)
    {
        var key=(viewpoint,speaker);
        if (!channel.SamplesByVoice.TryGetValue(key,out var sample))
        {
            if (channel.SamplesByVoice.Count>=32) return;
            channel.SamplesByVoice.Add(key,sample=new());
        }
        channel.Compared++;
        if (text.Length>=64)
        {
            var fingerprint=(channel,viewpoint,speaker,Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(StoryEngine.MatchText(text)))));
            if (firstUse.TryGetValue(fingerprint,out var first))
            {
                if (revision-first>12)
                {
                    channel.Echoes++;
                    flag(channel.Prefix+"distant-repetition",revision,first);
                }
            }
            else if (firstUse.Count<4096) firstUse.Add(fingerprint,revision);
        }

        if (sample.Generated.Count==0) sample.Start=revision;
        sample.Original.Add(LongRunEvaluation.Excerpt(reference,1000));
        sample.Generated.Add(LongRunEvaluation.Excerpt(text,1000));
        if (sample.Generated.Count<4 || sample.Generated.Count<8 && sample.Generated.Sum(s=>s.Length)<320) return;
        channel.Windows++;
        var sourceText=string.Join("\n",sample.Original);
        var generatedText=string.Join("\n",sample.Generated);
        var original=channel.Original=LiteraryReview.Measure(sourceText);
        var candidate=channel.Candidate=LiteraryReview.Measure(generatedText);
        sample.Original.Clear();
        sample.Generated.Clear();
        // Sparse replies and diverging amounts of direct speech do not give
        // a reliable sentence-length comparison. Require two windows.
        if (Math.Abs(candidate.SpeechPercent-original.SpeechPercent)>25)
        {
            sample.PreviousShift=null;
            return;
        }
        var length=original.TypicalSentence<5 ? 0 :
            candidate.TypicalSentence>original.TypicalSentence*2 ? 1 :
            candidate.TypicalSentence*2<original.TypicalSentence ? -1 : 0;
        var breaks=candidate.ClauseBreaksPerHundred-original.ClauseBreaksPerHundred;
        var clauses=Math.Abs(breaks)>=8 ? Math.Sign(breaks) : 0;
        // Compare lexical variety only when both excerpts fill the same
        // 256-term sample used by LiteraryReview.
        var diversity=candidate.VocabularyPercent-original.VocabularyPercent;
        var vocabulary=Math.Abs(diversity)>=25 && FullSample(sourceText) && FullSample(generatedText)
            ? Math.Sign(diversity) : 0;
        if (length==0 && clauses==0 && vocabulary==0)
        {
            sample.PreviousShift=null;
            return;
        }
        channel.Changed++;
        if (sample.PreviousShift is {} previous)
        {
            bool flagged=false;
            void Compare(int prior,int current,string kind)
            {
                if (prior!=current || current==0) return;
                flagged=true;
                flag(channel.Prefix+kind,revision,previous.Revision);
            }
            Compare(previous.Length,length,"sustained-rhythm-shift");
            Compare(previous.Clauses,clauses,"sustained-clause-shift");
            Compare(previous.Vocabulary,vocabulary,"sustained-vocabulary-shift");
            if (flagged) channel.Shifts++;
        }
        sample.PreviousShift=(sample.Start,length,clauses,vocabulary);

        static bool FullSample(string value)=>StoryEngine.MatchText(LongRunEvaluation.Excerpt(value,8000)).Count(c=>c==' ')>=255;
    }

    public VoiceReview Report()=>new(generated,narrative.Compared,narrative.Windows,narrative.Changed,
        narrative.Shifts,narrative.Echoes,narrative.Original,narrative.Candidate)
        { Dialogue=dialogue.Report(),Detours=detours.Report() };
}
