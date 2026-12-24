using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class SceneObservation
{
    // Only positive, local, visual assertions qualify. Quoted claims and
    // hypothetical or remembered scenes cannot introduce an inspectable item.
    [GeneratedRegex(@"\b(?:no|nor|nothing|neither|cannot|couldn['’]t|isn['’]t|wasn['’]t|never|not|without|invisible|hidden|secret|missing|gone|absent|unseen|concealed|behind|inside|elsewhere|away|yesterday|tomorrow|dream\w*|imag\w*|remember\w*|recall\w*|memory|memories|seemed|seems|would|could|might|maybe|perhaps|expect\w*|heard|hears?|told|asked|said|wrote|says?|pas|jamais|aucun\w*|sans|derrière|cach\w*|absent\w*|invisible\w*|rêv\w*|songe\w*|souven\w*|rappell\w*|hier|demain|autrefois|disait|dit|entend\w*|peut-être|paraît|sembler\w*)\b",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UncertainScene();

    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}]+(?:[-'’][\p{L}\p{M}\p{Nd}]+)*",RegexOptions.CultureInvariant)]
    private static partial Regex ObservationWord();

    // The vocabulary describes visual relations, never which objects a book
    // must contain. A name match or a word in isolation is not evidence.
    [GeneratedRegex("""
        ^(?:
            look(?:s|ed|ing)?|sees?|saw|watch(?:es|ed|ing)?|observ(?:e|es|ed|ing)|notice[ds]?|visible|appears?|appeared|
            rests?|rested|lies|lay|lying|stand(?:s|ing)?|stood|sit(?:s|ting)?|sat|hang(?:s|ing)?|hung|lean(?:s|ing|ed)?|
            held|holds?|wears?|wore|wait(?:s|ing|ed)?|remain(?:s|ed)?|faces?|faced|facing|reads?|marks?|marked|bears?|bore|runs?|ran|
            rises?|rose|blink(?:s|ing|ed)?|glow(?:s|ing|ed)?|shines?|shone|gleam(?:s|ed)?|reflect(?:s|ed)?|sparkle[sd]?|
            flicker(?:s|ed)?|bloom(?:s|ed|ing)?|open(?:s|ed)?|closed|shut|cracked|folded|printed|painted|engraved|
            scratched|covered|adorned|glitter(?:s|ed)?|swing(?:s|ing)?|swung|falls?|fell|drop(?:s|ped)?|protrudes?|
            (?:roll|turn|twist|sway|drift|flutter)(?:s|ing|ed)?|mov(?:es|ing|ed)|float(?:s|ed|ing)?|
            voit|vois|vit|regarde|regardait|observe|observait|aperc(?:oit|ois|ut)|remarqu(?:e|ait|a)|pend(?:ent|ait)?|
            (?:repos|brill|clignot|port|trouv|dress|flott|roul|mont|boug|tomb|depass|avanc|tourn|trembl|gliss)
                (?:e|er|ent|ait|aient)|luisaient|luit|tient|tenait|apparait|surgit|descend(?:ent|ait|aient)?|
            (?:grav|pos|imprim|ferm|fend|trac)ee?s?|ouverte?s?|couvert(?:e|es|s)?|apparaissent|disparait|disparaissent
        )$
        """,RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex VisualPredicate();

    private static bool Article(string key) => key is
        "a" or "an" or "the" or "my" or "his" or "her" or "their" or "our" or "this" or "that" or "these" or "those" or
        "some" or "one" or "two" or "three" or "four" or "five" or "six" or "seven" or "eight" or "nine" or "ten" or "several" or
        "deux" or "trois" or "quatre" or "cinq" or "sept" or "huit" or "neuf" or "dix" or "plusieurs" or "quelques" or
        "le" or "la" or "les" or "un" or "une" or "des" or "ce" or "cet" or "cette" or "ces" or
        "mon" or "ma" or "mes" or "ton" or "ta" or "sa" or "son" or "ses" or "du" or "au" or "aux";

    private static bool Position(string key) => key is
        "on" or "at" or "against" or "beside" or "by" or "near" or "along" or "above" or "across" or
        "through" or "below" or "between" or "beneath" or "over" or "under" or
        "sur" or "pres" or "contre" or "devant" or "entre" or "sous" or "vers" or "dans" or "au-dessus";

    private static bool Boundary(string key) => Position(key) || VisualPredicate().IsMatch(key) || key is
        "is" or "are" or "was" or "were" or "has" or "have" or "had" or "and" or "or" or "from" or "in" or "to" or
        "of" or "with" or "without" or "for" or "as" or "while" or "that" or "which" or "who" or "when" or
        "est" or "sont" or "a" or "ont" or "etait" or "etaient" or "avait" or "et" or "ou" or "de" or "du" or
        "avec" or "pour" or "qui" or "que" or "se" or "quand";

    internal static bool FunctionWord(string key) => Article(key) || Position(key) || key is
        "is" or "are" or "was" or "were" or "have" or "had" or "has" or "in" or "of" or "for" or "to" or
        "he" or "she" or "we" or "you" or "they" or "there" or "what" or "who" or "which" or "how" or
        "time" or "fear" or "idea" or "sound" or "silence" or "secret" or "status" or "memory" or "reaction" or
        "thought" or "clues" or "clue" or "source" or "way" or "itself" or "its" or "out" or
        "est" or "sont" or "etait" or "avait" or "se" or "de" or "je" or "moi" or "elle" or "il" or "ils" or
        "qui" or "que" or "idee" or "pensee" or "bruit" or "peur" or "indice" or "indices";

    private sealed record Word(string Key,int Start,int End)
    {
        public bool Contracted => Key.StartsWith("l'",StringComparison.Ordinal) && Key.Length>2;
        public string Noun => Contracted ? Key[2..] : Key;
    }

    // A visible predicate can qualify the noun it immediately follows.
    // "A sign glows" supports "the glowing sign". A glow elsewhere does not.
    private static bool Describes(string participle,string predicate)
    {
        if (participle.Length<5 || !participle.EndsWith("ing",StringComparison.Ordinal) ||
            !VisualPredicate().IsMatch(predicate)) return false;
        var stem=participle[..^3];
        return predicate==stem || predicate==stem+"s" || predicate==stem+"ed" ||
            predicate==stem+"e" || predicate==stem+"es";
    }

    [GeneratedRegex(@"(?:\A|(?<=[.!?。！？])\s+|\r?\n+)(?<main>[^.!?。！？;\r\n“”«»""]{8,420}?),\s+(?:who|which|whose|qui|dont)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RelativeTail();

    // A qualifying claim in a later relative clause is not evidence for the
    // main sentence. A complete, independently grounded main clause can still
    // be quoted, preserving the original wording and its exact subject.
    private static IEnumerable<string> Assertions(string visible)
    {
        foreach(var line in PassageSafety.Assertions(visible).Take(120))yield return line;
        if(!visible.Contains(','))yield break;
        var quotes=SpeechAttribution.QuotationRanges(visible).ToArray();
        foreach(var match in RelativeTail().Matches(visible).Take(120))
        {
            if(quotes.Any(range=>range.Start.Value<=match.Groups["main"].Index &&
                match.Groups["main"].Index<range.End.Value))continue;
            var clause=match.Groups["main"].Value.Trim();
            // The final assertion must already be complete before the comma.
            var words=ObservationWord().Matches(clause).Select(m=>Key(m.Value)).ToArray();
            if(words.Length>=4 && words.Take(words.Length-2).Any(w=>VisualPredicate().IsMatch(w)) &&
                words.Any(Position) && PassageSafety.Assertions(clause).Any(c=>c==clause))yield return clause;
        }
    }

    private static string? RelatedSubject(string visible,Focus focus)
    {
        if(focus.French || focus.Detail!=null)return null;
        var target=Key(focus.Target).Split(' ');
        // An existing noun with a different qualifier must not be rescued by
        // a predicate elsewhere. The narrower phrase must remain intact.
        var motion=target.Length==2 && target[0].Length>=5 && target[0].EndsWith("ing",StringComparison.Ordinal);
        var inflected=target.Length==1 && target[0].Length>=5 && target[0].EndsWith('e');
        if(!motion && !inflected || FunctionWord(target[^1]) ||
            ObservationWord().Matches(visible).Any(m=>Key(m.Value)==target[^1]))return null;
        string? found=null;
        foreach(var line in Assertions(visible))
        {
            if(line.Length is <4 or >420 || UncertainScene().IsMatch(line) ||
                !visible.Contains(line,StringComparison.Ordinal))continue;
            var words=ObservationWord().Matches(line).Select(m=>new Word(Key(m.Value),m.Index,m.Index+m.Length)).ToArray();
            for(int i=1;i<words.Length;i++)
            {
                if(motion && (i+1>=words.Length || !Describes(target[0],words[i+1].Key) ||
                    !string.IsNullOrWhiteSpace(line[words[i].End..words[i+1].Start])))continue;
                if(inflected && words[i].Key!=target[0][..^1]+"ing")continue;
                if(FunctionWord(words[i].Key) || Boundary(words[i].Key))continue;
                var first=i;
                while(first>0 && i-first<3 && !Article(words[first-1].Key) && !Boundary(words[first-1].Key))first--;
                if(first==0 || !Article(words[first-1].Key))continue;
                var subject=line[words[first].Start..words[i].End];
                if(subject.Length>80 || !Phrase().IsMatch(subject))continue;
                if(found!=null && Key(found)!=Key(subject))return null;
                found=subject;
            }
        }
        return found;
    }

    private static IEnumerable<Description> FindDescriptions(Scene scene,string visible,Focus focus)
    {
        var target = focus.Target.Split(' ').Select(Key).ToArray();
        var detail = focus.Detail?.Split(' ').Select(Key).ToArray();
        bool Person(string name) => Key(name)==Key(focus.Target);
        var named = scene.People.Any(p=>Person(p.Name) || p.Aliases.Any(Person));
        foreach (var excerpt in Assertions(visible))
        {
            if (excerpt.Length is <4 or >420 || UncertainScene().IsMatch(excerpt) ||
                !visible.Contains(excerpt,StringComparison.Ordinal)) continue;
            var words = ObservationWord().Matches(excerpt).Select(m=>new Word(Key(m.Value),m.Index,m.Index+m.Length)).ToArray();
            if (words.Length<2 || !words.Any(w=>Position(w.Key) || VisualPredicate().IsMatch(w.Key))) continue;
            bool Consecutive(int first,int last)
            {
                for (int i=first+1;i<=last;i++)
                    if (!string.IsNullOrWhiteSpace(excerpt[words[i-1].End..words[i].Start])) return false;
                return true;
            }
            bool Matches(int index,string[] phrase) => index+phrase.Length<=words.Length &&
                Enumerable.Range(0,phrase.Length).All(i=>words[index+i].Noun==phrase[i]) &&
                Consecutive(index,index+phrase.Length-1);
            int NounStart(int index)
            {
                if(words[index].Key.EndsWith("'s",StringComparison.Ordinal) && index+1<words.Length &&
                    !Boundary(words[index+1].Noun) && Consecutive(index,index+1))return index;
                var left=index;
                while (left>0 && index-left<3 && !words[left].Contracted && !Article(words[left-1].Key) &&
                    !Boundary(words[left-1].Key) && Consecutive(left-1,left)) left--;
                return words[left].Contracted || left>0 && Article(words[left-1].Key) && Consecutive(left-1,left) ||
                    words[left].Key.EndsWith("'s",StringComparison.Ordinal) ? left : -1;
            }
            if (detail!=null && !Enumerable.Range(0,words.Length).Any(i=>Matches(i,detail) && NounStart(i)>=0 &&
                (i+detail.Length==words.Length || Boundary(words[i+detail.Length].Key) ||
                    !Consecutive(i+detail.Length-1,i+detail.Length)))) continue;
            for (int i=0;i+target.Length<=words.Length;i++)
            {
                var length=target.Length;
                if (!Matches(i,target))
                {
                    if (target.Length<2 || !Describes(target[0],words[i+length-1].Key) ||
                        !Matches(i,target[1..]) || !Consecutive(i,i+length-1)) continue;
                    length--;
                }
                var left = i;
                var right = i+length-1;
                // Require a noun group rather than a matching adjective, verb or
                // accidental substring. French modifiers can follow the noun.
                if (!named)
                {
                    left=NounStart(i);
                    if (left<0) continue;
                    if (focus.French)
                        while (right+1<words.Length && right-i-target.Length<1 && !Boundary(words[right+1].Key) &&
                            !Article(words[right+1].Key) && Consecutive(right,right+1)) right++;
                    if (right+1<words.Length && Consecutive(right,right+1) && !Boundary(words[right+1].Key)) continue;
                    if (target.Length==1 && VisualPredicate().IsMatch(target[0]) &&
                        target[0] is not ("watch" or "face" or "mark" or "marks" or "rose" or "porte" or "portes" or "lit"))
                        continue;
                    // A location can distinguish two otherwise identical nouns.
                    if (left==i && right==i+target.Length-1 && right+3<words.Length &&
                        words[right+1].Key is "on" or "by" or "beside" or "near" or "sur" or "devant" &&
                        Article(words[right+2].Key) && !FunctionWord(words[right+3].Noun) &&
                        Consecutive(right,right+3) && (right+4==words.Length ||
                            !Consecutive(right+3,right+4) || Boundary(words[right+4].Key)))
                        right+=3;
                }
                var name=excerpt[words[left].Start..words[right].End];
                if (words[left].Contracted) name=name[2..];
                if (name.Length<=80) yield return new(name,excerpt);
            }
        }
    }
}
