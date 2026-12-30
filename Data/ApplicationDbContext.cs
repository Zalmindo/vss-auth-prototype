using Microsoft.EntityFrameworkCore;
using VSSAuthPrototype.Models;

namespace VSSAuthPrototype.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<User> Users { get; set; }
        public DbSet<VssStream> Streams { get; set; }
        public DbSet<ViewerEntitlement> ViewerEntitlements { get; set; }
        public DbSet<StreamPurchase> StreamPurchases { get; set; }
        public DbSet<StripePriceCatalog> StripePriceCatalog { get; set; }
        public DbSet<ProcessedStripeEvent> ProcessedStripeEvents { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Configure Users table (PostgreSQL uses lowercase by default)
            modelBuilder.Entity<User>(entity =>
            {
                entity.ToTable("users");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.Email).IsUnique();
                entity.HasIndex(e => e.UserName).IsUnique();
            });

            // Configure Streams table
            modelBuilder.Entity<VssStream>(entity =>
            {
                entity.ToTable("streams");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.Slug).IsUnique();
            });

            modelBuilder.Entity<ViewerEntitlement>(entity =>
            {
                entity.ToTable("viewer_entitlements");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.ClerkUserId).IsUnique();
                entity.HasIndex(e => e.StripeCustomerId);
                entity.HasIndex(e => e.StripeSubscriptionId);
            });

            modelBuilder.Entity<StreamPurchase>(entity =>
            {
                entity.ToTable("stream_purchases");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.StripeCheckoutSessionId).IsUnique();
                entity.HasIndex(e => new { e.ClerkUserId, e.StreamId }).IsUnique();
            });

            modelBuilder.Entity<StripePriceCatalog>(entity =>
            {
                entity.ToTable("stripe_price_catalog");
                entity.HasKey(e => e.Key);
            });

            modelBuilder.Entity<ProcessedStripeEvent>(entity =>
            {
                entity.ToTable("processed_stripe_events");
                entity.HasKey(e => e.EventId);
            });
        }
    }
}