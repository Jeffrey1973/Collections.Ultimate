-- ============================================================================
-- 0031: Plans for households (subscriptions)
-- Each household is on a plan:
--   PlanName        'Free' (up to the free book limit) or 'Family' (no limit)
--   PlanSource      where a Family plan came from: 'Complimentary', later 'AppStore'
--   PlanExpiresUtc  when a paid plan ends; NULL means it doesn't end
-- Households that exist when this first runs get a complimentary Family plan,
-- so the libraries already in use keep working without a limit. Households made
-- after this start on Free.
-- Idempotent: safe to run more than once (the grant only happens the first time).
-- ============================================================================

IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.Household') AND name = 'PlanName'
)
BEGIN
    ALTER TABLE dbo.Household ADD
        PlanName       NVARCHAR(20)   NOT NULL CONSTRAINT DF_Household_PlanName DEFAULT (N'Free'),
        PlanSource     NVARCHAR(40)   NULL,
        PlanExpiresUtc DATETIMEOFFSET NULL;

    -- Dynamic SQL, because the new columns can't be named in the batch that adds them.
    EXEC (N'UPDATE dbo.Household SET PlanName = N''Family'', PlanSource = N''Complimentary'';');
END
GO
