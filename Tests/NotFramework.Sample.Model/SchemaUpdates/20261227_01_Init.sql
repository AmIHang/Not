-- Init
-- BaseContact: new table
-- ProductRegion: new table
-- ProductStation: new table
-- SecurityPermission: new table
-- SecurityRole: new table
-- SecurityRolePermission: new table
-- SecurityTenant: new table
-- SecurityUser: new table
-- SecurityUserLogin: new table
-- SecurityUserRole: new table
-- SecurityUserRoleTenant: new table

CREATE TABLE "ProductRegion" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_ProductRegion" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "Description" TEXT NULL,
    "Description_de" TEXT NULL
);
CREATE TABLE "SecurityPermission" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityPermission" PRIMARY KEY AUTOINCREMENT,
    "ShortName" TEXT NOT NULL,
    "Name" TEXT NULL,
    "Description" TEXT NULL,
    "IsCrossTenant" INTEGER NULL
);
CREATE TABLE "SecurityRole" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityRole" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "Description" TEXT NULL,
    "ShortName" TEXT NULL,
    "IsSystem" INTEGER NULL,
    "AllPermissions" INTEGER NULL,
    "ProviderGroups" TEXT NULL
);
CREATE TABLE "SecurityTenant" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityTenant" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "ShortName" TEXT NOT NULL,
    "Culture" TEXT NULL
);
CREATE TABLE "SecurityUser" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityUser" PRIMARY KEY AUTOINCREMENT,
    "Username" TEXT NOT NULL,
    "Name" TEXT NULL,
    "Email" TEXT NULL,
    "IsActive" INTEGER NULL,
    "IsSystem" INTEGER NULL,
    "Culture" TEXT NULL,
    "PasswordHash" TEXT NULL
);
CREATE TABLE "ProductStation" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_ProductStation" PRIMARY KEY AUTOINCREMENT,
    "Code" TEXT NOT NULL,
    "RegionOID" INTEGER NULL,
    CONSTRAINT "FK_ProductStation_ProductRegion_RegionOID" FOREIGN KEY ("RegionOID") REFERENCES "ProductRegion" ("OID")
);
CREATE TABLE "SecurityRolePermission" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityRolePermission" PRIMARY KEY AUTOINCREMENT,
    "RoleOID" INTEGER NOT NULL,
    "PermissionOID" INTEGER NOT NULL,
    CONSTRAINT "FK_SecurityRolePermission_SecurityPermission_PermissionOID" FOREIGN KEY ("PermissionOID") REFERENCES "SecurityPermission" ("OID") ON DELETE CASCADE,
    CONSTRAINT "FK_SecurityRolePermission_SecurityRole_RoleOID" FOREIGN KEY ("RoleOID") REFERENCES "SecurityRole" ("OID") ON DELETE CASCADE
);
CREATE TABLE "SecurityUserLogin" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityUserLogin" PRIMARY KEY AUTOINCREMENT,
    "Provider" TEXT NOT NULL,
    "Subject" TEXT NOT NULL,
    "UserOID" INTEGER NOT NULL,
    CONSTRAINT "FK_SecurityUserLogin_SecurityUser_UserOID" FOREIGN KEY ("UserOID") REFERENCES "SecurityUser" ("OID") ON DELETE CASCADE
);
CREATE TABLE "SecurityUserRole" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityUserRole" PRIMARY KEY AUTOINCREMENT,
    "FromProvider" INTEGER NULL,
    "UserOID" INTEGER NOT NULL,
    "RoleOID" INTEGER NOT NULL,
    CONSTRAINT "FK_SecurityUserRole_SecurityRole_RoleOID" FOREIGN KEY ("RoleOID") REFERENCES "SecurityRole" ("OID") ON DELETE CASCADE,
    CONSTRAINT "FK_SecurityUserRole_SecurityUser_UserOID" FOREIGN KEY ("UserOID") REFERENCES "SecurityUser" ("OID") ON DELETE CASCADE
);
CREATE TABLE "BaseContact" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_BaseContact" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "Phone" TEXT NULL,
    "Birthday" TEXT NULL,
    "Active" INTEGER NULL,
    "TenantOID" INTEGER NULL,
    "HomeStationOID" INTEGER NULL,
    CONSTRAINT "FK_BaseContact_ProductStation_HomeStationOID" FOREIGN KEY ("HomeStationOID") REFERENCES "ProductStation" ("OID"),
    CONSTRAINT "FK_BaseContact_SecurityTenant_TenantOID" FOREIGN KEY ("TenantOID") REFERENCES "SecurityTenant" ("OID")
);
CREATE TABLE "SecurityUserRoleTenant" (
    "OID" INTEGER NOT NULL CONSTRAINT "PK_SecurityUserRoleTenant" PRIMARY KEY AUTOINCREMENT,
    "UserRoleOID" INTEGER NOT NULL,
    "TenantOID" INTEGER NOT NULL,
    CONSTRAINT "FK_SecurityUserRoleTenant_SecurityTenant_TenantOID" FOREIGN KEY ("TenantOID") REFERENCES "SecurityTenant" ("OID") ON DELETE CASCADE,
    CONSTRAINT "FK_SecurityUserRoleTenant_SecurityUserRole_UserRoleOID" FOREIGN KEY ("UserRoleOID") REFERENCES "SecurityUserRole" ("OID") ON DELETE CASCADE
);
CREATE INDEX "IX_BaseContact_HomeStationOID" ON "BaseContact" ("HomeStationOID");
CREATE INDEX "IX_BaseContact_TenantOID" ON "BaseContact" ("TenantOID");
CREATE INDEX "IX_ProductStation_RegionOID" ON "ProductStation" ("RegionOID");
CREATE INDEX "IX_SecurityRolePermission_PermissionOID" ON "SecurityRolePermission" ("PermissionOID");
CREATE INDEX "IX_SecurityRolePermission_RoleOID" ON "SecurityRolePermission" ("RoleOID");
CREATE INDEX "IX_SecurityUserLogin_UserOID" ON "SecurityUserLogin" ("UserOID");
CREATE INDEX "IX_SecurityUserRole_RoleOID" ON "SecurityUserRole" ("RoleOID");
CREATE INDEX "IX_SecurityUserRole_UserOID" ON "SecurityUserRole" ("UserOID");
CREATE INDEX "IX_SecurityUserRoleTenant_TenantOID" ON "SecurityUserRoleTenant" ("TenantOID");
CREATE INDEX "IX_SecurityUserRoleTenant_UserRoleOID" ON "SecurityUserRoleTenant" ("UserRoleOID");
