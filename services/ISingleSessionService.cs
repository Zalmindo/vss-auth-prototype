namespace VSSAuthPrototype.Services
{
    public interface ISingleSessionService
    {
        /// <summary>
        /// Enforces one signed-in device per account ("newest device wins").
        /// Returns false if this session has been replaced by a sign-in on another device.
        /// </summary>
        Task<bool> IsSessionAllowedAsync(string clerkUserId, string sessionId, CancellationToken ct = default);

        /// <summary>
        /// True if Clerk revoked this session (what happens when another device takes over),
        /// false if it ended normally or is unknown. Lets a signed-out page explain why.
        /// </summary>
        Task<bool> WasSessionReplacedAsync(string sessionId, CancellationToken ct = default);
    }
}
