using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record CitedCity(int Id, string Name, string Country, string QuotedName);

internal sealed partial class CityGazetteer
{
    private sealed record City(int Id, string Name, string Country, long Population, MapPoint Point);
    private readonly Dictionary<int, City> cities = [];
    private readonly Dictionary<string, List<City>> names = new(StringComparer.OrdinalIgnoreCase);

    internal static async Task<CityGazetteer?> LoadAsync(string path, CancellationToken token)
    {
        if (!File.Exists(path)) return null;
        var gazetteer = new CityGazetteer();
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        if (archive.GetEntry("cities15000.txt") is not { Length: > 0 and <= 32_000_000 } entry)
            throw new InvalidDataException("Expected the GeoNames cities15000 archive.");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            var fields = line.Split('\t');
            if (fields.Length != 19 || fields[6] != "P" ||
                !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                !double.TryParse(fields[4], CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(fields[5], CultureInfo.InvariantCulture, out var lon) ||
                lat is not (>= -85 and <= 85) || lon is not (>= -180 and <= 180) ||
                !long.TryParse(fields[14], NumberStyles.None, CultureInfo.InvariantCulture, out var population) ||
                fields[8].Length != 2) continue;
            var city = new City(id, fields[1], fields[8], population, new(lat, lon));
            if (!gazetteer.cities.TryAdd(id, city)) continue;
            foreach (var name in fields[3].Split(',').Prepend(fields[2]).Prepend(city.Name)
                         .Where(n => n.Length is >= 4 and <= 120 && char.IsLetter(n[0]) &&
                             n.All(c => char.IsLetter(c) || char.IsWhiteSpace(c) || c is '.' or '-' or '\'' or '’'))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!gazetteer.names.TryGetValue(name, out var group)) gazetteer.names.Add(name, group = []);
                group.Add(city);
            }
        }
        return gazetteer;
    }

    internal IEnumerable<CitedCity> Find(string quote)
    {
        var words = Words().Matches(quote);
        var matches = new Dictionary<int, (City City, string Text)>();
        for (var start = 0; start < words.Count; start++)
        {
            if (char.IsLower(quote[words[start].Index])) continue;
            for (var end = Math.Min(start + 3, words.Count - 1); end >= start; end--)
            {
                var name = quote[words[start].Index..(words[end].Index + words[end].Length)];
                if (!names.TryGetValue(name, out var group)) continue;
                foreach (var city in group)
                    if (!matches.TryGetValue(city.Id, out var prior) || prior.Text.Length < name.Length)
                        matches[city.Id] = (city, name);
                break;
            }
        }
        return matches.Values.OrderByDescending(m => m.City.Population).ThenBy(m => m.City.Id)
            .Select(m => new CitedCity(m.City.Id, m.City.Name, m.City.Country, m.Text));
    }

    internal MapPoint Point(int id) => cities[id].Point;

    [GeneratedRegex(@"[\p{L}\p{M}]+(?:[-’'][\p{L}\p{M}]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
