using System;

namespace GarmentManager.Security
{
    internal enum UserRole
    {
        Admin,
        Cashier
    }

    internal sealed class AuthSession
    {
        internal string Token { get; set; }
        internal long UserId { get; set; }
        internal string Username { get; set; }
        internal string DisplayName { get; set; }
        internal UserRole Role { get; set; }
        internal DateTime ExpiresUtc { get; set; }
    }

    internal sealed class UserAccount
    {
        internal long Id { get; set; }
        internal string Username { get; set; }
        internal string DisplayName { get; set; }
        internal UserRole Role { get; set; }
        internal bool IsActive { get; set; }
    }
}
