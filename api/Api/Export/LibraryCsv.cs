using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CollectionsUltimate.Domain;

namespace CollectionsUltimate.Api.Export;

/// <summary>
/// Turns a household's books into a CSV file that opens cleanly in Excel, Numbers and Google Sheets.
/// Kept free of I/O so it can be unit tested.
/// </summary>
public static class LibraryCsv
{
    public static readonly string[] Headers =
    [
        "Title", "Subtitle", "Authors", "Series", "Volume",
        "Publisher", "Year published", "Pages", "Format", "Binding", "Edition", "Language",
        "ISBN-13", "ISBN-10", "Other identifiers",
        "Tags", "Subjects",
        "Library", "Location", "Status", "Condition",
        "Reading status", "Date started", "Date finished", "Rating",
        "Acquired on", "Price", "Barcode", "Notes", "Description", "Added on",
    ];

    // Names from dbo.IdentifierType; ISBNs get their own columns.
    private static readonly Dictionary<int, string> IdentifierNames = new()
    {
        [3] = "ASIN", [4] = "OCLC", [5] = "LCCN", [7] = "ISSN", [8] = "OCLC", [9] = "OCLCWork",
        [10] = "DOI", [11] = "GoogleBooks", [12] = "Goodreads", [13] = "LibraryThing",
        [14] = "OpenLibrary", [15] = "DNB", [16] = "BNF", [17] = "NLA", [18] = "NDL",
        [19] = "LAC", [20] = "BL",
    };

    private const int Isbn10Type = 1;
    private const int Isbn13Type = 2;

    /// <summary>Builds the CSV text, header row first, with CRLF line endings.</summary>
    /// <param name="items">The books to write.</param>
    /// <param name="libraryNames">Library id to name, for the Library column.</param>
    public static string Build(IEnumerable<ItemSearchResult> items, IReadOnlyDictionary<Guid, string> libraryNames)
    {
        var sb = new StringBuilder();
        AppendRow(sb, Headers.Select(Field));

        foreach (var i in items)
        {
            var ids = ParseIdentifiers(i.Identifiers);
            string? library = i.LibraryId is { } libId && libraryNames.TryGetValue(libId, out var name) ? name : null;

            AppendRow(sb,
            [
                Text(i.Title), Text(i.Subtitle), Text(i.Authors), Text(i.SeriesName), Text(i.VolumeNumber),
                Text(i.Publisher), Num(i.PublishedYear), Num(i.PageCount), Text(i.Format), Text(i.Binding),
                Text(Edition(i)), Text(i.EditionLanguage ?? i.WorkLanguage),
                Code(ids.Isbn13), Code(ids.Isbn10), Text(ids.Others),
                Text(Join(i.Tags)), Text(Join(i.Subjects)),
                Text(library), Text(i.LocationName), Text(i.Status), Text(i.Condition),
                Text(i.ReadStatus), Text(i.DateStarted), Text(i.CompletedDate), Num(i.UserRating),
                Text(i.AcquiredOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                Num(i.Price), Code(i.Barcode), Text(i.Notes), Text(i.WorkDescription),
                Text(i.CreatedUtc.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ]);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Merges search rows that are the same book. The item search returns one row per series a work
    /// belongs to; the export wants one row per physical copy, with every series listed.
    /// Order is kept; different copies of the same work stay separate.
    /// </summary>
    public static List<ItemSearchResult> OneRowPerItem(IEnumerable<ItemSearchResult> rows)
    {
        var order = new List<Guid>();
        var groups = new Dictionary<Guid, List<ItemSearchResult>>();
        foreach (var row in rows)
        {
            if (!groups.TryGetValue(row.ItemId, out var list))
            {
                groups[row.ItemId] = list = [];
                order.Add(row.ItemId);
            }
            list.Add(row);
        }

        return order.Select(id =>
        {
            var list = groups[id];
            if (list.Count == 1) return list[0];

            var series = list
                .Where(r => !string.IsNullOrWhiteSpace(r.SeriesName))
                .GroupBy(r => r.SeriesName!, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            var anyVolume = series.Any(r => !string.IsNullOrWhiteSpace(r.VolumeNumber));
            return list[0] with
            {
                SeriesName = series.Count == 0 ? null : string.Join("; ", series.Select(r => r.SeriesName)),
                VolumeNumber = anyVolume ? string.Join("; ", series.Select(r => r.VolumeNumber ?? "")) : null,
            };
        }).ToList();
    }

    /// <summary>
    /// The book's edition. The form saves "Edition" (e.g. "Revised") in the edition's metadata and
    /// "Edition statement" in its own column; both are kept.
    /// </summary>
    public static string? Edition(ItemSearchResult item)
    {
        string? fromMetadata = null;
        if (!string.IsNullOrWhiteSpace(item.EditionMetadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(item.EditionMetadataJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("edition", out var e)
                    && e.ValueKind == JsonValueKind.String)
                    fromMetadata = e.GetString()?.Trim();
            }
            catch (JsonException)
            {
                // Bad metadata shouldn't stop the export.
            }
        }

        var parts = new[] { fromMetadata, item.EditionStatement?.Trim() }
            .Where(v => !string.IsNullOrEmpty(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static readonly Regex DigitsOnly = new(@"^[0-9]+[Xx]?$", RegexOptions.Compiled);

    /// <summary>
    /// An ISBN or barcode cell. Spreadsheets turn "0140449337" into the number 140449337 and long
    /// barcodes into 9.78E+12, so an all-digit code is written as ="0140449337", which Excel,
    /// Numbers and Google Sheets all read as text (the same trick Goodreads exports use).
    /// </summary>
    public static string Code(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var trimmed = value.Trim();
        return DigitsOnly.IsMatch(trimmed) ? Field($"=\"{trimmed}\"") : Text(value);
    }

    /// <summary>Splits the "type:value||type:value" identifier list from the item search.</summary>
    public static (string? Isbn13, string? Isbn10, string? Others) ParseIdentifiers(string? identifiers)
    {
        if (string.IsNullOrWhiteSpace(identifiers)) return (null, null, null);

        var isbn13 = new List<string>();
        var isbn10 = new List<string>();
        var others = new List<string>();
        foreach (var pair in identifiers.Split("||", StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = pair.IndexOf(':');
            if (colon <= 0 || !int.TryParse(pair[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out var type))
                continue;
            var value = pair[(colon + 1)..].Trim();
            if (value.Length == 0) continue;

            if (type == Isbn13Type) Add(isbn13, value);
            else if (type == Isbn10Type) Add(isbn10, value);
            else Add(others, $"{(IdentifierNames.TryGetValue(type, out var n) ? n : $"Type {type}")}: {value}");
        }

        return (NullIfEmpty(isbn13), NullIfEmpty(isbn10), NullIfEmpty(others));

        static void Add(List<string> list, string value)
        {
            if (!list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }
        static string? NullIfEmpty(List<string> list) => list.Count == 0 ? null : string.Join("; ", list);
    }

    /// <summary>
    /// A text cell. Text that a spreadsheet would treat as a formula gets a leading apostrophe,
    /// so a title like "=HYPERLINK(...)" can't run when the file is opened.
    /// </summary>
    public static string Text(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
            value = "'" + value;
        return Field(value);
    }

    private static string Num(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";
    private static string Num(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string? Join(string[]? values)
        => values is { Length: > 0 } ? string.Join("; ", values.Where(v => !string.IsNullOrWhiteSpace(v))) : null;

    /// <summary>Quotes a field when it holds a comma, quote, line break or edge space (RFC 4180).</summary>
    private static string Field(string value)
    {
        var needsQuotes = value.IndexOfAny([',', '"', '\r', '\n']) >= 0
                       || (value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1])));
        return needsQuotes ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    private static void AppendRow(StringBuilder sb, IEnumerable<string> cells)
    {
        sb.AppendJoin(',', cells);
        sb.Append("\r\n");
    }
}
