using CollectionsUltimate.Domain;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>
/// The library search (used when Meilisearch is down) must still find a book by any of its
/// details: title, author, publisher, ISBN, tag, subject, shelf, series, notes or description.
/// Runs on a real SQL Server only when CU_TEST_SQL is set.
/// </summary>
public class ItemSearchFieldsSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    [SqlFact]
    public async Task Search_finds_a_book_by_each_of_its_details_and_returns_them_all()
    {
        var household = Guid.NewGuid();
        var library = Guid.NewGuid();
        var work = Guid.NewGuid();
        var edition = Guid.NewGuid();
        var item = Guid.NewGuid();
        var otherWork = Guid.NewGuid();
        var otherItem = Guid.NewGuid();
        var person = Guid.NewGuid();
        var tag = Guid.NewGuid();
        var subject = Guid.NewGuid();
        var location = Guid.NewGuid();
        var series = Guid.NewGuid();
        var x = Guid.NewGuid().ToString("N")[..8];
        var isbn = "979" + Random.Shared.NextInt64(1_000_000_000L, 9_999_999_999L);

        await using (var conn = new SqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("""
                insert dbo.Household (Id, Name) values (@household, 'Search home');
                insert dbo.Library (Id, HouseholdId, Name, IsDefault) values (@library, @household, 'Main', 1);
                insert dbo.HouseholdLocation (Id, HouseholdId, Name) values (@location, @household, concat(N'shelf', @x));

                insert dbo.Work (Id, Title, Description) values
                    (@work, concat(N'title', @x), concat(N'A story about desc', @x)),
                    (@otherWork, N'Unrelated book', N'Nothing to see');
                insert dbo.Edition (Id, WorkId, Publisher) values (@edition, @work, concat(N'pub', @x));
                insert dbo.EditionIdentifier (EditionId, IdentifierTypeId, Value, NormalizedValue, IsPrimary)
                    values (@edition, 2, @isbn, @isbn, 1);

                insert dbo.Person (Id, DisplayName) values (@person, concat(N'author', @x));
                insert dbo.WorkContributor (WorkId, PersonId, RoleId, Ordinal) values (@work, @person, 1, 0);

                insert dbo.Tag (Id, HouseholdId, Name, NormalizedName)
                    values (@tag, @household, concat(N'tag', @x), upper(concat(N'tag', @x)));
                insert dbo.WorkTag (WorkId, TagId) values (@work, @tag);
                insert dbo.SubjectHeading (Id, SchemeId, Text, NormalizedText)
                    values (@subject, 1, concat(N'subject', @x), upper(concat(N'subject', @x)));
                insert dbo.WorkSubject (WorkId, SubjectHeadingId) values (@work, @subject);
                insert dbo.Series (Id, Name, NormalizedName)
                    values (@series, concat(N'series', @x), upper(concat(N'series', @x)));
                insert dbo.WorkSeries (WorkId, SeriesId, VolumeNumber) values (@work, @series, '3');

                insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, EditionId, Title, Notes, LocationId, Status)
                    values (@item, @household, @library, @work, @edition, concat(N'title', @x), concat(N'note', @x), @location, N'Owned');
                insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, Title, Status)
                    values (@otherItem, @household, @library, @otherWork, N'Unrelated book', N'Owned');
                """, new { household, library, work, edition, item, otherWork, otherItem, person, tag, subject, location, series, x, isbn });
        }

        var repo = new ItemSearchRepository(new SqlConnectionFactory(fixture.ConnectionString));
        Task<SearchPagedResult> Search(string q) =>
            repo.SearchAsync(new HouseholdId(household), null, q, null, null, null, null, null, false, null, null,
                100, 0, CancellationToken.None);

        foreach (var word in new[] { "title", "author", "pub", "tag", "subject", "shelf", "series", "note", "desc" })
        {
            var found = await Search(word + x);
            Assert.True(found.TotalCount == 1, $"Searching by {word} found {found.TotalCount} books.");
            Assert.Equal(item, Assert.Single(found.Items).ItemId);
        }

        var byIsbn = await Search(isbn);
        Assert.Equal(item, Assert.Single(byIsbn.Items).ItemId);

        // Two words must both match, each in any field.
        var both = await Search($"author{x} pub{x}");
        var book = Assert.Single(both.Items);
        Assert.Equal(item, book.ItemId);
        Assert.Equal(0, (await Search($"author{x} missing{x}")).TotalCount);

        // The page carries the book's full details.
        Assert.Equal($"author{x}", book.Authors);
        Assert.Equal($"pub{x}", book.Publisher);
        Assert.Equal($"shelf{x}", book.LocationName);
        Assert.Equal($"series{x}", book.SeriesName);
        Assert.Equal("3", book.VolumeNumber);
        Assert.Equal(new[] { $"tag{x}" }, book.Tags);
        Assert.Equal(new[] { $"subject{x}" }, book.Subjects);
        Assert.Contains(isbn, book.Identifiers);

        // With no words, both books come back.
        Assert.Equal(2, (await Search("")).TotalCount);
    }
}
