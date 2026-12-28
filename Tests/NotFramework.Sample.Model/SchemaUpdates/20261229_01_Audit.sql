-- Audit
-- BaseContact: column CreatedAt added
-- BaseContact: column CreatedByOID added
-- BaseContact: foreign key FK_BaseContact_SecurityUser_CreatedByOID added
-- BaseContact: index IX_BaseContact_CreatedByOID added
-- ProductRegion: column CreatedAt added
-- ProductRegion: column CreatedByOID added
-- ProductRegion: foreign key FK_ProductRegion_SecurityUser_CreatedByOID added
-- ProductRegion: index IX_ProductRegion_CreatedByOID added
-- SecurityAuditEntry: new table

CREATE TABLE "SecurityAuditEntry" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityAuditEntry" PRIMARY KEY AUTOINCREMENT,
    "EntityName" TEXT NOT NULL,
    "ObjectOid" INTEGER NOT NULL,
    "Property" TEXT NULL,
    "OldValue" TEXT NULL,
    "NewValue" TEXT NULL,
    "CreatedAt" TEXT NULL,
    "CreatedByOID" INTEGER NULL,
    "TenantOID" INTEGER NULL,
    "@Version" INTEGER NOT NULL DEFAULT 0,
    CONSTRAINT "FK_SecurityAuditEntry_SecurityTenant_TenantOID" FOREIGN KEY ("TenantOID") REFERENCES "SecurityTenant" ("OID"),
    CONSTRAINT "FK_SecurityAuditEntry_SecurityUser_CreatedByOID" FOREIGN KEY ("CreatedByOID") REFERENCES "SecurityUser" ("OID")
);
CREATE INDEX "IX_SecurityAuditEntry_CreatedByOID" ON "SecurityAuditEntry" ("CreatedByOID");
CREATE INDEX "IX_SecurityAuditEntry_TenantOID" ON "SecurityAuditEntry" ("TenantOID");
ALTER TABLE "BaseContact" ADD "CreatedAt" TEXT NULL;
ALTER TABLE "BaseContact" ADD "CreatedByOID" INTEGER NULL;
ALTER TABLE "ProductRegion" ADD "CreatedAt" TEXT NULL;
ALTER TABLE "ProductRegion" ADD "CreatedByOID" INTEGER NULL;
CREATE INDEX "IX_BaseContact_CreatedByOID" ON "BaseContact" ("CreatedByOID");
CREATE INDEX "IX_ProductRegion_CreatedByOID" ON "ProductRegion" ("CreatedByOID");
CREATE TABLE "ef_temp_BaseContact" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_BaseContact" PRIMARY KEY AUTOINCREMENT,
    "@Version" INTEGER NOT NULL DEFAULT 0,
    "Active" INTEGER NULL,
    "Birthday" TEXT NULL,
    "CreatedAt" TEXT NULL,
    "CreatedByOID" INTEGER NULL,
    "HomeStationOID" INTEGER NULL,
    "Name" TEXT NOT NULL,
    "Phone" TEXT NULL,
    "TenantOID" INTEGER NULL,
    CONSTRAINT "FK_BaseContact_ProductStation_HomeStationOID" FOREIGN KEY ("HomeStationOID") REFERENCES "ProductStation" ("OID"),
    CONSTRAINT "FK_BaseContact_SecurityTenant_TenantOID" FOREIGN KEY ("TenantOID") REFERENCES "SecurityTenant" ("OID"),
    CONSTRAINT "FK_BaseContact_SecurityUser_CreatedByOID" FOREIGN KEY ("CreatedByOID") REFERENCES "SecurityUser" ("OID")
);
INSERT INTO "ef_temp_BaseContact" ("OID", "@Version", "Active", "Birthday", "CreatedAt", "CreatedByOID", "HomeStationOID", "Name", "Phone", "TenantOID")
SELECT "OID", "@Version", "Active", "Birthday", "CreatedAt", "CreatedByOID", "HomeStationOID", "Name", "Phone", "TenantOID"
FROM "BaseContact";
CREATE TABLE "ef_temp_ProductRegion" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_ProductRegion" PRIMARY KEY AUTOINCREMENT,
    "@Version" INTEGER NOT NULL DEFAULT 0,
    "CreatedAt" TEXT NULL,
    "CreatedByOID" INTEGER NULL,
    "Description" TEXT NULL,
    "Description_de" TEXT NULL,
    "Name" TEXT NOT NULL,
    CONSTRAINT "FK_ProductRegion_SecurityUser_CreatedByOID" FOREIGN KEY ("CreatedByOID") REFERENCES "SecurityUser" ("OID")
);
INSERT INTO "ef_temp_ProductRegion" ("OID", "@Version", "CreatedAt", "CreatedByOID", "Description", "Description_de", "Name")
SELECT "OID", "@Version", "CreatedAt", "CreatedByOID", "Description", "Description_de", "Name"
FROM "ProductRegion";
PRAGMA foreign_keys = 0;
DROP TABLE "BaseContact";
ALTER TABLE "ef_temp_BaseContact" RENAME TO "BaseContact";
DROP TABLE "ProductRegion";
ALTER TABLE "ef_temp_ProductRegion" RENAME TO "ProductRegion";
PRAGMA foreign_keys = 1;
CREATE INDEX "IX_BaseContact_CreatedByOID" ON "BaseContact" ("CreatedByOID");
CREATE INDEX "IX_BaseContact_HomeStationOID" ON "BaseContact" ("HomeStationOID");
CREATE INDEX "IX_BaseContact_TenantOID" ON "BaseContact" ("TenantOID");
CREATE INDEX "IX_ProductRegion_CreatedByOID" ON "ProductRegion" ("CreatedByOID");
