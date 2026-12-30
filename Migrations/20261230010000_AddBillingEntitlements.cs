using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VSSAuthPrototype.Migrations
{
    public partial class AddBillingEntitlements : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "League" character varying(100);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "HomeTeamName" character varying(200);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "HomeTeamShort" character varying(20);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "HomeTeamLogo" character varying(500);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "AwayTeamName" character varying(200);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "AwayTeamShort" character varying(20);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "AwayTeamLogo" character varying(500);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "Location" character varying(200);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "Access" character varying(50) NOT NULL DEFAULT 'free';
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "PriceUSD" numeric(10,2);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "DacastIframeSrc" character varying(1000);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS "ThumbnailUrl" character varying(1000);

                CREATE TABLE IF NOT EXISTS viewer_entitlements (
                    "Id" uuid NOT NULL,
                    "ClerkUserId" character varying(128) NOT NULL,
                    "Email" character varying(256),
                    "Plan" character varying(32) NOT NULL,
                    "Status" character varying(32) NOT NULL,
                    "BillingInterval" character varying(16),
                    "StripeCustomerId" character varying(128),
                    "StripeSubscriptionId" character varying(128),
                    "StripePriceId" character varying(128),
                    "CurrentPeriodEnd" timestamp with time zone,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_viewer_entitlements" PRIMARY KEY ("Id")
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_viewer_entitlements_ClerkUserId" ON viewer_entitlements ("ClerkUserId");
                CREATE INDEX IF NOT EXISTS "IX_viewer_entitlements_StripeCustomerId" ON viewer_entitlements ("StripeCustomerId");
                CREATE INDEX IF NOT EXISTS "IX_viewer_entitlements_StripeSubscriptionId" ON viewer_entitlements ("StripeSubscriptionId");

                CREATE TABLE IF NOT EXISTS stream_purchases (
                    "Id" uuid NOT NULL,
                    "ClerkUserId" character varying(128) NOT NULL,
                    "StreamId" uuid NOT NULL,
                    "StreamSlug" character varying(100) NOT NULL,
                    "StripeCheckoutSessionId" character varying(128) NOT NULL,
                    "StripePaymentIntentId" character varying(128),
                    "AmountUsd" numeric(10,2) NOT NULL,
                    "Refunded" boolean NOT NULL,
                    "PurchasedAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_stream_purchases" PRIMARY KEY ("Id")
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_stream_purchases_StripeCheckoutSessionId" ON stream_purchases ("StripeCheckoutSessionId");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_stream_purchases_ClerkUserId_StreamId" ON stream_purchases ("ClerkUserId", "StreamId");

                CREATE TABLE IF NOT EXISTS stripe_price_catalog (
                    "Key" character varying(32) NOT NULL,
                    "PriceId" character varying(128) NOT NULL,
                    "AccountMarker" character varying(64) NOT NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_stripe_price_catalog" PRIMARY KEY ("Key")
                );

                CREATE TABLE IF NOT EXISTS processed_stripe_events (
                    "EventId" character varying(128) NOT NULL,
                    "EventType" character varying(128) NOT NULL,
                    "ProcessedAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_processed_stripe_events" PRIMARY KEY ("EventId")
                );
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS processed_stripe_events;
                DROP TABLE IF EXISTS stripe_price_catalog;
                DROP TABLE IF EXISTS stream_purchases;
                DROP TABLE IF EXISTS viewer_entitlements;
                """);
        }
    }
}
