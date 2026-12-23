using System.IO;

namespace SimpleWamp.Core
{
    /// <summary>Filesystem locations relative to a SimpleWAMP package, including an ASCII alias of it.</summary>
    public sealed class PackageLayout
    {
        public static class Relative
        {
            public const string App = "app";
            public const string Data = "data";
            public const string Components = "components";
            public const string Apache = Components + "/apache2";
            public const string ApacheBin = Apache + "/bin";
            public const string ApacheExe = ApacheBin + "/httpd.exe";
            public const string ApacheConf = Apache + "/conf/httpd.conf";
            public const string Php = Components + "/php";
            public const string PhpExe = Php + "/php.exe";
            public const string PhpExt = Php + "/ext";
            public const string PhpIni = Php + "/php.ini";
            public const string PhpApacheConf = Php + "/httpd-php.conf";
            public const string MariaDb = Components + "/mysql";
            public const string MariaDbBin = MariaDb + "/bin";
            public const string MariaDbData = Data + "/mysql";
            public const string MariaDbSystemTables = MariaDbData + "/mysql";
            public const string MariaDbExe = MariaDbBin + "/mariadbd.exe";
            public const string MariaDbClient = MariaDbBin + "/mariadb.exe";
            public const string MariaDbIni = MariaDb + "/my.ini";
            public const string PhpMyAdmin = Components + "/phpmyadmin";
            public const string PhpMyAdminIndex = PhpMyAdmin + "/index.php";
            public const string PhpMyAdminTmp = Tmp + "/phpmyadmin";
            public const string Lang = Settings + "/lang";
            public const string Tmp = App + "/tmp";
            public const string PhpGenerated = Tmp + "/php";
            public const string Docs = App + "/docs";
            public const string BuildInfo = Docs + "/BUILD-INFO.txt";
            public const string Settings = App + "/settings";
            public const string SettingsIni = Settings + "/simplewamp.ini";
            public const string Certificates = Settings + "/cacert.pem";
            public const string PhpMyAdminSecret = Settings + "/phpmyadmin.secret";
            public const string Logs = App + "/logs";
            public const string Root = "root";
        }

        internal static readonly string[] ReservedWebRoots = { Relative.Components, Relative.App, Relative.Data };
        private static readonly string[] RuntimeDirectories = { Relative.Logs, Relative.Tmp, Relative.PhpMyAdminTmp, Relative.Data };
        internal const string DefaultRootSetting = "{path}/" + Relative.Root;

        public PackageLayout(string folder) => Folder = Path.GetFullPath(folder);

        public string Folder { get; }
        public string ComponentsDir => At(Relative.Components);
        public string ApacheDir => At(Relative.Apache);
        public string PhpDir => At(Relative.Php);
        public string MariaDbDir => At(Relative.MariaDb);
        public string MariaDbDataDir => At(Relative.MariaDbData);
        public string PhpMyAdminDir => At(Relative.PhpMyAdmin);
        public string LangDir => At(Relative.Lang);
        public string TmpDir => At(Relative.Tmp);
        public string DocsDir => At(Relative.Docs);
        public string SettingsDir => At(Relative.Settings);
        public string LogsDir => At(Relative.Logs);
        public string DefaultRoot => At(Relative.Root);

        public void EnsureRuntimeDirectories(IFileSystem fileSystem = null)
        {
            var fs = fileSystem ?? FileIo.Default;
            foreach (string relative in RuntimeDirectories)
            {
                var path = At(relative);
                try { fs.CreateDirectory(path); }
                catch (System.Exception e) when (Configuration.IsIoError(e))
                {
                    throw Configuration.FileError(path, e);
                }
            }
        }

        public string At(string relative) => Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar));
    }
}
