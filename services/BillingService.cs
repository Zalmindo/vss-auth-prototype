using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Stripe.Checkout;
using VSSAuthPrototype.Data;
using VSSAuthPrototype.Models;

namespace VSSAuthPrototype.Services
{
    public class BillingService : IBillingService
    {
        private const long MonthlyCents = 1399;
        private const long YearlyCents = 9999;
        private const decimal DefaultPpvUsd = 5.99m;

        private readonly ApplicationDbContext _db;
        private readonly IConfiguration _configuration;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<BillingService> _logger;

        public BillingService(
            ApplicationDbContext db,
            IConfiguration configuration,
            IHttpClientFactory httpClientFactory,
            ILogger<BillingService> logger)
        {
            _db = db;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        public async Task<StreamAccessContext> LoadAccessAsync(ClaimsPrincipal user)
        {
            var isAdmin = string.Equals(Claim(user, "role"), "admin", StringComparison.OrdinalIgnoreCase);
            var clerkUserId = ClerkUserId(user);
            var premium = false;
            var purchased = new HashSet<Guid>();

            if (!string.IsNullOrEmpty(clerkUserId))
            {
                var entitlement = await _db.ViewerEntitlements
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => e.ClerkUserId == clerkUserId);

                premium = entitlement != null
                    ? IsActive(entitlement)
                    : await ClerkPlanIsPremium(clerkUserId);

                var ids = await _db.StreamPurchases
                    .AsNoTracking()
                    .Where(p => p.ClerkUserId == clerkUserId && !p.Refunded)
                    .Select(p => p.StreamId)
                    .ToListAsync();
                purchased = ids.ToHashSet();
            }

            return new StreamAccessContext
            {
                IsAdmin = isAdmin,
                HasActiveSubscription = premium,
                PurchasedStreamIds = purchased
            };
        }

        public bool CanWatch(StreamAccessContext access, VssStream stream)
        {
            if (access.IsAdmin) return true;

            return AccessKind(stream) switch
            {
                "free" => true,
                "subscriber" => access.HasActiveSubscription,
                "ppv" => access.HasActiveSubscription || access.PurchasedStreamIds.Contains(stream.Id),
                _ => false
            };
        }

        public async Task<BillingResult> CreateCheckoutAsync(ClaimsPrincipal user, string? plan, string? streamSlug, string frontendBase)
        {
            var ready = EnsureStripeReady();
            if (ready != null) return ready;

            var clerkUserId = ClerkUserId(user);
            if (string.IsNullOrEmpty(clerkUserId))
                return new BillingResult(false, "Sign in before paying.", "auth");

            var email = await ResolveEmail(user, clerkUserId);
            var wantsPpv = !string.IsNullOrWhiteSpace(streamSlug);
            var wantsPlan = !string.IsNullOrWhiteSpace(plan);

            if (wantsPpv == wantsPlan)
                return new BillingResult(false, "Choose a subscription or a single stream.");

            if (wantsPlan)
            {
                var interval = plan!.Trim().ToLowerInvariant();
                if (interval != "monthly" && interval != "yearly")
                    return new BillingResult(false, "Plan must be monthly or yearly.");

                var entitlement = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.ClerkUserId == clerkUserId);
                if (entitlement != null && IsActive(entitlement))
                    return new BillingResult(false, "You already have an active subscription.", "already_subscribed");
                if (entitlement != null && entitlement.Status == "past_due" && !string.IsNullOrEmpty(entitlement.StripeCustomerId))
                    return new BillingResult(false, "Your last payment failed. Update your card in the billing portal.", "use_portal");

                var prices = await EnsureSubscriptionPricesAsync(AccountMarker(SecretKey())!);
                var priceId = interval == "yearly" ? prices.Yearly : prices.Monthly;
                var customerId = await EnsureCustomerAsync(clerkUserId, email, entitlement);

                var session = await new SessionService().CreateAsync(new SessionCreateOptions
                {
                    Mode = "subscription",
                    Customer = customerId,
                    ClientReferenceId = clerkUserId,
                    SuccessUrl = $"{frontendBase}/billing/success?session_id={{CHECKOUT_SESSION_ID}}",
                    CancelUrl = $"{frontendBase}/billing/cancel",
                    LineItems = new List<SessionLineItemOptions>
                    {
                        new() { Price = priceId, Quantity = 1 }
                    },
                    Metadata = new Dictionary<string, string>
                    {
                        ["type"] = "subscription",
                        ["interval"] = interval == "yearly" ? "year" : "month",
                        ["clerk_user_id"] = clerkUserId
                    },
                    SubscriptionData = new SessionSubscriptionDataOptions
                    {
                        Metadata = new Dictionary<string, string>
                        {
                            ["interval"] = interval == "yearly" ? "year" : "month",
                            ["clerk_user_id"] = clerkUserId
                        }
                    }
                });

                return new BillingResult(true, Data: new { url = session.Url });
            }

            var stream = await _db.Streams.FirstOrDefaultAsync(s => s.Slug == streamSlug && !s.IsDeleted);
            if (stream == null)
                return new BillingResult(false, "Stream not found.");
            if (AccessKind(stream) != "ppv")
                return new BillingResult(false, "This stream is not a pay-per-view purchase.", "not_ppv");

            var access = await LoadAccessAsync(user);
            if (CanWatch(access, stream))
                return new BillingResult(false, "You already have access to this stream.", "already_owned");

            var amount = stream.PriceUSD is > 0 ? stream.PriceUSD.Value : DefaultPpvUsd;
            var cents = (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
            var existing = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.ClerkUserId == clerkUserId);
            var ppvCustomer = await EnsureCustomerAsync(clerkUserId, email, existing);

            var ppvSession = await new SessionService().CreateAsync(new SessionCreateOptions
            {
                Mode = "payment",
                Customer = ppvCustomer,
                ClientReferenceId = clerkUserId,
                SuccessUrl = $"{frontendBase}/billing/success?session_id={{CHECKOUT_SESSION_ID}}&slug={Uri.EscapeDataString(stream.Slug)}",
                CancelUrl = $"{frontendBase}/live/{Uri.EscapeDataString(stream.Slug)}",
                LineItems = new List<SessionLineItemOptions>
                {
                    new()
                    {
                        Quantity = 1,
                        PriceData = new SessionLineItemPriceDataOptions
                        {
                            Currency = "usd",
                            UnitAmount = cents,
                            ProductData = new SessionLineItemPriceDataProductDataOptions
                            {
                                Name = $"{stream.Title} — stream access"
                            }
                        }
                    }
                },
                Metadata = new Dictionary<string, string>
                {
                    ["type"] = "ppv",
                    ["clerk_user_id"] = clerkUserId,
                    ["stream_id"] = stream.Id.ToString(),
                    ["stream_slug"] = stream.Slug
                },
                PaymentIntentData = new SessionPaymentIntentDataOptions
                {
                    Metadata = new Dictionary<string, string>
                    {
                        ["type"] = "ppv",
                        ["clerk_user_id"] = clerkUserId,
                        ["stream_id"] = stream.Id.ToString(),
                        ["stream_slug"] = stream.Slug
                    }
                }
            });

            return new BillingResult(true, Data: new { url = ppvSession.Url });
        }

        public async Task<BillingResult> CreatePortalAsync(ClaimsPrincipal user, string frontendBase)
        {
            var ready = EnsureStripeReady();
            if (ready != null) return ready;

            var clerkUserId = ClerkUserId(user);
            if (string.IsNullOrEmpty(clerkUserId))
                return new BillingResult(false, "Sign in before managing a subscription.", "auth");

            var entitlement = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.ClerkUserId == clerkUserId);
            if (entitlement == null || string.IsNullOrEmpty(entitlement.StripeCustomerId))
                return new BillingResult(false, "No Stripe customer found for this account. Subscribe first.", "no_customer");

            var portal = await new Stripe.BillingPortal.SessionService().CreateAsync(new Stripe.BillingPortal.SessionCreateOptions
            {
                Customer = entitlement.StripeCustomerId,
                ReturnUrl = $"{frontendBase}/billing"
            });

            return new BillingResult(true, Data: new { url = portal.Url });
        }

        public async Task<BillingResult> ConfirmCheckoutAsync(ClaimsPrincipal user, string sessionId)
        {
            var ready = EnsureStripeReady();
            if (ready != null) return ready;

            var clerkUserId = ClerkUserId(user);
            if (string.IsNullOrEmpty(clerkUserId))
                return new BillingResult(false, "Sign in to confirm this payment.", "auth");
            if (string.IsNullOrWhiteSpace(sessionId) || !sessionId.StartsWith("cs_", StringComparison.Ordinal))
                return new BillingResult(false, "Invalid checkout session.");

            var session = await new SessionService().GetAsync(sessionId);
            var sessionUser = Meta(session.Metadata, "clerk_user_id");
            if (string.IsNullOrEmpty(sessionUser))
                sessionUser = LooksLikeClerkId(session.ClientReferenceId) ? session.ClientReferenceId : null;
            if (!string.Equals(sessionUser, clerkUserId, StringComparison.Ordinal))
                return new BillingResult(false, "This checkout belongs to a different account.");

            await FulfillSessionAsync(session);
            return await GetSummaryAsync(user);
        }

        public async Task<BillingResult> GetSummaryAsync(ClaimsPrincipal user)
        {
            var clerkUserId = ClerkUserId(user);
            if (string.IsNullOrEmpty(clerkUserId))
                return new BillingResult(false, "Sign in to see billing.", "auth");

            var entitlement = await _db.ViewerEntitlements.AsNoTracking()
                .FirstOrDefaultAsync(e => e.ClerkUserId == clerkUserId);
            var clerkPremium = entitlement == null && await ClerkPlanIsPremium(clerkUserId);
            var slugs = await _db.StreamPurchases.AsNoTracking()
                .Where(p => p.ClerkUserId == clerkUserId && !p.Refunded)
                .Select(p => p.StreamSlug)
                .ToListAsync();

            var plan = entitlement?.Plan ?? (clerkPremium ? "premium" : "basic");
            var status = entitlement?.Status ?? (clerkPremium ? "active" : "none");

            return new BillingResult(true, Data: new
            {
                plan,
                status,
                interval = entitlement?.BillingInterval,
                currentPeriodEnd = entitlement?.CurrentPeriodEnd,
                active = entitlement != null ? IsActive(entitlement) : clerkPremium,
                canManagePortal = !string.IsNullOrEmpty(entitlement?.StripeCustomerId),
                purchasedSlugs = slugs
            });
        }

        public async Task<BillingResult> HandleWebhookAsync(string json, string? signature)
        {
            var secret = WebhookSecret();
            if (secret == null)
                return new BillingResult(false, "Stripe webhook secret is not configured.");

            Event stripeEvent;
            try
            {
                stripeEvent = EventUtility.ConstructEvent(json, signature, secret, throwOnApiVersionMismatch: false);
            }
            catch (StripeException ex)
            {
                _logger.LogWarning(ex, "Stripe webhook signature verification failed");
                return new BillingResult(false, "Invalid signature");
            }

            if (await _db.ProcessedStripeEvents.AnyAsync(e => e.EventId == stripeEvent.Id))
                return new BillingResult(true);

            if (SecretKey() == null)
                return new BillingResult(false, "Stripe secret key is not configured.");
            UseApiKey();

            try
            {
                using var doc = JsonDocument.Parse(json);
                var obj = doc.RootElement.GetProperty("data").GetProperty("object");

                switch (stripeEvent.Type)
                {
                    case "checkout.session.completed":
                    case "checkout.session.async_payment_succeeded":
                        var sessionId = JsonString(obj, "id");
                        if (!string.IsNullOrEmpty(sessionId))
                        {
                            var session = await new SessionService().GetAsync(sessionId);
                            await FulfillSessionAsync(session);
                        }
                        break;
                    case "customer.subscription.updated":
                    case "customer.subscription.deleted":
                        var subscriptionId = JsonString(obj, "id");
                        if (!string.IsNullOrEmpty(subscriptionId))
                            await SyncSubscriptionAsync(subscriptionId, stripeEvent.Type == "customer.subscription.deleted");
                        break;
                    case "invoice.payment_failed":
                        await MarkInvoiceSubscriptionAsync(obj, failed: true);
                        break;
                    case "invoice.paid":
                        await MarkInvoiceSubscriptionAsync(obj, failed: false);
                        break;
                    case "charge.refunded":
                        await RefundPurchaseAsync(JsonString(obj, "payment_intent"));
                        break;
                }

                _db.ProcessedStripeEvents.Add(new ProcessedStripeEvent
                {
                    EventId = stripeEvent.Id,
                    EventType = stripeEvent.Type
                });
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogWarning(ex, "Stripe event {EventId} was already processed", stripeEvent.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to handle Stripe event {EventType}", stripeEvent.Type);
                return new BillingResult(false, "Webhook handler failed");
            }

            return new BillingResult(true);
        }

        private async Task FulfillSessionAsync(Session session)
        {
            if (session.PaymentStatus != "paid" && session.PaymentStatus != "no_payment_required")
            {
                _logger.LogInformation("Checkout {SessionId} is not paid yet ({Status})", session.Id, session.PaymentStatus);
                return;
            }

            var clerkUserId = Meta(session.Metadata, "clerk_user_id");
            if (!LooksLikeClerkId(clerkUserId))
                clerkUserId = LooksLikeClerkId(session.ClientReferenceId) ? session.ClientReferenceId : null;
            if (!LooksLikeClerkId(clerkUserId))
            {
                var email = session.CustomerEmail ?? session.CustomerDetails?.Email;
                clerkUserId = await FindClerkUserByEmail(email);
            }
            if (!LooksLikeClerkId(clerkUserId))
            {
                _logger.LogWarning("Checkout {SessionId} has no Clerk user", session.Id);
                return;
            }

            var resolvedUserId = clerkUserId!;

            if (session.Mode == "subscription")
            {
                var subscriptionId = SessionSubscriptionId(session);
                if (!string.IsNullOrEmpty(subscriptionId))
                    await SyncSubscriptionAsync(subscriptionId, deleted: false, resolvedUserId, session.CustomerDetails?.Email ?? session.CustomerEmail);
                else
                {
                    await UpsertEntitlementAsync(new EntitlementUpdate(
                        resolvedUserId,
                        session.CustomerDetails?.Email ?? session.CustomerEmail,
                        "premium",
                        "active",
                        Meta(session.Metadata, "interval"),
                        SessionCustomerId(session),
                        null,
                        null,
                        null));
                }
                return;
            }

            if (session.Mode == "payment")
                await GrantPurchaseAsync(session, resolvedUserId);
        }

        private async Task GrantPurchaseAsync(Session session, string clerkUserId)
        {
            var slug = Meta(session.Metadata, "stream_slug");
            var streamIdRaw = Meta(session.Metadata, "stream_id");
            VssStream? stream = null;
            if (Guid.TryParse(streamIdRaw, out var streamId))
                stream = await _db.Streams.FirstOrDefaultAsync(s => s.Id == streamId);
            if (stream == null && !string.IsNullOrEmpty(slug))
                stream = await _db.Streams.FirstOrDefaultAsync(s => s.Slug == slug);
            if (stream == null)
            {
                _logger.LogWarning("Paid checkout {SessionId} did not match a stream", session.Id);
                return;
            }

            var paymentIntentId = SessionPaymentIntentId(session);
            var amount = session.AmountTotal.HasValue ? session.AmountTotal.Value / 100m : (stream.PriceUSD ?? DefaultPpvUsd);
            var purchase = await _db.StreamPurchases
                .FirstOrDefaultAsync(p => p.ClerkUserId == clerkUserId && p.StreamId == stream.Id);

            if (purchase == null)
            {
                purchase = new StreamPurchase
                {
                    ClerkUserId = clerkUserId,
                    StreamId = stream.Id,
                    StreamSlug = stream.Slug,
                    StripeCheckoutSessionId = session.Id
                };
                _db.StreamPurchases.Add(purchase);
            }

            purchase.StreamSlug = stream.Slug;
            purchase.StripeCheckoutSessionId = session.Id;
            purchase.StripePaymentIntentId = paymentIntentId ?? purchase.StripePaymentIntentId;
            purchase.AmountUsd = amount;
            purchase.Refunded = false;
            purchase.PurchasedAt = DateTime.UtcNow;

            var entitlement = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.ClerkUserId == clerkUserId);
            var customerId = SessionCustomerId(session);
            if (entitlement == null && !string.IsNullOrEmpty(customerId))
            {
                _db.ViewerEntitlements.Add(new ViewerEntitlement
                {
                    ClerkUserId = clerkUserId,
                    Email = session.CustomerDetails?.Email ?? session.CustomerEmail,
                    Plan = "basic",
                    Status = "none",
                    StripeCustomerId = customerId
                });
            }
            else if (entitlement != null && string.IsNullOrEmpty(entitlement.StripeCustomerId) && !string.IsNullOrEmpty(customerId))
            {
                entitlement.StripeCustomerId = customerId;
                entitlement.UpdatedAt = DateTime.UtcNow;
            }

            await _db.SaveChangesAsync();
        }

        private async Task SyncSubscriptionAsync(string subscriptionId, bool deleted, string? clerkOverride = null, string? emailOverride = null)
        {
            UseApiKey();
            var subscription = await new SubscriptionService().GetAsync(subscriptionId, new SubscriptionGetOptions
            {
                Expand = new List<string> { "items.data.price" }
            });

            var clerkUserId = LooksLikeClerkId(clerkOverride) ? clerkOverride : Meta(subscription.Metadata, "clerk_user_id");
            var customerId = subscription.CustomerId;
            var existing = await FindEntitlementAsync(clerkUserId, customerId, subscription.Id);

            if (!LooksLikeClerkId(clerkUserId))
                clerkUserId = existing?.ClerkUserId;

            string? email = emailOverride ?? existing?.Email;
            if (!LooksLikeClerkId(clerkUserId) && !string.IsNullOrEmpty(customerId))
            {
                var customer = await new CustomerService().GetAsync(customerId);
                email ??= customer.Email;
                clerkUserId = await FindClerkUserByEmail(email);
            }

            if (!LooksLikeClerkId(clerkUserId))
            {
                _logger.LogWarning("Subscription {SubscriptionId} could not be matched to a Clerk user", subscriptionId);
                return;
            }

            var price = subscription.Items?.Data?.FirstOrDefault()?.Price;
            var mapped = deleted ? ("basic", "canceled") : MapStripeStatus(subscription.Status);
            await UpsertEntitlementAsync(new EntitlementUpdate(
                clerkUserId!,
                email,
                mapped.Item1,
                mapped.Item2,
                price?.Recurring?.Interval ?? Meta(subscription.Metadata, "interval"),
                customerId,
                subscription.Id,
                price?.Id,
                ReadPeriodEnd(subscription)));
        }

        private async Task MarkInvoiceSubscriptionAsync(JsonElement invoice, bool failed)
        {
            var subscriptionId = JsonString(invoice, "subscription")
                ?? JsonString(invoice, "parent", "subscription_details", "subscription");
            if (string.IsNullOrEmpty(subscriptionId)) return;

            if (!failed)
            {
                await SyncSubscriptionAsync(subscriptionId, deleted: false);
                return;
            }

            var row = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.StripeSubscriptionId == subscriptionId);
            if (row == null) return;
            row.Status = "past_due";
            row.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await UpdateClerkMetadataAsync(row.ClerkUserId, "basic");
        }

        private async Task RefundPurchaseAsync(string? paymentIntentId)
        {
            if (string.IsNullOrEmpty(paymentIntentId)) return;
            var purchases = await _db.StreamPurchases
                .Where(p => p.StripePaymentIntentId == paymentIntentId && !p.Refunded)
                .ToListAsync();
            if (purchases.Count == 0) return;
            foreach (var purchase in purchases)
                purchase.Refunded = true;
            await _db.SaveChangesAsync();
        }

        private async Task UpsertEntitlementAsync(EntitlementUpdate update)
        {
            var row = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.ClerkUserId == update.ClerkUserId);
            if (row == null)
            {
                row = new ViewerEntitlement { ClerkUserId = update.ClerkUserId };
                _db.ViewerEntitlements.Add(row);
            }

            row.Email = update.Email ?? row.Email;
            row.Plan = update.Plan;
            row.Status = update.Status;
            row.BillingInterval = update.Interval ?? row.BillingInterval;
            if (!string.IsNullOrEmpty(update.CustomerId)) row.StripeCustomerId = update.CustomerId;
            if (!string.IsNullOrEmpty(update.SubscriptionId)) row.StripeSubscriptionId = update.SubscriptionId;
            if (!string.IsNullOrEmpty(update.PriceId)) row.StripePriceId = update.PriceId;
            if (update.PeriodEnd != null) row.CurrentPeriodEnd = update.PeriodEnd;
            row.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            var clerkPlan = update.Status is "active" or "trialing" ? "premium" : "basic";
            await UpdateClerkMetadataAsync(update.ClerkUserId, clerkPlan);
        }

        private async Task<string> EnsureCustomerAsync(string clerkUserId, string? email, ViewerEntitlement? entitlement)
        {
            UseApiKey();
            if (!string.IsNullOrEmpty(entitlement?.StripeCustomerId))
            {
                try
                {
                    var existing = await new CustomerService().GetAsync(entitlement.StripeCustomerId);
                    if (existing != null && existing.Deleted != true) return existing.Id;
                }
                catch (StripeException ex)
                {
                    _logger.LogInformation(ex, "Stored Stripe customer {CustomerId} was not reusable", entitlement.StripeCustomerId);
                }
            }

            var created = await new CustomerService().CreateAsync(new CustomerCreateOptions
            {
                Email = email,
                Metadata = new Dictionary<string, string> { ["clerk_user_id"] = clerkUserId }
            });

            if (entitlement == null)
            {
                entitlement = new ViewerEntitlement
                {
                    ClerkUserId = clerkUserId,
                    Email = email,
                    Plan = "basic",
                    Status = "none",
                    StripeCustomerId = created.Id
                };
                _db.ViewerEntitlements.Add(entitlement);
            }
            else
            {
                entitlement.Email = email ?? entitlement.Email;
                entitlement.StripeCustomerId = created.Id;
                entitlement.UpdatedAt = DateTime.UtcNow;
            }

            await _db.SaveChangesAsync();
            return created.Id;
        }

        private async Task<(string Monthly, string Yearly)> EnsureSubscriptionPricesAsync(string accountMarker)
        {
            UseApiKey();
            var monthly = Clean(_configuration["Stripe:MonthlyPriceId"]);
            var yearly = Clean(_configuration["Stripe:YearlyPriceId"]);
            var catalog = await _db.StripePriceCatalog.Where(p => p.Key == "monthly" || p.Key == "yearly").ToListAsync();

            monthly ??= catalog.FirstOrDefault(p => p.Key == "monthly" && p.AccountMarker == accountMarker)?.PriceId;
            yearly ??= catalog.FirstOrDefault(p => p.Key == "yearly" && p.AccountMarker == accountMarker)?.PriceId;
            if (monthly != null && yearly != null) return (monthly, yearly);

            var productId = Clean(_configuration["Stripe:PremiumProductId"]);
            if (productId == null)
            {
                var product = await new ProductService().CreateAsync(new ProductCreateOptions
                {
                    Name = "Varsity Sports Show Premium"
                });
                productId = product.Id;
            }

            if (monthly == null)
            {
                var price = await new PriceService().CreateAsync(new PriceCreateOptions
                {
                    Product = productId,
                    UnitAmount = MonthlyCents,
                    Currency = "usd",
                    Recurring = new PriceRecurringOptions { Interval = "month" }
                });
                monthly = price.Id;
                SaveCatalog(catalog, "monthly", monthly, accountMarker);
            }

            if (yearly == null)
            {
                var price = await new PriceService().CreateAsync(new PriceCreateOptions
                {
                    Product = productId,
                    UnitAmount = YearlyCents,
                    Currency = "usd",
                    Recurring = new PriceRecurringOptions { Interval = "year" }
                });
                yearly = price.Id;
                SaveCatalog(catalog, "yearly", yearly, accountMarker);
            }

            await _db.SaveChangesAsync();
            return (monthly, yearly);
        }

        private void SaveCatalog(List<StripePriceCatalog> catalog, string key, string priceId, string accountMarker)
        {
            var row = catalog.FirstOrDefault(p => p.Key == key);
            if (row == null)
            {
                row = new StripePriceCatalog { Key = key, PriceId = priceId, AccountMarker = accountMarker };
                _db.StripePriceCatalog.Add(row);
                catalog.Add(row);
                return;
            }

            row.PriceId = priceId;
            row.AccountMarker = accountMarker;
            row.CreatedAt = DateTime.UtcNow;
        }

        private async Task<ViewerEntitlement?> FindEntitlementAsync(string? clerkUserId, string? customerId, string? subscriptionId)
        {
            if (LooksLikeClerkId(clerkUserId))
            {
                var byUser = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.ClerkUserId == clerkUserId);
                if (byUser != null) return byUser;
            }
            if (!string.IsNullOrEmpty(subscriptionId))
            {
                var bySubscription = await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.StripeSubscriptionId == subscriptionId);
                if (bySubscription != null) return bySubscription;
            }
            if (!string.IsNullOrEmpty(customerId))
                return await _db.ViewerEntitlements.FirstOrDefaultAsync(e => e.StripeCustomerId == customerId);
            return null;
        }

        private async Task<string?> ResolveEmail(ClaimsPrincipal user, string clerkUserId)
        {
            var email = Claim(user, "email") ?? Claim(user, ClaimTypes.Email);
            if (!string.IsNullOrWhiteSpace(email)) return email;

            var clerkUser = await GetClerkUser(clerkUserId);
            if (clerkUser == null) return null;
            if (!clerkUser.Value.TryGetProperty("email_addresses", out var emails) || emails.GetArrayLength() == 0)
                return null;
            return JsonString(emails[0], "email_address");
        }

        private async Task<bool> ClerkPlanIsPremium(string clerkUserId)
        {
            var clerkUser = await GetClerkUser(clerkUserId);
            if (clerkUser == null) return false;
            var plan = JsonString(clerkUser.Value, "public_metadata", "subscriptionPlan");
            return string.Equals(plan, "premium", StringComparison.OrdinalIgnoreCase);
        }

        private async Task UpdateClerkMetadataAsync(string clerkUserId, string plan)
        {
            var apiKey = _configuration["Clerk:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey)) return;

            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            var payload = JsonSerializer.Serialize(new
            {
                public_metadata = new
                {
                    subscriptionPlan = plan,
                    subscriptionUpdatedAt = DateTime.UtcNow.ToString("o")
                }
            });
            var response = await client.PatchAsync(
                $"https://api.clerk.com/v1/users/{clerkUserId}",
                new StringContent(payload, Encoding.UTF8, "application/json"));

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Clerk metadata update failed for {UserId}: {Status} {Body}", clerkUserId, response.StatusCode, body);
            }
        }

        private async Task<string?> FindClerkUserByEmail(string? email)
        {
            if (string.IsNullOrWhiteSpace(email)) return null;
            var apiKey = _configuration["Clerk:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey)) return null;

            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            var response = await client.GetAsync($"https://api.clerk.com/v1/users?email_address={Uri.EscapeDataString(email)}");
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return null;
            return JsonString(doc.RootElement[0], "id");
        }

        private async Task<JsonElement?> GetClerkUser(string clerkUserId)
        {
            var apiKey = _configuration["Clerk:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey) || !LooksLikeClerkId(clerkUserId)) return null;

            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            var response = await client.GetAsync($"https://api.clerk.com/v1/users/{clerkUserId}");
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.Clone();
        }

        private BillingResult? EnsureStripeReady()
        {
            var secret = SecretKey();
            if (secret == null)
                return new BillingResult(false, "Stripe secret key is not configured.");

            var publishable = Clean(_configuration["Stripe:PublishableKey"]);
            var secretMarker = AccountMarker(secret);
            var publishableMarker = AccountMarker(publishable);
            if (publishableMarker != null && secretMarker != null && publishableMarker != secretMarker)
            {
                return new BillingResult(false,
                    "The Stripe secret key is for a different account than the publishable key used by the site. Paste the secret key from that same account.");
            }

            UseApiKey();
            return null;
        }

        private void UseApiKey()
        {
            StripeConfiguration.ApiKey = SecretKey();
        }

        private string? SecretKey() => Clean(_configuration["Stripe:SecretKey"]);

        private string? WebhookSecret()
        {
            var secret = Clean(_configuration["Stripe:WebhookSecret"]);
            if (secret != null && secret.Contains("PASTE", StringComparison.OrdinalIgnoreCase)) return null;
            return secret;
        }

        private static bool IsActive(ViewerEntitlement row) =>
            row.Plan == "premium"
            && row.Status is "active" or "trialing"
            && (row.CurrentPeriodEnd == null || row.CurrentPeriodEnd > DateTime.UtcNow);

        private static (string, string) MapStripeStatus(string? status) => status switch
        {
            "active" => ("premium", "active"),
            "trialing" => ("premium", "trialing"),
            "past_due" or "unpaid" or "incomplete" or "paused" => ("premium", "past_due"),
            _ => ("basic", "canceled")
        };

        public static string AccessKind(VssStream stream)
        {
            var kind = (stream.Access ?? "free").Trim().ToLowerInvariant();
            if (kind is "ppv" or "subscriber" or "free") 
            {
                if (kind == "free" && string.Equals(stream.RequiredSubscription, "premium", StringComparison.OrdinalIgnoreCase))
                    return "subscriber";
                if (kind == "free" && string.Equals(stream.RequiredSubscription, "ppv", StringComparison.OrdinalIgnoreCase))
                    return "ppv";
                return kind;
            }

            return (stream.RequiredSubscription ?? "basic").ToLowerInvariant() switch
            {
                "premium" => "subscriber",
                "ppv" => "ppv",
                _ => "free"
            };
        }

        private static DateTime? ReadPeriodEnd(Subscription subscription)
        {
            var direct = subscription.GetType().GetProperty("CurrentPeriodEnd")?.GetValue(subscription);
            if (direct is DateTime dt && dt.Year > 2000)
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);

            var items = subscription.Items?.Data;
            if (items == null) return null;
            foreach (var item in items)
            {
                var value = item.GetType().GetProperty("CurrentPeriodEnd")?.GetValue(item);
                if (value is DateTime itemEnd && itemEnd.Year > 2000)
                    return DateTime.SpecifyKind(itemEnd, DateTimeKind.Utc);
            }

            return null;
        }

        private static string? SessionCustomerId(Session session) =>
            session.GetType().GetProperty("CustomerId")?.GetValue(session) as string;

        private static string? SessionSubscriptionId(Session session) =>
            session.GetType().GetProperty("SubscriptionId")?.GetValue(session) as string;

        private static string? SessionPaymentIntentId(Session session) =>
            session.GetType().GetProperty("PaymentIntentId")?.GetValue(session) as string;

        private static string? Meta(IDictionary<string, string>? metadata, string key)
        {
            if (metadata != null && metadata.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
            return null;
        }

        private static string? JsonString(JsonElement element, params string[] path)
        {
            var current = element;
            foreach (var part in path)
            {
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(part, out current))
                    return null;
            }

            return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
        }

        private static string? Claim(ClaimsPrincipal user, string type) =>
            user.FindFirst(type)?.Value;

        private static string? ClerkUserId(ClaimsPrincipal user) =>
            Claim(user, "sub") ?? Claim(user, ClaimTypes.NameIdentifier);

        private static bool LooksLikeClerkId(string? value) =>
            !string.IsNullOrWhiteSpace(value) && value.StartsWith("user_", StringComparison.Ordinal);

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? AccountMarker(string? key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            var parts = key.Split('_');
            if (parts.Length < 3 || parts[2].Length < 16) return null;
            return parts[2][..16];
        }

        private record EntitlementUpdate(
            string ClerkUserId,
            string? Email,
            string Plan,
            string Status,
            string? Interval,
            string? CustomerId,
            string? SubscriptionId,
            string? PriceId,
            DateTime? PeriodEnd);
    }
}
