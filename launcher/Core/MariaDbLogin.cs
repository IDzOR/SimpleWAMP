using System;
using System.Collections.Generic;
using System.Globalization;

namespace SimpleWamp.Core
{
    public static class MariaDbLogin
    {
        public static string[] Arguments(int port, bool noPassword)
        {
            var args = new List<string>
            {
                "--no-defaults", "--protocol=TCP", "--host=127.0.0.1",
                "--port=" + port.ToString(CultureInfo.InvariantCulture), "--user=root"
            };
            if (noPassword) args.Add("--skip-password");
            args.AddRange(new[] { "--connect-timeout=5", "--batch", "--execute=SELECT VERSION()" });
            return args.ToArray();
        }

        public static IReadOnlyDictionary<string, string> Environment(string password) =>
            new Dictionary<string, string> { ["MYSQL_PWD"] = password };

        public static void RequireSuccess(uint exitCode)
        {
            if (exitCode != 0)
                throw new InvalidOperationException($"MariaDB client failed (exit code {exitCode}). Check the root password.");
        }
    }
}
