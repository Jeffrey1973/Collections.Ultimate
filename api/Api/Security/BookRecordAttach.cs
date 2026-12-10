namespace CollectionsUltimate.Api.Security;

public enum BookRecordAttachOutcome
{
    Allowed,
    /// <summary>The book is on other households' shelves and the caller can't change it there.</summary>
    Forbidden,
    /// <summary>The edition doesn't exist or belongs to a different book.</summary>
    EditionNotOfWork,
}

/// <summary>
/// Adding a library item can point at a book record (work and edition) that already exists.
/// Book records belong to the households whose shelves hold them, so linking one onto your own
/// shelf would hand you access to it. This allows the link only when the caller can already
/// change the book in one of those households, or when no household holds it yet (a record
/// that was just created for this item).
/// </summary>
public static class BookRecordAttach
{
    public static async Task<BookRecordAttachOutcome> CheckAsync(
        IHouseholdAccessLookup lookup,
        Guid callerId,
        Guid workId,
        Guid? editionId,
        Guid? editionWorkId,
        CancellationToken ct)
    {
        if (editionId is not null && editionWorkId != workId)
            return BookRecordAttachOutcome.EditionNotOfWork;

        var holders = await lookup.GetWorkHouseholdIdsAsync(workId, ct);
        if (holders.Count == 0)
            return BookRecordAttachOutcome.Allowed;

        foreach (var household in holders)
        {
            var role = await lookup.GetRoleAsync(callerId, household, ct);
            if (HouseholdAccessRules.Allows(role, HouseholdAccessLevel.Write))
                return BookRecordAttachOutcome.Allowed;
        }
        return BookRecordAttachOutcome.Forbidden;
    }
}
