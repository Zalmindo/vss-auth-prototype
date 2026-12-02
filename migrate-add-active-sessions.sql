-- Single-device sign-in: creates active_sessions (and syncs streams columns).
-- Safe to run more than once. Paste into the Supabase SQL Editor and run.

CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261202223125_AddActiveSessions') THEN

                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "Access" character varying(50) NOT NULL DEFAULT '';
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "AwayTeamLogo" character varying(500);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "AwayTeamName" character varying(200);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "AwayTeamShort" character varying(20);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "DacastIframeSrc" character varying(1000);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "HomeTeamLogo" character varying(500);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "HomeTeamName" character varying(200);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "HomeTeamShort" character varying(20);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "League" character varying(100);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "Location" character varying(200);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "PriceUSD" numeric(10,2);
                    ALTER TABLE streams ADD COLUMN IF NOT EXISTS "ThumbnailUrl" character varying(1000);
                
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261202223125_AddActiveSessions') THEN
    CREATE TABLE active_sessions (
        "ClerkUserId" character varying(255) NOT NULL,
        "SessionId" character varying(255) NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_active_sessions" PRIMARY KEY ("ClerkUserId")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261202223125_AddActiveSessions') THEN
    ALTER TABLE active_sessions ENABLE ROW LEVEL SECURITY;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261202223125_AddActiveSessions') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261202223125_AddActiveSessions', '8.0.0');
    END IF;
END $EF$;
COMMIT;

