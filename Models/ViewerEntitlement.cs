using System.ComponentModel.DataAnnotations;

namespace VSSAuthPrototype.Models
{
    public class ViewerEntitlement
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        [MaxLength(128)]
        public required string ClerkUserId { get; set; }

        [MaxLength(256)]
        public string? Email { get; set; }

        [Required]
        [MaxLength(32)]
        public string Plan { get; set; } = "basic";

        [Required]
        [MaxLength(32)]
        public string Status { get; set; } = "none";

        [MaxLength(16)]
        public string? BillingInterval { get; set; }

        [MaxLength(128)]
        public string? StripeCustomerId { get; set; }

        [MaxLength(128)]
        public string? StripeSubscriptionId { get; set; }

        [MaxLength(128)]
        public string? StripePriceId { get; set; }

        public DateTime? CurrentPeriodEnd { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
