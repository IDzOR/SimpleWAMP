using System;

namespace SimpleWamp.Core
{
    public interface IFolderPickSession : IDisposable
    {
        void Configure();
        void SetInitialFolder();
        bool Show(); // false means the user cancelled, not a dialog failure.
        string ReadSelection();
    }

    public static class FolderPickerFlow
    {
        // null means cancel; an empty selection follows the caller's ordinary invalid-path handling.
        public static string Pick(Func<IFolderPickSession> open, Func<string> legacyPick, Action<string, Exception> log)
        {
            IFolderPickSession dialog;
            try { dialog = open(); }
            catch (Exception e)
            {
                log("Modern folder picker unavailable. Using the legacy dialog", e);
                return legacyPick();
            }

            using (dialog)
            {
                try { dialog.Configure(); }
                catch (Exception e)
                {
                    log("Could not configure the modern folder picker", e);
                    return string.Empty;
                }

                try { dialog.SetInitialFolder(); }
                catch (Exception e) { log("Could not set the initial folder. Opening the picker without it", e); }

                bool? accepted;
                try { accepted = dialog.Show(); }
                catch (Exception e)
                {
                    log("Could not show the modern folder picker. Using the legacy dialog", e);
                    accepted = null;
                }

                if (accepted == false) return null;
                if (accepted == true)
                {
                    try { return dialog.ReadSelection() ?? string.Empty; }
                    catch (Exception e)
                    {
                        log("Could not read the selected folder", e);
                        return string.Empty;
                    }
                }
            }

            return legacyPick();
        }
    }
}
