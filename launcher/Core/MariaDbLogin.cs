using System;
using System.Globalization;

namespace SimpleWamp.Core
{
    public static class MariaDbLogin
    {
        public static string[] Arguments(int port, string password) => new[]
        {
            "--no-defaults", "--protocol=TCP", "--host=127.0.0.1",
            "--port=" + port.ToString(CultureInfo.InvariantCulture), "--user=root",
            password.Length == 0 ? "--skip-password" : "--password=" + password,
            "--connect-timeout=5", "--batch", "--execute=SELECT VERSION()"
        };

        public static void RequireSuccess(uint exitCode)
        {
            if (exitCode != 0)
                throw new InvalidOperationException($"MariaDB client failed (exit code {exitCode}). Check the root password.");
        }
    }
}
