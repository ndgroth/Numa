namespace Numa.Core;

internal static partial class BookValidator
{
    private static void ValidateIdentities(BookEdition book)
    {
        var files = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var identities = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var image in book.ReviewedImages())
        {
            var subjects = string.Join("/",image.Subjects.Order(StringComparer.Ordinal));
            if (files.TryGetValue(image.File,out var hash) && !hash.Equals(image.Sha256,StringComparison.OrdinalIgnoreCase) ||
                identities.TryGetValue(image.Sha256,out var previous) && previous != subjects)
                throw new BookValidationException($"Conflicting reviews of {image.File}.");
            files[image.File] = image.Sha256;
            identities[image.Sha256] = subjects;
        }
    }

    private static void ValidateMedia(BookEdition book,Scene scene,
        Lazy<ILookup<(string Actor,string Contact),string>> reactions)
    {
        if (scene.Insets is { } insets)
        {
            if (book.FormatVersion < 19 || insets.Count > 32 || scene.Id == "choose-viewpoint")
                throw new BookValidationException($"Invalid inset collection in {scene.Id}.");
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var inset in insets)
            {
                if (inset is null || inset.File is not { Length: > 0 and <= 180 } || !files.Add(inset.File) ||
                    Path.GetFileName(inset.File) != inset.File ||
                    Path.GetExtension(inset.File).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".webp") ||
                    inset.Sha256 is not { Length: 64 } || !inset.Sha256.All(char.IsAsciiHexDigit) ||
                    !PassageInset.IsValidSide(inset.Side) || string.IsNullOrWhiteSpace(inset.Alt) || inset.Alt.Length > 500 ||
                    string.IsNullOrWhiteSpace(inset.AfterText) || inset.AfterText.Length > 512 ||
                    scene.Passage.IndexOf(inset.AfterText, StringComparison.Ordinal) < 0 ||
                    scene.Passage.IndexOf(inset.AfterText, StringComparison.Ordinal) != scene.Passage.LastIndexOf(inset.AfterText, StringComparison.Ordinal))
                    throw new BookValidationException($"Each inset in {scene.Id} needs a reviewed image and a unique anchor.");
                Asset(inset.File, $"{scene.Id}.insets");
            }
        }
        if (scene.Media is not { } media) return;
        if (media.Music is { } music && (book.FormatVersion < 12 ||
            music.Mood is not ("still" or "warm" or "wistful" or "uneasy" or "urgent") ||
            music.Tension is not (>=0 and <=1) || music.Theme is not { Length: >0 and <=64 } ||
            music.Theme.Any(ch=>!char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_'))))
            throw new BookValidationException($"Invalid musical direction in {scene.Id}.");
        if (book.FormatVersion < 11 || scene.Ending || scene.Id == "choose-viewpoint" ||
            media.Images is not { Count: <= 48 } || media.Sounds is not { Count: <= StorySound.MaximumPassageSounds } ||
            media.Voices is not { Count: <= 256 }) throw new BookValidationException($"Invalid media in {scene.Id}.");

        bool Present(string id) => id == scene.ViewpointId || scene.People.Any(p => p.Id == id);
        bool Visible(MediaCondition when)
        {
            if (when == null || when.Facts is not { Count: <= 16 } || when.Items is not { Count: <= 16 } ||
                when.Situations is not { Count: <= 16 } || when.Environment != null && !EnvironmentCondition.KnownKind(when.Environment) ||
                scene.Interventions.Count != 0 && (when.Facts.Count != 0 || when.Items.Count != 0 || when.Situations.Count != 0))
                return false;
            if (when.UsesMediaState && (book.FormatVersion < BookEdition.MediaStateFormat ||
                scene.Interventions.Count!=0 || scene.ViewpointId=="source-narrator")) return false;
            if (when.Posture is {} posture && (scene.World?.Body is not {} body ||
                posture!=body.Posture && !body.Demands.Any(d=>d.EndPosture==posture))) return false;
            if (when.Feeling is {} feeling &&
                !scene.People.Any(p=>reactions.Value[(scene.ViewpointId,p.Id)].Contains(feeling))) return false;
            if (when.Vacated is {} vacancies && (vacancies.Count is <1 or >16 ||
                vacancies.Distinct().Count()!=vacancies.Count ||
                vacancies.Any(id=>!scene.LocationClaims.Any(c=>c.ItemId==id)))) return false;
            if (when.Wearing is { } keys && (book.FormatVersion < BookEdition.EncounterFormat ||
                keys.Count is < 1 or > 16 || keys.Distinct().Count() != keys.Count ||
                keys.Any(key => string.IsNullOrWhiteSpace(key) ||
                    scene.World?.Body?.Wardrobe?.Any(w => w?.Key == key && !w.Pictured) != true))) return false;
            return when.Facts.Distinct().Count() == when.Facts.Count &&
                when.Facts.All(id => book.Facts.Any(f => f.Id == id && FactVisibility.ForViewpoint(f,scene))) &&
                when.Items.All(p => p.Value is { Length: >0 and <= 80 } &&
                    (scene.InitialPlacements.Any(i => i.Id == p.Key) || scene.Possessions.Any(i => i.Id == p.Key))) &&
                when.Situations.All(p => book.Situations.Any(s => s.Id == p.Key && s.ShowValue &&
                    !(s.Minimum > p.Value || s.Maximum < p.Value)));
        }
        foreach (var direction in media.Voices)
            if (direction == null || !ReadingVoice.ValidDelivery(direction.Delivery) || !Visible(direction.When) ||
                !Present(direction.CharacterId) && !scene.Speakers.Any(p=>p.Id==direction.CharacterId) ||
                direction.LineStart is int start && !scene.Speech.Any(s=>s.CharacterId==direction.CharacterId && s.Start==start))
                throw new BookValidationException($"Invalid speaker, line or disclosure in {scene.Id}.media.voices.");

        static bool Position(SoundPosition? p) => p is { Pan: >= -1 and <= 1, Metres: >= 0 and <= 10000,
            Material:"open" or "cloth" or "glass" or "wood" or "stone" or "water" };
        var quotes = media.Sounds.Count == 0 ? [] : SpeechAttribution.QuotationRanges(scene.Passage).ToArray();
        foreach (var sound in media.Sounds)
            if (sound is null || !Position(sound.From) || sound.To != null && !Position(sound.To) ||
                sound.When != null && !Visible(sound.When) ||
                scene.PassageSounds?.Any(s => s.Start == sound.Start && s.Cue == sound.Cue &&
                    !quotes.Any(q=>q.Start.Value<s.Start+s.Length && q.End.Value>s.Start)) != true)
                throw new BookValidationException($"Invalid placement or unanchored sound in {scene.Id}.media.sounds.");

        foreach (var image in media.Images)
        {
            if (image is null || image.File is not { Length: > 0 and <= 180 } ||
                Path.GetFileName(image.File) != image.File || Path.GetExtension(image.File).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".webp") ||
                image.Sha256 is not { Length:64 } || !image.Sha256.All(char.IsAsciiHexDigit) ||
                image.Subjects is not { Count: <= 21 } || image.Subjects.Distinct().Count() != image.Subjects.Count ||
                !image.Subjects.All(Present) || image.PortraitFor is { } actor && !image.Subjects.SequenceEqual([actor]) ||
                image.Arrival is int arrival && (arrival < 0 || arrival >= scene.Arrivals.Count) || !Visible(image.When) ||
                image.When.Vacated!=null && image.PortraitFor!=null ||
                (image.When.Posture!=null || image.When.Feeling!=null) && !image.Subjects.Contains(scene.ViewpointId) ||
                image.When.Wearing?.Any(key => !image.Subjects.Contains(
                    scene.World!.Body!.Wardrobe!.First(w => w.Key == key).WearerId ?? scene.ViewpointId)) == true)
                throw new BookValidationException($"Invalid reviewed illustration in {scene.Id}.media.images.");
            Asset(image.File,$"{scene.Id}.media.images");
        }
    }
}
