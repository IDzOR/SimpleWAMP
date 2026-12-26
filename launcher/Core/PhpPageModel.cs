using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimpleWamp.Core
{
    public enum PhpTileState { Available, Installed, Active, Unusable }
    public enum PhpAction { None, Download, Cancel, Use, AskDelete, Delete, Keep, Blocked }

    public sealed class PhpTile
    {
        internal PhpTile(string branch, PhpTileState state, bool supported)
        {
            Branch = branch;
            State = state;
            Supported = supported;
        }

        public string Branch { get; }
        public PhpTileState State { get; }
        public bool Supported { get; }
    }

    public sealed class PhpDetail
    {
        public string Title { get; internal set; }
        public string Note { get; internal set; }
        public bool Warning { get; internal set; }
        public bool Error { get; internal set; }
        public int? Progress { get; internal set; }
        public PhpAction Primary { get; internal set; }
        public PhpAction Secondary { get; internal set; }
    }

    // State of the PHP page without any drawing, so every combination can be tested.
    public sealed class PhpPageModel
    {
        private const int MaxOldTiles = 10;
        private IReadOnlyList<PhpInstallation> installed = Array.Empty<PhpInstallation>();
        private string selected;
        private string downloadError;
        private bool asking;
        private readonly Func<DateTime> today;

        public PhpPageModel(Func<DateTime> today = null) => this.today = today ?? (() => DateTime.Today);

        public string ActiveBranch { get; private set; }
        public bool HasOldPhpMyAdmin { get; private set; }
        public string DownloadingBranch { get; private set; }
        public int DownloadPercent { get; private set; }
        public string SelectedBranch => selected ?? ActiveBranch;

        public void Update(IReadOnlyList<PhpInstallation> all, string activeBranch, bool hasOldPhpMyAdmin)
        {
            installed = all;
            ActiveBranch = PhpInstallations.Select(all, activeBranch)?.Branch;
            HasOldPhpMyAdmin = hasOldPhpMyAdmin;
            if (selected != null && !Tiles().Any(tile => tile.Branch == selected)) selected = null;
        }

        public void Select(string branch)
        {
            selected = branch;
            asking = false;
            downloadError = null;
        }

        public void AskDelete(bool ask) => asking = ask;

        public void DownloadStarted(string branch)
        {
            DownloadingBranch = branch;
            DownloadPercent = 0;
            downloadError = null;
            asking = false;
        }

        // Returns true when the shown value changed.
        public bool DownloadProgress(long received, long total)
        {
            int percent = total <= 0 ? 0 : (int)Math.Min(100, received * 100 / total);
            if (percent == DownloadPercent) return false;
            DownloadPercent = percent;
            return true;
        }

        public void DownloadEnded(string error)
        {
            if (error != null) selected = DownloadingBranch;
            downloadError = error;
            DownloadingBranch = null;
        }

        public IReadOnlyList<PhpTile> Tiles()
        {
            var branches = PhpOffer.All.Select(offer => offer.Branch).ToList();
            var result = PhpOffer.All.Select(offer => new PhpTile(offer.Branch, State(offer.Branch), offer.SupportedOn(today()))).ToList();
            // A PHP outside the offer still gets its own tile while there is room for one.
            result.AddRange(installed.Where(php => php.Branch != null && !branches.Contains(php.Branch)).Select(php => php.Branch).Distinct()
                .Take(MaxOldTiles - result.Count(tile => !tile.Supported)).Select(branch => new PhpTile(branch, State(branch), false)));
            return result;
        }

        public PhpInstallation Installation(string branch) =>
            PhpInstallations.Selectable(installed).FirstOrDefault(php => php.Branch == branch) ?? installed.FirstOrDefault(php => php.Branch == branch);

        private PhpTileState State(string branch)
        {
            if (branch == ActiveBranch) return PhpTileState.Active;
            var php = Installation(branch);
            return php == null ? PhpTileState.Available : php.Usable ? PhpTileState.Installed : PhpTileState.Unusable;
        }

        public PhpDetail Detail(Localizer text)
        {
            var branch = SelectedBranch;
            if (branch == null) return new PhpDetail { Title = text.Get("PhpNone"), Note = text.Get("PhpNoneNote") };
            var offer = PhpOffer.All.FirstOrDefault(item => item.Branch == branch);
            var php = Installation(branch);
            if (DownloadingBranch == branch)
                return new PhpDetail
                {
                    Title = text.Format("PhpDownloading", branch, DownloadPercent), Progress = DownloadPercent, Primary = PhpAction.Cancel
                };
            if (downloadError != null)
                return new PhpDetail { Title = text.Format("PhpDownloadFailed", branch), Note = downloadError, Error = true, Primary = PhpAction.Download };
            if (asking && php != null)
                return new PhpDetail
                {
                    Title = text.Format("PhpDeleteQuestion", php.Version ?? branch), Note = text.Get("PhpDeleteNote"),
                    Primary = PhpAction.Delete, Secondary = PhpAction.Keep
                };

            var detail = new PhpDetail { Warning = offer?.SupportedOn(today()) != true, Note = Life(offer, text) };
            if (php == null)
            {
                bool admin = PhpMyAdminInstallations.NeedsOldSeries(branch) && !HasOldPhpMyAdmin;
                string size = (offer.Megabytes + (admin ? 6 : 0)).ToString("0", CultureInfo.InvariantCulture);
                detail.Title = text.Format(admin ? "PhpAvailableAdmin" : "PhpAvailable", branch, size);
                detail.Primary = PhpAction.Download;
                return detail;
            }
            if (!php.Usable)
            {
                detail.Title = text.Format("PhpUnusable", php.Version == null ? branch : php.VersionLabel, php.FolderName);
                detail.Note = Problem(php, text);
                detail.Warning = true;
                detail.Primary = PhpAction.AskDelete;
                return detail;
            }
            var hidden = PhpInstallations.Shadowed(installed).FirstOrDefault(other => other.Branch == branch);
            if (hidden != null)
            {
                detail.Note = text.Format("PhpDuplicate", hidden.Version, hidden.FolderName);
                detail.Warning = true;
            }
            bool active = branch == ActiveBranch;
            detail.Title = text.Format(active ? "PhpActive" : "PhpInstalled", php.VersionLabel);
            detail.Primary = active ? PhpAction.Blocked : PhpAction.Use;
            detail.Secondary = active ? PhpAction.None : PhpAction.AskDelete;
            return detail;
        }

        private string Life(PhpOffer offer, Localizer text)
        {
            if (offer == null) return text.Get("PhpUntested");
            if (!offer.SupportedOn(today())) return text.Get("PhpNoSupport");
            var until = DateTime.ParseExact(offer.SupportedUntil, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            return text.Format("PhpSupportedUntil", until.Month, until.Year);
        }

        public static string Problem(PhpInstallation php, Localizer text)
        {
            switch (php.Problem)
            {
                case PhpProblem.Not64Bit: return text.Get("PhpNot64Bit");
                case PhpProblem.NotThreadSafe: return text.Get("PhpNotThreadSafe");
                case PhpProblem.Nested: return text.Format("PhpNested", php.Detail);
                case PhpProblem.MissingRuntime: return text.Format("PhpMissingRuntime", php.Detail);
                default: return text.Format("PhpIncomplete", php.Detail);
            }
        }
    }
}
