using System;
using System.IO;
using System.Text;
using System.Threading;

namespace SimpleWamp.Core
{
    public interface IFileSystem
    {
        bool Exists(string path);
        void CreateDirectory(string path);
        byte[] ReadAllBytesShared(string path);
        string ReadAllTextShared(string path, Encoding encoding);
        void WriteNew(string path, string content, Encoding encoding);
        void Replace(string sourceFileName, string destinationFileName, string destinationBackupFileName);
        void Move(string sourceFileName, string destFileName);
        void Delete(string path);
    }

    public static class FileIo
    {
        public const int DefaultMaxAttempts = 8;
        public const int DefaultInitialDelayMs = 25;
        public const int DefaultMaxDelayMs = 250;

        public const int SharingViolationHResult = unchecked((int)0x80070020); // ERROR_SHARING_VIOLATION (32)
        public const int LockViolationHResult = unchecked((int)0x80070021);    // ERROR_LOCK_VIOLATION (33)
        private const int LinuxSharingViolationErrno = 11;                     // EAGAIN/EWOULDBLOCK from flock(LOCK_NB)

        public static readonly IFileSystem Default = new PhysicalFileSystem();

        public static bool IsTransientSharingViolation(Exception error)
        {
            if (!(error is IOException io)) return false;
            if (io is FileNotFoundException || io is DirectoryNotFoundException ||
                io is PathTooLongException || io is EndOfStreamException)
                return false;
            int hr = io.HResult;
            if (hr == SharingViolationHResult || hr == LockViolationHResult) return true;
            if (Path.DirectorySeparatorChar == '/' && hr == LinuxSharingViolationErrno) return true;
            return false;
        }

        public static void RetryOnSharingViolation(Action action, Action<int> sleep = null,
            int maxAttempts = DefaultMaxAttempts, int initialDelayMs = DefaultInitialDelayMs,
            int maxDelayMs = DefaultMaxDelayMs)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            RetryOnSharingViolation(() => { action(); return true; }, sleep, maxAttempts, initialDelayMs, maxDelayMs);
        }

        public static T RetryOnSharingViolation<T>(Func<T> action, Action<int> sleep = null,
            int maxAttempts = DefaultMaxAttempts, int initialDelayMs = DefaultInitialDelayMs,
            int maxDelayMs = DefaultMaxDelayMs)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (maxAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
            if (initialDelayMs < 0) throw new ArgumentOutOfRangeException(nameof(initialDelayMs));
            if (maxDelayMs < 0) throw new ArgumentOutOfRangeException(nameof(maxDelayMs));

            var wait = sleep ?? Thread.Sleep;
            int delay = initialDelayMs;
            for (int attempt = 1; ; attempt++)
            {
                try { return action(); }
                catch (IOException e) when (attempt < maxAttempts && IsTransientSharingViolation(e))
                {
                    if (delay > 0) wait(delay);
                    delay = delay == 0 ? 0 : Math.Min(delay * 2, maxDelayMs);
                }
            }
        }

        public static string ReadAllTextShared(string path, Encoding encoding,
            IFileSystem fileSystem = null, Action<int> sleep = null)
        {
            var fs = fileSystem ?? Default;
            return RetryOnSharingViolation(() => fs.ReadAllTextShared(path, encoding), sleep);
        }

        public static byte[] ReadAllBytesShared(string path,
            IFileSystem fileSystem = null, Action<int> sleep = null)
        {
            var fs = fileSystem ?? Default;
            return RetryOnSharingViolation(() => fs.ReadAllBytesShared(path), sleep);
        }

        private sealed class PhysicalFileSystem : IFileSystem
        {
            private const FileShare SharedRead = FileShare.ReadWrite | FileShare.Delete;

            public bool Exists(string path) => File.Exists(path);

            public void CreateDirectory(string path) => Directory.CreateDirectory(path);

            public byte[] ReadAllBytesShared(string path)
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, SharedRead))
                using (var buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    return buffer.ToArray();
                }
            }

            public string ReadAllTextShared(string path, Encoding encoding)
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, SharedRead))
                using (var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true))
                    return reader.ReadToEnd();
            }

            public void WriteNew(string path, string content, Encoding encoding)
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, encoding))
                {
                    writer.Write(content);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }
            }

            public void Replace(string sourceFileName, string destinationFileName, string destinationBackupFileName) =>
                File.Replace(sourceFileName, destinationFileName, destinationBackupFileName);

            public void Move(string sourceFileName, string destFileName) =>
                File.Move(sourceFileName, destFileName);

            public void Delete(string path) => File.Delete(path);
        }
    }
}
