using CollectionsUltimate.Api.Export;
using CollectionsUltimate.Domain;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class LibraryCsvTests
{
    internal static ItemSearchResult Book(
        string title = "Meditations",
        string? authors = "Marcus Aurelius",
        string? identifiers = null,
        string? notes = null,
        Guid? libraryId = null,
        string[]? tags = null,
        decimal? price = null,
        DateOnly? acquiredOn = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0,
        title, null, null, null, libraryId, "Living room", "Owned", "Good",
        acquiredOn, price, "Read", "2026-03-01", "2026-02-01", 4.5m, null,
        new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero),
        title, authors, tags, ["Philosophy"],
        "A book.", null, "en", null,
        "Penguin", 2006, 254, null, null, "Paperback", "Paperback", null, null, null, null,
        null, notes, identifiers, null, null);

    private static string[] Lines(string csv) => csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void First_row_is_the_header()
    {
        var csv = LibraryCsv.Build([], new Dictionary<Guid, string>());
        Assert.Equal(string.Join(",", LibraryCsv.Headers), Lines(csv).Single());
    }

    [Fact]
    public void Each_row_has_one_cell_per_header()
    {
        var csv = LibraryCsv.Build([Book(), Book(title: "Second")], new Dictionary<Guid, string>());
        var lines = Lines(csv);
        Assert.Equal(3, lines.Length);
        Assert.All(lines.Skip(1), l => Assert.Equal(LibraryCsv.Headers.Length, l.Split(',').Length));
    }

    [Fact]
    public void Commas_quotes_and_line_breaks_are_quoted()
    {
        var csv = LibraryCsv.Build(
            [Book(title: "War, \"Peace\"", notes: "line one\nline two")],
            new Dictionary<Guid, string>());
        Assert.Contains("\"War, \"\"Peace\"\"\"", csv);
        Assert.Contains("\"line one\nline two\"", csv);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"x\")")]
    [InlineData("+1")]
    [InlineData("-2")]
    [InlineData("@SUM(A1)")]
    public void Text_that_looks_like_a_formula_is_neutralised(string value)
    {
        Assert.StartsWith("'", LibraryCsv.Text(value).TrimStart('"'));
    }

    [Fact]
    public void Isbns_get_their_own_columns_and_others_are_named()
    {
        var (isbn13, isbn10, others) = LibraryCsv.ParseIdentifiers("2:9780140449334||1:0140449337||4:12345||2:9780140449334");
        Assert.Equal("9780140449334", isbn13);
        Assert.Equal("0140449337", isbn10);
        Assert.Equal("OCLC: 12345", others);
    }

    [Fact]
    public void Missing_identifiers_give_empty_cells()
    {
        foreach (var input in new[] { null, "bad||:x||2:" })
        {
            var (isbn13, isbn10, others) = LibraryCsv.ParseIdentifiers(input);
            Assert.Null(isbn13);
            Assert.Null(isbn10);
            Assert.Null(others);
        }
    }

    [Fact]
    public void Library_name_tags_price_and_dates_are_written()
    {
        var lib = Guid.NewGuid();
        var csv = LibraryCsv.Build(
            [Book(libraryId: lib, tags: ["Classics", "Stoic"], price: 12.5m, acquiredOn: new DateOnly(2025, 12, 24))],
            new Dictionary<Guid, string> { [lib] = "Dad's books" });
        var row = Lines(csv)[1];
        Assert.Contains("Dad's books", row);
        Assert.Contains("Classics; Stoic", row);
        Assert.Contains(",12.5,", row);
        Assert.Contains("2025-12-24", row);
        Assert.EndsWith(",2026-01-15", row);
    }
}
