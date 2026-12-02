using VSSAuthPrototype.Services;

namespace VSSAuthPrototype.Middleware
{
    /// <summary>
    /// Rejects requests from a Clerk session that was replaced by a sign-in on another device.
    /// Only applies to Clerk tokens (they carry a "sid" claim); local test tokens are skipped.
    /// </summary>
    public class SingleSessionMiddleware
    {
        public const string ReplacedCode = "session_replaced";

        private readonly RequestDelegate _next;

        public SingleSessionMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context, ISingleSessionService sessions)
        {
            var user = context.User;
            var userId = user.FindFirst("sub")?.Value;
            var sessionId = user.FindFirst("sid")?.Value;

            if (user.Identity?.IsAuthenticated == true
                && !string.IsNullOrEmpty(userId)
                && !string.IsNullOrEmpty(sessionId)
                && !await sessions.IsSessionAllowedAsync(userId, sessionId, context.RequestAborted))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "You were signed out because your account was signed in on another device.",
                    code = ReplacedCode
                });
                return;
            }

            await _next(context);
        }
    }
}
