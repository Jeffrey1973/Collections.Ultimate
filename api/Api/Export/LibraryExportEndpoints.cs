using System.Globalization;
using System.Text;
using CollectionsUltimate.Application.Abstractions;
using CollectionsUltimate.Domain;

namespace CollectionsUltimate.Api.Export;

public static class LibraryExportEndpoints
{
    /// <summary>Books fetched per database round trip.</summary>
    public const int PageSize = 2000;

    /// <summary>
    /// GET /api/households/{householdId}/export.csv?libraryId=… — every book in the household
    /// (or one library) as a CSV download. Any household member may export, ReadOnly included:
    /// HouseholdAccessMiddleware checks membership before this runs.
    /// </summary>
    public static IEndpointRouteBuilder MapLibraryExport(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/households/{householdId:guid}/export.csv", async (
            Guid householdId,
            string? libraryId,
            IItemSearchRepository items,
            ILibraryRepository libraries,
            CancellationToken ct) =>
        {
            var household = new HouseholdId(householdId);
            var libraryList = await libraries.ListByHouseholdAsync(household, ct);

            LibraryId? libraryFilter = null;
            if (!string.IsNullOrWhiteSpace(libraryId))
            {
                if (!Guid.TryParse(libraryId, out var libGuid))
                    return Results.BadRequest(new { error = "libraryId is not valid." });
                // Only a library of this household, so the filter can't reach another household's books.
                if (libraryList.All(l => l.Id.Value != libGuid))
                    return Results.NotFound();
                libraryFilter = new LibraryId(libGuid);
            }

            var all = new List<ItemSearchResult>();
            for (var skip = 0; ; skip += PageSize)
            {
                var page = await items.SearchAsync(
                    household, libraryFilter, query: null, tag: null, subject: null, barcode: null,
                    status: null, locationId: null, noLocation: false, verified: null, enriched: null,
                    take: PageSize, skip: skip, ct);
                all.AddRange(page.Items);
                if (page.Items.Count < PageSize) break;
            }

            var names = libraryList.ToDictionary(l => l.Id.Value, l => l.Name);
            var csv = LibraryCsv.Build(LibraryCsv.OneRowPerItem(all), names);

            // UTF-8 with a byte-order mark, so Excel reads accented titles correctly.
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
            var fileName = $"collections-ultimate-{DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.csv";
            return Results.File(bytes, "text/csv; charset=utf-8", fileName);
        }).RequireAuthorization();

        return app;
    }
}
