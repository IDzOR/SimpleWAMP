using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    internal interface IFolderPicker
    {
        // Returns an absolute directory, null on cancel, or an empty path for a selection error.
        string Pick(IWin32Window owner, string title, string initialFolder);
    }

    internal sealed class NativeFolderPicker : IFolderPicker
    {
        private const uint FosPickFolders = 0x20;
        private const uint FosForceFileSystem = 0x40;
        private const uint FosPathMustExist = 0x800;
        private const uint SigdnFileSysPath = 0x80058000;
        private const int Cancelled = unchecked((int)0x800704C7);
        private readonly Action<string> log;

        internal NativeFolderPicker(Action<string> log) => this.log = log;

        public string Pick(IWin32Window owner, string title, string initialFolder) => FolderPickerFlow.Pick(
            () => new NativeSession(owner, title, initialFolder),
            () => PickLegacy(owner, title, initialFolder),
            (message, error) => log?.Invoke($"{message} (0x{error.HResult:X8}): {error.Message}"));

        private static string PickLegacy(IWin32Window owner, string title, string initialFolder)
        {
            using (var picker = new FolderBrowserDialog { Description = title, SelectedPath = initialFolder })
                return picker.ShowDialog(owner) == DialogResult.OK ? picker.SelectedPath : null;
        }

        private sealed class NativeSession : IFolderPickSession
        {
            private readonly IWin32Window owner;
            private readonly string title, initialFolder;
            private readonly IFileOpenDialog dialog;

            internal NativeSession(IWin32Window owner, string title, string initialFolder)
            {
                this.owner = owner;
                this.title = title;
                this.initialFolder = initialFolder;
                object instance = new FileOpenDialog();
                try { dialog = (IFileOpenDialog)instance; }
                catch
                {
                    Marshal.ReleaseComObject(instance);
                    throw;
                }
            }

            public void Configure()
            {
                dialog.GetOptions(out uint defaults);
                dialog.SetOptions(defaults | FosPickFolders | FosForceFileSystem | FosPathMustExist);
                dialog.SetTitle(title);
            }

            public void SetInitialFolder()
            {
                if (string.IsNullOrEmpty(initialFolder)) return;
                IShellItem initial = null;
                try
                {
                    Guid iid = typeof(IShellItem).GUID;
                    SHCreateItemFromParsingName(initialFolder, IntPtr.Zero, ref iid, out initial);
                    // SetFolder, not SetDefaultFolder: the current WebRoot wins over the shell's MRU.
                    dialog.SetFolder(initial);
                }
                finally { if (initial != null) Marshal.ReleaseComObject(initial); }
            }

            public bool Show()
            {
                int hr = dialog.Show(owner?.Handle ?? IntPtr.Zero);
                if (hr == Cancelled) return false;
                Marshal.ThrowExceptionForHR(hr);
                return true;
            }

            public string ReadSelection()
            {
                IShellItem result = null;
                try
                {
                    dialog.GetResult(out result);
                    result.GetDisplayName(SigdnFileSysPath, out string path);
                    return path;
                }
                finally { if (result != null) Marshal.ReleaseComObject(result); }
            }

            public void Dispose() => Marshal.ReleaseComObject(dialog);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName([MarshalAs(UnmanagedType.LPWStr)] string path,
            IntPtr bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialog { }

        // COM vtable prefix: IModalWindow.Show followed by IFileDialog methods in SDK order.
        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr filterSpecs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint displayNameType, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }
    }
}
