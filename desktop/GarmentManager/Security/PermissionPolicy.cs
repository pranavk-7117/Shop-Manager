using System;

namespace GarmentManager.Security
{
    internal enum Permission
    {
        ManageUsers,
        ViewCost,
        ViewProfit,
        ManageInventory,
        CompleteSale
    }

    internal static class PermissionPolicy
    {
        internal static bool Can(UserRole role, Permission permission)
        {
            if (role == UserRole.Admin)
                return true;
            return permission == Permission.CompleteSale;
        }

        internal static void Require(UserRole role, Permission permission)
        {
            if (!Can(role, permission))
                throw new UnauthorizedAccessException("This account does not have permission to perform that action.");
        }
    }
}
