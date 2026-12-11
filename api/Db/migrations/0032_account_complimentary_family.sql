-- ============================================================================
-- 0032: Complimentary Family plan for accounts that were here before plans
-- 0031 gave every household that existed then a complimentary Family plan. This
-- extends that to the people: every account that exists when this first runs is
-- marked, and any household a marked account creates later also starts on a
-- complimentary Family plan (no limit, no end date).
--   ComplimentaryFamily  1 = this account's new households start on Family
-- The first run also moves to Family any Free household owned by a marked
-- account (households made between 0031 and this update).
-- Idempotent: safe to run more than once (accounts are only marked the first time).
-- ============================================================================

IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.Account') AND name = 'ComplimentaryFamily'
)
BEGIN
    ALTER TABLE dbo.Account ADD
        ComplimentaryFamily BIT NOT NULL CONSTRAINT DF_Account_ComplimentaryFamily DEFAULT (0);

    -- Dynamic SQL, because the new column can't be named in the batch that adds it.
    EXEC (N'
        UPDATE dbo.Account SET ComplimentaryFamily = 1;

        UPDATE h
        SET PlanName = N''Family'', PlanSource = N''Complimentary'', PlanExpiresUtc = NULL
        FROM dbo.Household h
        WHERE h.PlanName = N''Free''
          AND EXISTS (
              SELECT 1 FROM dbo.AccountHousehold ah
              JOIN dbo.Account a ON a.Id = ah.AccountId
              WHERE ah.HouseholdId = h.Id AND ah.Role = N''Owner'' AND a.ComplimentaryFamily = 1);
    ');
END
GO
