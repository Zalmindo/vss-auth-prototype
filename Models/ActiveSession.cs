namespace VSSAuthPrototype.Models
{
    /// <summary>
    /// The one Clerk session currently allowed to use an account.
    /// One row per Clerk user; a sign-in on a new device replaces the row.
    /// </summary>
    public class ActiveSession
    {
        // Clerk user id (the token's "sub" claim), e.g. "user_2abc..."
        public required string ClerkUserId { get; set; }

        // Clerk session id (the token's "sid" claim), e.g. "sess_2xyz..."
        public required string SessionId { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }
    }
}
