using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleWamp.Core
{
    // Everything the templates need to know about the selected PHP.
    public sealed class PhpEnvironment
    {
        private static readonly Regex ExtensionLine = new Regex(@"^[ \t]*extension[ \t]*=[ \t]*""?([A-Za-z0-9_]+)""?[ \t]*(?:;[^\r\n]*)?(?=\r?$)",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private readonly PackageLayout layout;

        public PhpEnvironment(string packageFolder, PhpInstallation php, string phpFolderAlias = null)
        {
            layout = new PackageLayout(packageFolder);
            Php = php ?? throw new ArgumentNullException(nameof(php));
            PhpFolderAlias = phpFolderAlias ?? php.Folder;
            PhpMyAdminFolder = PhpMyAdminInstallations.Select(packageFolder, php.Branch) ?? layout.PhpMyAdminDir;
        }

        public PhpInstallation Php { get; }
        public string PhpFolderAlias { get; }
        public string PhpMyAdminFolder { get; }

        // A foreign archive stays as extracted, so files made for it live in app/tmp.
        public bool GeneratesOutside => !Php.HasApacheConfiguration;
        public string IniPath => GeneratesOutside ? layout.At(PackageLayout.Relative.PhpGenerated + "/php.ini") : Path.Combine(Php.Folder, "php.ini");
        public string ApacheConfigurationPath => GeneratesOutside
            ? layout.At(PackageLayout.Relative.PhpGenerated + "/httpd-php.conf") : Path.Combine(Php.Folder, "httpd-php.conf");

        public string CertificatesPath(string packageAlias, string packageFolder)
        {
            if (!File.Exists(layout.At(PackageLayout.Relative.Certificates))) return Path.Combine(PhpFolderAlias, "cacert.pem");
            return (packageAlias ?? packageFolder).TrimEnd('/', '\\') + "/" + PackageLayout.Relative.Certificates;
        }

        public string CreateApacheConfiguration(string iniTemplate) => PhpApacheConfiguration.Create(Php, Extensions(iniTemplate));

        // One shared php.ini serves every branch: keep the extensions this build has, under the names it expects.
        public string AdaptIni(string template)
        {
            bool fileNames = Version.TryParse(Php.Branch, out var branch) && branch < new Version(7, 2);
            var used = new HashSet<string>(StringComparer.Ordinal);
            var result = ExtensionLine.Replace(template, match =>
            {
                var name = PhpApacheConfiguration.AvailableExtensions(Php, new[] { match.Groups[1].Value }).FirstOrDefault();
                if (name == null) return "; not part of PHP " + Php.Branch + ": extension=" + match.Groups[1].Value;
                return used.Add(name) ? Line(name) : ";" + match.Value;
            });
            // The original MySQL functions exist only in PHP 5 and are the reason to run it.
            if (Php.Branch.StartsWith("5.", StringComparison.Ordinal) && used.Contains("mysqli") && !used.Contains("mysql")
                && PhpApacheConfiguration.AvailableExtensions(Php, new[] { "mysql" }).Count == 1)
                result = result.TrimEnd() + "\n\n[PHP]\n" + Line("mysql") + "\n";
            return result;

            string Line(string name) => "extension=" + (fileNames ? "php_" + name + ".dll" : name);
        }

        private IReadOnlyList<string> Extensions(string iniTemplate)
        {
            var names = ExtensionLine.Matches(iniTemplate).Cast<Match>().Select(match => match.Groups[1].Value).ToList();
            if (Php.Branch.StartsWith("5.", StringComparison.Ordinal)) names.Add("mysql");
            return PhpApacheConfiguration.AvailableExtensions(Php, names);
        }
    }
}
