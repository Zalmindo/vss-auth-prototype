using System.Security.Claims;
using VSSAuthPrototype.Models;

namespace VSSAuthPrototype.Services
{
    public record BillingResult(bool Ok, string? Error = null, string? Code = null, object? Data = null);

    public class StreamAccessContext
    {
        public bool IsAdmin { get; init; }
        public bool HasActiveSubscription { get; init; }
        public HashSet<Guid> PurchasedStreamIds { get; init; } = new();
    }

    public interface IBillingService
    {
        Task<StreamAccessContext> LoadAccessAsync(ClaimsPrincipal user);
        bool CanWatch(StreamAccessContext access, VssStream stream);
        Task<BillingResult> CreateCheckoutAsync(ClaimsPrincipal user, string? plan, string? streamSlug, string frontendBase);
        Task<BillingResult> CreatePortalAsync(ClaimsPrincipal user, string frontendBase);
        Task<BillingResult> ConfirmCheckoutAsync(ClaimsPrincipal user, string sessionId);
        Task<BillingResult> GetSummaryAsync(ClaimsPrincipal user);
        Task<BillingResult> HandleWebhookAsync(string json, string? signature);
    }
}
