using System;
using System.IO;

namespace SimpleWamp.Tests
{
    public sealed class TempPackage : IDisposable
    {
        public string Folder { get; } = Directory.CreateTempSubdirectory("simplewamp-").FullName;

        public string PathFor(string relative) => Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relative, string content)
        {
            var path = PathFor(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }
}
