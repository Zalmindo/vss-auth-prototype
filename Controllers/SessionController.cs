using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VSSAuthPrototype.Middleware;
using VSSAuthPrototype.Services;

namespace VSSAuthPrototype.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SessionController : ControllerBase
    {
        public const string StatusRateLimitPolicy = "session-status";

        private static readonly Regex ClerkSessionIdPattern = new("^sess_[A-Za-z0-9]{10,64}$");

        private readonly ISingleSessionService _sessions;

        public SessionController(ISingleSessionService sessions)
        {
            _sessions = sessions;
        }

        /// <summary>
        /// Called by the frontend right after sign-in so this device takes over the account
        /// immediately. The work is done by SingleSessionMiddleware: if the request gets here,
        /// this session is the active one.
        /// </summary>
        [HttpPost("claim")]
        [RequireAuth]
        public IActionResult Claim() => Ok(new { active = true });

        /// <summary>
        /// Called by a page that finds itself signed out, with the session it used to have,
        /// so it can tell the user whether another device signed in. No auth: the session is
        /// already gone. Only returns a yes/no, and is rate limited because it calls Clerk.
        /// </summary>
        [HttpGet("status/{sessionId}")]
        [EnableRateLimiting(StatusRateLimitPolicy)]
        public async Task<IActionResult> Status(string sessionId, CancellationToken ct)
        {
            if (!ClerkSessionIdPattern.IsMatch(sessionId))
                return BadRequest(new { error = "Invalid session id" });

            var replaced = await _sessions.WasSessionReplacedAsync(sessionId, ct);
            return Ok(new
            {
                replaced,
                code = replaced ? SingleSessionMiddleware.ReplacedCode : null
            });
        }
    }
}
