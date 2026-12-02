using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VSSAuthPrototype.Data;
using VSSAuthPrototype.Models;

namespace VSSAuthPrototype.Services
{
    /// <summary>
    /// Single-device sign-in. The active_sessions table holds the one Clerk session
    /// allowed per user. When a request arrives from a different session:
    ///   - if Clerk says that session is still active, it is a newer sign-in: it takes
    ///     over the account and the previous session is revoked in Clerk;
    ///   - otherwise it is the old device (already revoked), and it is rejected.
    /// Clerk is only called when the session id changes, not on every request.
    /// </summary>
    public class SingleSessionService : ISingleSessionService
    {
        public const string ClerkBackendClient = "ClerkBackend";

        private readonly ApplicationDbContext _db;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<SingleSessionService> _logger;

        public SingleSessionService(ApplicationDbContext db, IHttpClientFactory httpClientFactory, ILogger<SingleSessionService> logger)
        {
            _db = db;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        public async Task<bool> IsSessionAllowedAsync(string clerkUserId, string sessionId, CancellationToken ct = default)
        {
            var current = await _db.ActiveSessions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.ClerkUserId == clerkUserId, ct);

            if (current?.SessionId == sessionId)
                return true;

            if (current == null)
            {
                // First time we've seen this user: this session becomes the active one.
                await SaveActiveSessionAsync(clerkUserId, sessionId, ct);
                return true;
            }

            // Different session than the stored one. Ask Clerk whether it is still alive.
            var status = await GetClerkSessionStatusAsync(sessionId, ct);

            if (status == null)
            {
                // Could not reach Clerk; don't lock people out because of an outage.
                _logger.LogWarning("Could not check Clerk session {SessionId}; allowing request without changing the active session", sessionId);
                return true;
            }

            if (status != "active")
            {
                // The old device: its session was revoked when the new device took over.
                return false;
            }

            // A newer sign-in on another device: it wins, the previous session is signed out.
            await SaveActiveSessionAsync(clerkUserId, sessionId, ct);
            await RevokeClerkSessionAsync(current.SessionId, ct);
            _logger.LogInformation("User {UserId} signed in on a new device; revoked previous session {OldSessionId}", clerkUserId, current.SessionId);
            return true;
        }

        public async Task<bool> WasSessionReplacedAsync(string sessionId, CancellationToken ct = default)
        {
            return await GetClerkSessionStatusAsync(sessionId, ct) == "revoked";
        }

        private async Task SaveActiveSessionAsync(string clerkUserId, string sessionId, CancellationToken ct)
        {
            // Upsert in one statement so simultaneous requests from the same device can't collide.
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO active_sessions (""ClerkUserId"", ""SessionId"", ""UpdatedAt"")
                VALUES ({clerkUserId}, {sessionId}, {DateTimeOffset.UtcNow})
                ON CONFLICT (""ClerkUserId"")
                DO UPDATE SET ""SessionId"" = EXCLUDED.""SessionId"", ""UpdatedAt"" = EXCLUDED.""UpdatedAt""", ct);
        }

        // Returns the Clerk session status ("active", "revoked", "ended", ...),
        // "not_found" if Clerk doesn't know the session, or null if Clerk couldn't be reached.
        private async Task<string?> GetClerkSessionStatusAsync(string sessionId, CancellationToken ct)
        {
            try
            {
                var client = _httpClientFactory.CreateClient(ClerkBackendClient);
                var response = await client.GetAsync($"v1/sessions/{Uri.EscapeDataString(sessionId)}", ct);

                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                    return "not_found";

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Clerk session lookup failed: {Status}", response.StatusCode);
                    return null;
                }

                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                return doc.RootElement.TryGetProperty("status", out var s) ? s.GetString() : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "Clerk session lookup failed");
                return null;
            }
        }

        private async Task RevokeClerkSessionAsync(string sessionId, CancellationToken ct)
        {
            try
            {
                var client = _httpClientFactory.CreateClient(ClerkBackendClient);
                var response = await client.PostAsync($"v1/sessions/{Uri.EscapeDataString(sessionId)}/revoke", null, ct);

                // Clerk rejects revoking a session that already ended (e.g. the user signed out); that's fine.
                if (!response.IsSuccessStatusCode)
                    _logger.LogInformation("Clerk did not revoke session {SessionId}: {Status}", sessionId, response.StatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // The old device is still rejected by our API; Clerk just won't sign it out by itself.
                _logger.LogWarning(ex, "Failed to revoke Clerk session {SessionId}", sessionId);
            }
        }
    }
}
