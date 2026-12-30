using System.ComponentModel.DataAnnotations;

namespace VSSAuthPrototype.Models
{
    public class ProcessedStripeEvent
    {
        [Key]
        [MaxLength(128)]
        public required string EventId { get; set; }

        [Required]
        [MaxLength(128)]
        public required string EventType { get; set; }

        public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
    }
}
