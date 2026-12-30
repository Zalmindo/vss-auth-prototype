using Microsoft.AspNetCore.Mvc;
using VSSAuthPrototype.Middleware;
using VSSAuthPrototype.Services;

namespace VSSAuthPrototype.Controllers
{
    [ApiController]
    [Route("api/stripe")]
    public class StripeWebhookController : ControllerBase
    {
        private readonly IBillingService _billing;
        private readonly IConfiguration _configuration;

        public StripeWebhookController(IBillingService billing, IConfiguration configuration)
        {
            _billing = billing;
            _configuration = configuration;
        }

        public record CheckoutRequest(string? Plan, string? StreamSlug);
        public record ConfirmRequest(string? SessionId);

        [RequireAuth]
        [HttpGet("me")]
        public async Task<IActionResult> Me()
        {
            var result = await _billing.GetSummaryAsync(User);
            return FromResult(result);
        }

        [RequireAuth]
        [HttpPost("create-checkout-session")]
        public async Task<IActionResult> CreateCheckout([FromBody] CheckoutRequest request)
        {
            var result = await _billing.CreateCheckoutAsync(User, request.Plan, request.StreamSlug, FrontendBase());
            return FromResult(result);
        }

        [RequireAuth]
        [HttpPost("create-portal-session")]
        public async Task<IActionResult> CreatePortalSession()
        {
            var result = await _billing.CreatePortalAsync(User, FrontendBase());
            return FromResult(result);
        }

        [RequireAuth]
        [HttpPost("confirm")]
        public async Task<IActionResult> Confirm([FromBody] ConfirmRequest request)
        {
            var result = await _billing.ConfirmCheckoutAsync(User, request.SessionId ?? "");
            return FromResult(result);
        }

        [HttpPost("webhook")]
        public async Task<IActionResult> HandleWebhook()
        {
            var json = await new StreamReader(HttpContext.Request.Body).ReadToEndAsync();
            var result = await _billing.HandleWebhookAsync(json, Request.Headers["Stripe-Signature"]);
            if (!result.Ok) return BadRequest(new { error = result.Error });
            return Ok();
        }

        private IActionResult FromResult(BillingResult result)
        {
            if (!result.Ok)
                return BadRequest(new { error = result.Error, code = result.Code });
            return Ok(result.Data);
        }

        private string FrontendBase()
        {
            var allowed = (_configuration["Stripe:AllowedFrontendOrigins"]
                    ?? "http://localhost:3000,https://varsity-sports-show.vercel.app,https://varsity-sports-show-8f26.vercel.app")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var origin = Request.Headers.Origin.FirstOrDefault();
            if (!string.IsNullOrEmpty(origin) && allowed.Contains(origin, StringComparer.OrdinalIgnoreCase))
                return origin.TrimEnd('/');

            var configured = _configuration["Stripe:FrontendBaseUrl"];
            if (!string.IsNullOrWhiteSpace(configured))
                return configured.TrimEnd('/');

            return "http://localhost:3000";
        }
    }
}
