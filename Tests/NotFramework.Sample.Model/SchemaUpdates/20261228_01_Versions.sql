-- Versions
-- BaseContact: column @Version added
-- ProductRegion: column @Version added
-- ProductStation: column @Version added
-- SecurityPermission: column @Version added
-- SecurityRole: column @Version added
-- SecurityRolePermission: column @Version added
-- SecurityTenant: column @Version added
-- SecurityUser: column @Version added
-- SecurityUserLogin: column @Version added
-- SecurityUserRole: column @Version added
-- SecurityUserRoleTenant: column @Version added

ALTER TABLE "BaseContact" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "ProductRegion" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "ProductStation" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityPermission" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityRole" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityRolePermission" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityTenant" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityUser" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityUserLogin" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityUserRole" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
ALTER TABLE "SecurityUserRoleTenant" ADD "@Version" INTEGER NOT NULL DEFAULT 0;
