using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SimpleWamp.Core
{
    // The cookie encryption key must be unique to each extracted package, so the ZIP cannot contain it.
    public static class PhpMyAdminSecret
    {
        private const int Length = 32; // phpMyAdmin requires exactly 32 bytes.

        /// <summary>Creates the key if it is missing or unusable. Returns whether it was created.</summary>
        public static bool Ensure(string folder)
        {
            var path = new PackageLayout(folder).At(PackageLayout.Relative.PhpMyAdminSecret);
            if (File.Exists(path) && File.ReadAllText(path).Trim().Length == Length) return false;
            var bytes = new byte[Length / 2];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            File.WriteAllText(path, BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant(), new UTF8Encoding(false));
            return true;
        }
    }
}
