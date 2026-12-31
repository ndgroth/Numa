using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    // Keep scene IDs and UTF-16 offsets local. Every word in a request description
    // comes from the sound vocabulary, never the passage or the cast.
    public static IReadOnlyList<FoleyNeed> ImportNeeds(BookEdition book, CancellationToken token) =>
        ImportNeeds(book, token, Detection);

    internal static IReadOnlyList<FoleyNeed> ImportNeeds(BookEdition book, CancellationToken token, ManuscriptRules rules)
    {
        token.ThrowIfCancellationRequested();
        var cast = book.Characters.Select(c => (c.Name, Voice:c.ReadingVoice ?? ReadingVoice.Infer(c.PublicDescription ?? ""))).ToArray();
        var female = FeminineSoundNames(cast);
        var male = cast.SelectMany(c => new[] { c.Name, c.Name.Split(' ',2)[0] }.Select(name => (name,c.Voice)))
            .GroupBy(c => c.name,StringComparer.OrdinalIgnoreCase).Where(g => g.All(c => c.Voice.Range == "masculine"))
            .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names=book.Characters.SelectMany(c=>new[] { c.Name,c.Name.Split(' ',2)[0] }.Select(name=>(name,c.Id)))
            .ToLookup(c=>c.name,c=>c.Id,StringComparer.OrdinalIgnoreCase);
        var scanner = new ImportScanner(female,male,names,rules);
        var needs = new List<FoleyNeed>();
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (needs.Count >= SoundPerformanceSheet.MaximumEvents) break;
            if (scene.Ending || PovChoices.IsPicker(book,scene) || !WorldRules.CanSense(scene,scene.ViewpointId,"hearing") ||
                string.IsNullOrWhiteSpace(scene.Passage) || IsExposition(scene.Location,scene.Passage)) continue;
            var remaining = Math.Min(StorySound.MaximumPassageSounds,SoundPerformanceSheet.MaximumEvents-needs.Count);
            needs.AddRange(scanner.SceneNeeds(scene,remaining,token));
        }
        return needs;
    }

    private sealed partial class ImportScanner(IReadOnlySet<string> female, IReadOnlySet<string> male,
        ILookup<string,string> names, ManuscriptRules rules)
    {
        private static readonly Regex Unrealized = Clue(
            @"\b(?:no|never|not|without|nothing|silently|soundless(?:ly)?|inaudible|pretend(?:ed|ing)?|imagined|photographs?|pictures?|dream(?:ed|t)?|" + NegativeAuxiliary + @")\b");
        private static readonly Regex Utterance = Clue(
            @"\b(?<actor>[\p{L}'’-]+) (?:(?:both|all|quietly|softly|loudly|mockingly|haughtily|suddenly|impatiently) )?" +
            @"(?<sound>laughed|giggled|chuckled|snickered|gasped|sobbed|wept|panted|moaned|groaned|" +
            @"(?:was|were|started|began) (?:laughing|giggling|sobbing|crying|panting|breathing hard)|" +
            @"sighed|exhaled|huffed|breathed out|purred (?:softly )?(?:in|with) (?:pleasure|contentment|satisfaction)|" +
            @"(?:gave|let out|stifled) (?:a |an )?(?:little |soft |short |small |quiet |muffled |mocking |haughty |impatient |frustrated |low |deep )?(?:laugh|giggle|chuckle|gasp|sob|moan|groan|sigh|huff|purr)|" +
            @"(?:got|get) the giggles|(?:was )?breathing (?:heavily|hard|fast|noisily))\b");
        private static readonly Regex Sob = Clue(@"\b(?:first |quiet |soft |small )?sob (?:broke out of|escaped|shook) (?<actor>her|him|them)\b");
        private static readonly Regex Gravel = Clue(
            @"\b(?:(?:footsteps|footfalls|boots|shoes|heels|feet|walked|walking|strode|stepped|(?:person|visitor|worker|courier|man|woman|he|she|they) cross(?:ed|ing)) " +
            @"(?:(?:crunched|crunching|briskly|slowly|quickly) )?(?:(?:over|on|across|through) )?(?:the )?gravel|" +
            @"gravel (?:crunched|crunching) (?:under|beneath) (?:her |his |their |the )?(?:boots|shoes|heels|feet|footsteps))\b");
        private static readonly Regex Leaves = Clue(
            @"\b(?:(?:wind|breeze) (?:rustled|stirred|whispered through|blew through|moved through|blowing through|rustling through|in|through) (?:the )?(?:leaves|trees|foliage)|" +
            @"(?:leaves|foliage) (?:rustled|rustling|whispered|rattled) (?:in|with) (?:the |a )?(?:wind|breeze))\b");
        private static readonly Regex Latex = Clue(@"\blatex\b");
        private static readonly Regex GloveSnap = Clue(@"\b(?:gloves?|cuffs?) snap(?:ped|s)?\b|\bsnap(?:ped|s)? (?:on |back )?(?:his |her |the )?(?:latex |rubber )?gloves?\b");
        private static readonly Regex Fan = Clue(@"\b(?:fan|fans)\b");
        private static readonly Regex Squeak = Clue(@"\b(?:squeak\w*|creak\w*|squeal\w*)\b");
        private static readonly Regex Stretch = Clue(@"\b(?:stretching|stretched (?:as|when|with)|drew (?:smooth|tight|taut)|drew the latex aside|drawn (?:it |his |her )?.{0,26}down|pulled taut|tugged at|eased the hem down)\b");
        private static readonly Regex Rub = Clue(@"\b(?:rubbed|rubbing|brushed|brushing|smoothed|smooth the latex|friction|peeled|came away with a small sound)\b");
        private static readonly Regex Crease = Clue(@"\b(?:creased (?:as|when|with)|creasing|crinkled|crackled|rustled|swished|folds went out|drew into a crease|latex shifted)\b");
        private static readonly Regex Walk = Clue(@"\b(?:walk(?:ed|ing)|strides?|stepp(?:ed|ing)|each step|crossed)\b");
        private static readonly Regex Exertion = Clue(@"\b(?:pain\w*|hurt|aching|effort|strain\w*|lift(?:ed|ing)|exertion|exhaust\w*|injur\w*|winded)\b");
        private static readonly Regex Mocking = Clue(@"\b(?:mock\w*|sneer\w*|deris\w*|taunt\w*|snicker\w*|ridicul\w*)\b");
        private static readonly Regex Haughty = Clue(@"\b(?:haught\w*|superior|lofty|contempt\w*|scorn\w*|condescend\w*)\b");
        private static readonly Regex Muted = Clue(@"\b(?:muffl\w*|muted|stifl\w*|suppress\w*|under (?:his|her) breath|quietly|softly)\b");
        private static readonly Regex Plural = Clue(@"\b(?:they|both|together|women|girls|men|friends|people|guests|crowd|everyone|with them|chorus)\b");
        private static readonly Regex Companion = Clue(@"\b(?:laughing|laughed|giggled|chuckled) with (?<other>[\p{L}’'-]+)\b");
        private static readonly Regex Heavy = Clue(@"\b(?:heavy|hard|harder|beating|driving|lashed|downpour|storm|pounding|torrential)\b");
        private static readonly Regex RainContact = Clue(@"\b(?:rain(?:ed|ing|fall|drops)?|drizzl\w*|drops|patter\w*|beating|drumming|hammer\w*|rattl\w*|downpour)\b");
        private static readonly Regex Distant = Clue(@"\b(?:distant|far away|distance|far off|out in the bay|offshore)\b");
        private static readonly Regex OpeningWord = Clue(@"^\S+");
        private static readonly Regex Depiction = Clue(@"\b(?:photos?|photographs?|pictures?|portraits?|snapshots?)\b");
        private static readonly Regex Camera = Clue(@"\b(?:photographer|camera|lens)\b");
        private static readonly Regex OngoingReaction = Clue(@"\b(?:was|were) \p{L}+ing\b");
        private static readonly Regex CloseDoor = Clue(@"\b(?:shut|shuts|shutting|closed|closes|closing|latched|clicked|slammed|slams)\b");
        private static readonly Regex LooseKeys = Clue(@"\b(?:jingle\w*|clink\w*|rattl\w*|keyring|keys on|bunch|keys out)\b");
        private static readonly Regex PourDrink = Clue(@"\b(?:coffee|tea|wine|drink|cups?|mugs?|glass(?:es)?|teapot)\b");
        private static readonly Regex Listener = Clue(@"\b(?:hear|heard|hearing) (?:a |the )?(?<actor>[\p{L}’'-]+) (?:laughing|giggling|chuckling|laugh|giggle|chuckle)\b");

        internal IEnumerable<FoleyNeed> SceneNeeds(Scene scene,int limit,CancellationToken token)
        {
            var original = scene.PassageSounds ?? [];
            if (scene.Ambience == StorySound.Silence && original.Count == 0) return [];
            var audible = AudibleText(scene.Passage);
            if (string.IsNullOrWhiteSpace(audible)) return [];
            var native = original.ToHashSet();
            var speaking=scene.Speech.Select(s=>s.CharacterId).ToHashSet();
            var results = new List<(PassageSound Sound,FoleyNeed Need)>();
            var known = SourceScore(scene,female,rules);
            void Add(PassageSound sound, bool authored, string? voice = null)
            {
                if (scene.OmittedSounds?.Contains((sound.Cue,sound.Start))==true ||
                    results.Count >= limit || sound.Length is < 1 or > StorySound.MaximumSoundEvidenceLength ||
                    sound.Start < 0 || sound.Start > audible.Length-sound.Length || !AudibleOccurrence(audible,sound.Start) ||
                    UnheardAction(audible,sound.Start,sound.Length)) return;
                var span = audible.Substring(sound.Start,sound.Length);
                if (string.IsNullOrWhiteSpace(span) || Unrealized.IsMatch(span) || QuietSetting().IsMatch(span)) return;
                var context = Clause(audible,sound.Start,sound.Length,out _);
                var contact = IsContact(sound.Cue, sound.Design?.Description);
                var evidence = contact ? ContactEvidence(sound.Cue, sound.Design?.Description, audible,
                    sound.Start, sound.Start + sound.Length, 0, audible.Length) : span;
                if (voice != null && DepictedReaction(audible, sound.Start, span, context)) return;
                if (IsWeatherCue(sound.Cue) && (ManuscriptWeather.IsNonCurrent(context) ||
                    ManuscriptWeather.IsRecollection(context) || sound.Cue=="rain" &&
                    (SilentRain.IsMatch(context) || ManuscriptWeather.Change(context)==ManuscriptWeather.RainStopped))) return;
                var key = authored ? $"{sound.Cue}:{sound.Start}" : $"{sound.Cue}:{sound.Start}:{sound.Length}";
                var need = rules.Describe(scene.Id,key,sound.Design?.Description) ??
                    Gesture(scene,key,sound,span,context,audible) ??
                    rules.Refine(scene.Id,key,sound,span,context,audible) ??
                    Describe(scene,key,sound,span,contact ? evidence : context,voice);
                if (need is not null && sound.Design is { } design)
                    need = need with { Loop = design.Mode == "continuous", Seconds = design.Seconds ?? need.Seconds };
                if (need is not null && contact)
                    need = DirectContact(need, evidence);
                if (need?.Voice is "male" or "female")
                {
                    var actor=Listener.Match(span).Groups["actor"].Value;
                    if (actor.Length==0) actor=Utterance.Match(span).Groups["actor"].Value;
                    if (actor.Length==0) actor=span.Split(' ',2)[0];
                    var candidates=names[actor].Distinct().ToArray();
                    if (candidates.Length>1) candidates=candidates.Where(speaking.Contains).ToArray();
                    if (candidates is [var role]) need=need with { Performer=role };
                }
                if (need is null || results.Any(r => r.Need.Key == key || Overlaps(r.Sound,sound) &&
                    (SameSound(r.Sound.Cue,sound.Cue) || r.Need.Source == need.Source))) return;
                results.Add((sound,need));
            }

            foreach (var sound in known.OrderByDescending(native.Contains))
            {
                token.ThrowIfCancellationRequested();
                Add(sound,native.Contains(sound));
            }
            foreach (var pattern in new[] { Utterance,Sob,Gravel,Leaves,Latex,Clothing,HandAction })
            {
                foreach (Match match in pattern.Matches(audible))
                {
                    if (results.Count >= limit) break;
                    token.ThrowIfCancellationRequested();
                    if (!AudibleOccurrence(audible,match)) continue;
                    var actor = match.Groups["actor"].Value;
                    var voice = Voice(actor);
                    if (actor.Length > 0 && voice is null) continue;
                    if (pattern == Leaves && !AudibleWeather("wind",audible,match)) continue;
                    if (pattern == Latex || pattern == Clothing)
                    {
                        var clause = Clause(audible,match.Index,match.Length,out var start);
                        if (pattern==Latex ? LatexStyle(clause)!=null : GarmentAction.IsMatch(clause))
                            Add(new(start,clause.Length,"fabric"),false);
                        continue;
                    }
                    var cue = pattern == Gravel ? "footsteps" : pattern == Leaves ? "wind" : StorySound.Custom;
                    Add(new(match.Index,match.Length,cue),false,voice);
                }
            }
            var opening = audible[..Math.Min(240,audible.Length)];
            if (scene.Ambience != StorySound.Silence && results.Count < limit &&
                !known.Any(s => StorySound.Ambiences.Contains(s.Cue)) &&
                OpeningWord.Match(audible) is { Success:true } first &&
                !QuietSetting().IsMatch(opening) && !Hush.IsMatch(opening))
            {
                var bed = scene.Ambience ?? (Indoors(RoomFor(scene.Location)) ? "room" : null);
                if (bed is "room" or "ventilation" or "coast" or "wind" or "rain")
                    Add(new(0,first.Length,bed),false);
            }
            return results.OrderBy(pair => pair.Sound.Start).Select(pair => pair.Need);
        }

        private static bool DepictedReaction(string text, int start, string span, string clause)
        {
            if (Depiction.IsMatch(clause)) return true;
            // A camera alone can be present at a live event. For a description
            // spanning sentences, require the still image on both sides of the
            // reaction and keep the confirming reference in this paragraph.
            if (!OngoingReaction.IsMatch(span) || !Camera.IsMatch(clause) ||
                !Depiction.IsMatch(text.AsSpan(Math.Max(0, start - 480)..start))) return false;
            var end = start + span.Length;
            var after = text.AsSpan(end, Math.Min(320, text.Length - end));
            var boundary = after.IndexOfAny('\r','\n');
            return Depiction.IsMatch(boundary < 0 ? after : after[..boundary]);
        }

        private static string Clause(string text,int start,int length,out int offset)
        {
            const string stop = ".!?;:\n";
            var left = ClauseStart(text, start, 60);
            var end = start+length;
            var after = text.AsSpan(end,Math.Min(88,text.Length-end));
            // Some reviewed anchors include the sentence terminator. The
            // following sentence must not supply a material or deny this cue.
            var boundary = end > 0 && stop.Contains(text[end-1]) ? 0 : after.IndexOfAny(stop);
            var right = end+(boundary < 0 ? after.Length : boundary);
            while (left < right && char.IsWhiteSpace(text[left])) left++;
            offset = left;
            return text[left..right].TrimEnd();
        }

        private string? Voice(string actor) => actor.ToLowerInvariant() switch
        {
            "he" or "him" or "man" or "boy" or "his" => "male",
            "she" or "her" or "woman" or "girl" => "female",
            "they" or "them" or "both" or "women" or "men" or "guests" or "people" or "girls" => "group",
            "i" or "someone" or "somebody" or "person" => "neutral",
            _ => female.Contains(actor) ? "female" : male.Contains(actor) ? "male" : null
        };

        private static string? LatexStyle(string text)
        {
            if (GloveSnap.IsMatch(text)) return "snap";
            if (Walk.IsMatch(text) && (Rub.IsMatch(text) || Squeak.IsMatch(text) || Crease.IsMatch(text) ||
                text.Contains("in latex",StringComparison.OrdinalIgnoreCase))) return "walk";
            if (Rub.IsMatch(text)) return "rub";
            if (Squeak.IsMatch(text)) return "squeak";
            if (Stretch.IsMatch(text)) return "stretch";
            return Crease.IsMatch(text) ? "crease" : null;
        }

        private FoleyNeed? Describe(Scene scene,string key,PassageSound sound,string span,string context,string? voice)
        {
            var cue = sound.Cue;
            var design = sound.Design?.Description;
            string id = scene.Id;
            FoleyNeed Bed(string source,string description,bool generate = false) =>
                new(id,key,source,description,10,true,CanGenerate:generate,Gain:.36);
            FoleyNeed Effect(string source,string description) => new(id,key,source,description,2,false);

            if (cue == "fabric" || cue == "snap" && !span.Contains("finger",StringComparison.OrdinalIgnoreCase) ||
                cue == "custom" && (design=="latex squeak" || design=="rubber squeak" && Latex.IsMatch(context)))
            {
                var style = design == "latex squeak" ? "squeak" : Latex.IsMatch(context) ? LatexStyle(context) : null;
                if (style != null)
                {
                    var detail = style switch
                    {
                        "rub" => "gentle rubbing friction between two layers of latex clothing",
                        "stretch" => "brief taut stretch and release of thin latex clothing",
                        "snap" => "one sharp snap of a latex glove cuff",
                        "walk" => "rhythmic swish of latex clothing while walking, no footfalls",
                        "crease" => "soft creasing and unfolding of a thin latex garment",
                        _ => "one tiny dry squeak from a folding latex garment"
                    };
                    return new(id,key,"latex",detail,style=="walk" ? 4 : 2,false,
                        Style:style,Material:"latex",CanGenerate:true,Gain:.38);
                }
            }
            if (voice != null || cue is "femalelaugh" or "laughter" or "inhale" or "sigh")
                return Vocal(id,key,cue,span,context,voice);
            if (cue=="stepstop") return null;
            if (SoundPerformance.IsMovement(cue))
                return Steps(id,key,cue,context);
            if (cue == StorySound.Custom) return null;
            if (cue is "room" or "ventilation")
            {
                // Later time cuts in a chapter can be in a different building.
                // Don't borrow the opening location to describe those rooms.
                var location=SettingFor(span) ?? (sound.Start==0 || cue=="ventilation" ? SettingFor(scene.Location) : null);
                var setting = location switch
                {
                    "kitchen" => "kitchen", "bedroom" => "bedroom", "library" => "study",
                    "marblehall" => "hall", "hospitalhall" or "examination" => "clinic",
                    "underground" => "basement", "manor" => "mansion", "hotellobby" => "hotel hall",
                    _ => null
                };
                if (cue == "ventilation")
                    return Fan.IsMatch(span)
                        ? Bed("fan","steady quiet electric fan hum",true)
                        : Bed("ventilation",$"steady {setting ?? "indoor"} ventilation airflow");
                return Bed("room",$"quiet {setting ?? "indoor"} room tone",setting != null);
            }
            if (cue == "rain")
            {
                var material = !RainContact.IsMatch(context) ? null :
                    context.Contains("roof",StringComparison.OrdinalIgnoreCase) ? "roof" :
                    context.Contains("leaves",StringComparison.OrdinalIgnoreCase) ? "leaves" :
                    context.Contains("window",StringComparison.OrdinalIgnoreCase) ||
                    context.Contains("glass",StringComparison.OrdinalIgnoreCase) ||
                    context.Contains("pane",StringComparison.OrdinalIgnoreCase) ? "glass" : null;
                var style = Heavy.IsMatch(context) ? "heavy" : "light";
                return new(id,key,"rain",$"{style} rain" + (material==null ? "" : $" on {material}"),
                    10,true,Style:style,Material:material,CanGenerate:true,Gain:.45);
            }
            if (cue is "thunder" or "thunderroll")
            {
                var style = Distant.IsMatch(context) ? "distant" : cue == "thunderroll" ? "rolling" : "close";
                return new(id,key,"thunder",style+" thunder "+(cue=="thunder" ? "clap" : "rumble"),
                    cue=="thunder" ? 3 : 6,false,Style:style,CanGenerate:true);
            }
            return cue switch
            {
                "wind" when Leaves.IsMatch(context) => Bed("leaves","breeze rustling through tree leaves",true),
                "wind" => Bed("wind","steady outdoor wind"),
                "coast" => Bed("coast","distant coastal surf and breaking waves"),
                "road" => Bed("road","distant car traffic"),
                "refrigerator" => Effect("refrigerator","refrigerator compressor hum"),
                "icebin" => Effect("icebin","ice cubes dropping into a bin"),
                "keys" when LooseKeys.IsMatch(span) => Effect("keys","metal keys jingling briefly"),
                "door" when CloseDoor.IsMatch(span) =>
                    Effect("door",StrongContact.IsMatch(context) ? "door slamming shut" : "door latch click"),
                "drawer" when span.Contains("shut",StringComparison.OrdinalIgnoreCase) ||
                    span.Contains("clos",StringComparison.OrdinalIgnoreCase) => Effect("drawer","drawer sliding closed"),
                "fabric" => Effect("fabric","brief soft fabric rustle"),
                "bell" => Effect("bell", BellDescription(span)),
                "pour" when PourDrink.IsMatch(context) => Effect("pour","liquid pouring into a cup"),
                _ => null
            };
        }

        private FoleyNeed? Vocal(string id,string key,string cue,string span,string context,string? voice)
        {
            bool Has(string word) => span.Contains(word,StringComparison.OrdinalIgnoreCase);
            if (Plural.IsMatch(span) || span.Contains("them laughing",StringComparison.OrdinalIgnoreCase) ||
                Companion.Match(span) is { Success:true } pair && Voice(pair.Groups["other"].Value)!=null) voice = "group";
            voice ??= Voice(Listener.Match(span).Groups["actor"].Value) ?? Voice(Utterance.Match(span).Groups["actor"].Value) ??
                Voice(span.Split(' ',2)[0]) ?? (cue == "femalelaugh" ? "female" : "neutral");
            string source = Has("giggl") ? "giggle" : Has("gasp") ? "gasp" :
                Has("sob") || Has("crying") || Has("wept") ? "crying" :
                Has("purr") ? "purr" :
                Has("moan") || Has("groan") ? Exertion.IsMatch(context) ? "moan" : Has("groan") ? "groan" : "moan" :
                Has("sigh") || Has("huff") || Has("exhal") || Has("breathed out") ?
                    Annoyance.IsMatch(context) || Has("huff") ? "exhale" : Has("sigh") ? "sigh" : "breathing" :
                cue is "sigh" or "inhale" || Has("pant") || Has("breathing") ? "breathing" : "laugh";
            if (source is "moan" or "groan" or "purr" && !Exertion.IsMatch(context) &&
                !Comfort.IsMatch(context) && !Annoyance.IsMatch(context) && !Has("purr")) return null;
            var style = source switch
            {
                "moan" when Exertion.IsMatch(context) => "exertion",
                "moan" => "comfort",
                "groan" => Annoyance.IsMatch(context) ? "frustrated" : "relief",
                "purr" => "warm",
                "sigh" => Comfort.IsMatch(context) ? "contentment" : "relief",
                "exhale" => context.Contains("frustrat",StringComparison.OrdinalIgnoreCase) ? "frustrated" : "impatient",
                "crying" => "soft",
                "gasp" => "short",
                "breathing" when context.Contains("exhaust",StringComparison.OrdinalIgnoreCase) => "exhausted",
                "breathing" when Exertion.IsMatch(context) || Has("hard") || Has("pant") || Has("heavily") => "laboured",
                "breathing" when cue=="inhale" && !Has("short") && !Has("quick") => "inhale",
                "breathing" => cue=="sigh" || Has("breathed out") || Has("exhal") ? "soft" : "short",
                _ when Mocking.IsMatch(context) => "mocking",
                _ when Haughty.IsMatch(context) => "haughty",
                _ when Muted.IsMatch(context) => "muted",
                _ => "amused"
            };
            string performer = voice == "group" ? "small group" : "solo "+voice;
            var action = source switch
            {
                "laugh" => "laughter", "crying" => "crying with a quiet sob",
                "moan" when style=="exertion" => "brief groan of physical strain",
                "moan" => "gentle sustained closed-mouth hum of comfort",
                "purr" => "low vibrating human hum of contentment",
                "groan" => "deep throaty groan",
                "exhale" => "short huff of air",
                "sigh" => "relaxed airy sigh",
                "breathing" when cue=="sigh" => "audible exhale", "breathing" when style=="inhale" => "gentle breath in", _ => source
            };
            return new(id,key,source,$"{style} {performer} {action}, no words",
                source=="crying" || voice=="group" ? 4 : source=="laugh" ? 3 : 2,false,
                voice,style,CanGenerate:style!="inhale" && (voice is "female" or "male" || voice=="group" && source=="laugh"),Gain:.48);
        }

        internal static FoleyNeed Steps(string id,string key,string cue,string context)
        {
            var step = FootworkDetails(cue, context);
            var style = step.Scuff ? "scuff" : step.Tap ? null : step.Pace;
            var sound = step.Scuff ? "one shoe scuff" : step.Tap ? "one heel tap" :
                step.Source == "heels" ? "high heels walking" : "walking footsteps";
            var description = (style is "slow" or "brisk" ? style+" " : "") + StepDescription(sound,context) +
                (step.Material == null ? "" : " on "+step.Material);
            var seconds = step.Tap || step.Scuff ? 1 : step.Pace switch { "slow" => 6, "brisk" => 3, _ => 4 };
            return new(id, key, step.Source, description, seconds, false, Style:style, Material:step.Material,
                CanGenerate:step.Material != null, Contacts:step.Contacts);
        }
    }
}
