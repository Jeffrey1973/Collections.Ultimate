-- ============================================================================
-- 0030: Invite links for households
-- An owner creates a link with a role; whoever opens it and signs in joins the
-- household. Reuses dbo.AccountInvitation:
--   Token  holds the SHA-256 of the link's secret (the secret itself is never stored)
--   Email  becomes optional (a link is not tied to an address)
--   Role   is new: the role the person gets when they join
-- Idempotent: safe to run more than once.
-- ============================================================================

IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.AccountInvitation') AND name = 'Role'
)
BEGIN
    ALTER TABLE dbo.AccountInvitation ADD Role NVARCHAR(40) NULL;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.AccountInvitation') AND name = 'Email' AND is_nullable = 0
)
BEGIN
    ALTER TABLE dbo.AccountInvitation ALTER COLUMN Email NVARCHAR(640) NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID('dbo.AccountInvitation') AND name = 'IX_AccountInvitation_HouseholdId'
)
BEGIN
    CREATE INDEX IX_AccountInvitation_HouseholdId ON dbo.AccountInvitation (HouseholdId);
END
GO
