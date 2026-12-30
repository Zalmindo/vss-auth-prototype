using System.ComponentModel.DataAnnotations;

namespace VSSAuthPrototype.Models
{
    public class StripePriceCatalog
    {
        [Key]
        [MaxLength(32)]
        public required string Key { get; set; }

        [Required]
        [MaxLength(128)]
        public required string PriceId { get; set; }

        [Required]
        [MaxLength(64)]
        public required string AccountMarker { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
