using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VSSAuthPrototype.Migrations
{
    /// <inheritdoc />
    public partial class AddActiveSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // These streams columns were added to the VssStream model (and most likely to the
            // database by hand) without a migration. IF NOT EXISTS makes this safe either way
            // and brings EF's model snapshot back in sync.
            migrationBuilder.Sql(@"
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""Access"" character varying(50) NOT NULL DEFAULT '';
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""AwayTeamLogo"" character varying(500);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""AwayTeamName"" character varying(200);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""AwayTeamShort"" character varying(20);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""DacastIframeSrc"" character varying(1000);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""HomeTeamLogo"" character varying(500);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""HomeTeamName"" character varying(200);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""HomeTeamShort"" character varying(20);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""League"" character varying(100);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""Location"" character varying(200);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""PriceUSD"" numeric(10,2);
                ALTER TABLE streams ADD COLUMN IF NOT EXISTS ""ThumbnailUrl"" character varying(1000);
            ");

            // Single-device sign-in: the one active Clerk session per user.
            migrationBuilder.CreateTable(
                name: "active_sessions",
                columns: table => new
                {
                    ClerkUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    SessionId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_active_sessions", x => x.ClerkUserId);
                });

            // Keep the table out of Supabase's public Data API (anon key). The backend connects
            // as the table owner, which RLS does not restrict.
            migrationBuilder.Sql("ALTER TABLE active_sessions ENABLE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only drop what this migration really introduced; the streams columns are in use.
            migrationBuilder.DropTable(
                name: "active_sessions");
        }
    }
}
