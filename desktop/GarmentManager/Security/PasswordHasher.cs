using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GarmentManager.Security
{
    internal static class PasswordHasher
    {
        private const int Iterations = 150000;
        private const int SaltLength = 16;
        private const int HashLength = 32;

        internal static string Hash(string value)
        {
            if (String.IsNullOrEmpty(value))
                throw new ArgumentException("A credential is required.", "value");

            var salt = new byte[SaltLength];
            using (var random = RandomNumberGenerator.Create())
                random.GetBytes(salt);

            byte[] hash;
            using (var derivation = new Rfc2898DeriveBytes(value, salt, Iterations, HashAlgorithmName.SHA256))
                hash = derivation.GetBytes(HashLength);

            return String.Join("$", "pbkdf2-sha256", Iterations.ToString(CultureInfo.InvariantCulture), ToHex(salt), ToHex(hash));
        }

        internal static bool Verify(string value, string encoded)
        {
            if (String.IsNullOrEmpty(value) || String.IsNullOrEmpty(encoded))
                return false;

            try
            {
                var parts = encoded.Split('$');
                if (parts.Length != 4 || parts[0] != "pbkdf2-sha256")
                    return false;

                var rounds = Int32.Parse(parts[1], CultureInfo.InvariantCulture);
                if (rounds < 100000 || rounds > 1000000)
                    return false;
                var salt = FromHex(parts[2]);
                var expected = FromHex(parts[3]);
                if (salt.Length != SaltLength || expected.Length != HashLength)
                    return false;

                byte[] actual;
                using (var derivation = new Rfc2898DeriveBytes(value, salt, rounds, HashAlgorithmName.SHA256))
                    actual = derivation.GetBytes(expected.Length);

                var difference = 0;
                for (var index = 0; index < actual.Length; index++)
                    difference |= actual[index] ^ expected[index];
                return difference == 0;
            }
            catch (FormatException) { return false; }
            catch (ArgumentException) { return false; }
            catch (CryptographicException) { return false; }
        }

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes)
                builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private static byte[] FromHex(string value)
        {
            if (value == null || value.Length % 2 != 0)
                throw new FormatException("Invalid hexadecimal value.");
            var bytes = new byte[value.Length / 2];
            for (var index = 0; index < bytes.Length; index++)
                bytes[index] = Byte.Parse(value.Substring(index * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return bytes;
        }
    }
}
