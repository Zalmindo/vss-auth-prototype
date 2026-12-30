using System.ComponentModel.DataAnnotations;

namespace VSSAuthPrototype.Models
{
    public class StreamPurchase
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        [MaxLength(128)]
        public required string ClerkUserId { get; set; }

        public Guid StreamId { get; set; }

        [Required]
        [MaxLength(100)]
        public required string StreamSlug { get; set; }

        [Required]
        [MaxLength(128)]
        public required string StripeCheckoutSessionId { get; set; }

        [MaxLength(128)]
        public string? StripePaymentIntentId { get; set; }

        public decimal AmountUsd { get; set; }

        public bool Refunded { get; set; }

        public DateTime PurchasedAt { get; set; } = DateTime.UtcNow;
    }
}
