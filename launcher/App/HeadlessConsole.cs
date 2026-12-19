using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SimpleWamp.App
{
    internal static class HeadlessConsole
    {
        private const int StdOut = -11, StdErr = -12;
        private const int AlreadyAttached = 5;

        internal static void Open()
        {
            var output = GetStdHandle(StdOut);
            var error = GetStdHandle(StdErr);
            bool redirectedOutput = IsRedirected(output), redirectedError = IsRedirected(error);
            if (!AttachConsole(uint.MaxValue) && Marshal.GetLastWin32Error() != AlreadyAttached && !redirectedOutput)
                AllocConsole();
            // AttachConsole can replace standard handles; preserve explicit file/pipe redirection.
            if (redirectedOutput) SetStdHandle(StdOut, output);
            if (redirectedError) SetStdHandle(StdErr, error);
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), Console.OutputEncoding) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError(), Console.OutputEncoding) { AutoFlush = true });
        }

        private static bool IsRedirected(IntPtr handle)
        {
            uint type = GetFileType(handle);
            return type == 1 || type == 3; // FILE_TYPE_DISK or FILE_TYPE_PIPE
        }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(uint processId);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AllocConsole();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GetStdHandle(int standardHandle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetStdHandle(int standardHandle, IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint GetFileType(IntPtr handle);
    }
}
