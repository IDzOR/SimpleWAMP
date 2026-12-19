using System;
using System.IO;
using System.Linq;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class LocalizationTests
    {
        [Fact]
        public void PackagedLanguagesHaveTheSameNonemptyGuiKeys()
        {
            string[] ReadKeys(string lang) => File.ReadLines(Path.Combine(AppContext.BaseDirectory, "app", "settings", "lang", lang + ".ini"))
                .Where(line => line.Contains('='))
                .Select(line => { Assert.False(string.IsNullOrWhiteSpace(line.Split('=', 2)[1])); return line.Split('=', 2)[0]; })
                .OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToArray();
            var en = ReadKeys("en");
            Assert.Equal(en, ReadKeys("cs"));
            Assert.False(en.Contains("VersionLabel", StringComparer.OrdinalIgnoreCase));
            Assert.Equal(en.Length, en.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            foreach (var key in new[] { "General", "Settings", "About", "Theme", "Save", "CloseToTray", "UnicodeComponentFailure", "AnsiTemplate", "AnsiSettings", "DistinctPortsAtStartup", "ConfirmPort" })
                Assert.Contains(key, en);
        }

        [Theory]
        [InlineData("en", "Confirm port")]
        [InlineData("cs", "Potvrdit port")]
        public void PortConfirmNameMatchesTheLocalizedAction(string language, string expected)
        {
            Assert.Equal(expected, Localizer.Load(AppContext.BaseDirectory, language).Get("ConfirmPort"));
        }

        [Fact]
        public void AboutVersionSuffixIsNotLocalizedAndIncludesTwoSpaces()
        {
            Assert.Equal("  v0.4.0", LauncherVersion.AboutSuffix("0.4.0"));
            Assert.Equal("  v0.10.0-beta.12", LauncherVersion.AboutSuffix("0.10.0-beta.12"));
        }

        [Theory]
        [InlineData("cs")]
        [InlineData("en")]
        public void TrayLabelsHaveTheApprovedTextAndShortVariants(string lang)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, lang);
            string[] trayLabels = lang == "cs"
                ? new[] { "Spouštět v systémové liště", "Minimalizovat do systémové lišty", "Zavírat do systémové lišty" }
                : new[] { "Start in the system tray", "Minimize to the system tray", "Close to the system tray" };
            string[] trayKeys = { "StartMinimized", "MinimizeToTray", "CloseToTray" };
            for (int i = 0; i < trayKeys.Length; i++)
            {
                Assert.Equal(trayLabels[i], text.Get(trayKeys[i]));
                Assert.True(text.Get(trayKeys[i] + "Short").Length < trayLabels[i].Length);
            }
        }

        [Theory]
        [InlineData("cs", "Zavírání…")]
        [InlineData("en", "Closing…")]
        public void ClosingMessageHasTheApprovedText(string language, string expected)
        {
            Assert.Equal(expected, Localizer.Load(AppContext.BaseDirectory, language).Get("Closing"));
        }

        [Theory]
        [InlineData("en", "in Settings")]
        [InlineData("cs", "v Nastavení")]
        public void StartupPortConflictDirectsUserToIniInsteadOfUnavailableGui(string language, string guiAdvice)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, language);
            Assert.Contains("app/settings/simplewamp.ini", text.Get("DistinctPortsAtStartup"));
            Assert.DoesNotContain(guiAdvice, text.Get("DistinctPortsAtStartup"));
            Assert.Contains(guiAdvice, text.Get("DistinctPorts"));
        }

        [Fact]
        public void LanguageFallsBackPerKeyThenToBuiltInEnglishThenToKey()
        {
            using var pkg = new TempPackage();
            pkg.Write("app/settings/lang/en.ini", "[strings]\nStart=Custom start\nStop=Custom stop\n");
            pkg.Write("app/settings/lang/cs.ini", "[strings]\nStart=Spustit\nStop=\n");
            var cs = Localizer.Load(pkg.Folder, "CS");
            Assert.Equal("Spustit", cs.Get("Start"));
            Assert.Equal("Custom stop", cs.Get("Stop"));
            Assert.Equal("Exit", cs.Get("Exit"));
            Assert.Equal("Missing", cs.Get("Missing"));
            Assert.Equal("Custom start", Localizer.Load(pkg.Folder, "missing").Get("Start"));
            Assert.Equal("Custom start", Localizer.Load(pkg.Folder, "../other").Get("Start"));
        }

        [Fact]
        public void UnreadableLanguageAndMalformedFormatFallBack()
        {
            using var pkg = new TempPackage();
            pkg.Write("app/settings/lang/en.ini", "[strings]\nStart=Custom start\nPortConflict={999}\n");
            pkg.Write("app/settings/lang/cs.ini", "");
            System.IO.File.WriteAllBytes(pkg.PathFor("app/settings/lang/cs.ini"), new byte[] { 0xff, 0x80 });
            var cs = Localizer.Load(pkg.Folder, "cs");
            Assert.Equal("Custom start", cs.Get("Start"));
            Assert.Equal("Port 8080 is used by example.exe (PID 456). Change the port in Settings.", cs.PortConflict(8080, "example.exe", 456));
        }

        [Fact]
        public void PortConflictIncludesLocalizedOwnerAndPid()
        {
            var cs = Localizer.Load(AppContext.BaseDirectory, "cs");
            Assert.Equal("Port 8080 používá skype.exe (PID 1234). Změňte port v Nastavení.",
                cs.PortConflict(8080, "skype.exe", 1234));
            Assert.Equal("Port 8080 is used by skype.exe (PID 1234). Change the port in Settings.",
                Localizer.Load(AppContext.BaseDirectory, "en").PortConflict(8080, "skype.exe", 1234));
            Assert.Contains("8080", cs.PortConflict(8080, null, null));
            Assert.Contains("PID 1234", cs.PortConflict(8080, null, 1234));
        }

        [Theory]
        [InlineData("en", "Port 8081 is used by powershell.exe (PID 42)")]
        [InlineData("cs", "Port 8081 používá powershell.exe (PID 42)")]
        public void SavedAndLivePortConflictsShareCanonicalOwnerText(string language, string expected)
        {
            var text = Localizer.Load(AppContext.BaseDirectory, language);
            string Resolve(int pid)
            {
                Assert.Equal(42, pid);
                return "POWERshell.EXE";
            }
            var owner = PortConflictDetails.Resolve(8081, 42, Resolve);
            var candidate = new PortFieldCandidate("8081", 8080, 3307);
            var live = candidate.Decide(ServerStatus.Stopped,
                new PortProbeResult(PortProbeState.Occupied, owner.Pid, owner.Executable), null, text);
            Assert.Equal(FieldState.Busy, live.State);
            Assert.Equal(expected, owner.ShortText(text));
            Assert.Equal(owner.ShortText(text), live.Message);
        }

        [Fact]
        public void PortConflictShortOmitsSettingsSuffixForInlineCard()
        {
            var cs = Localizer.Load(AppContext.BaseDirectory, "cs");
            var en = Localizer.Load(AppContext.BaseDirectory, "en");
            Assert.Equal("Port 8080 používá skype.exe (PID 1234)", cs.PortConflictShort(8080, "skype.exe", 1234));
            Assert.Equal("Port 8080 is used by skype.exe (PID 1234)", en.PortConflictShort(8080, "skype.exe", 1234));
            Assert.Equal("Port 8080 používá neznámý proces (PID 77)", cs.PortConflictShort(8080, null, 77));
            Assert.Equal("Port 8080 není dostupný", cs.PortConflictShort(8080, null, null));
            Assert.Equal("Port 8080 is unavailable", en.PortConflictShort(8080, null, null));
        }
    }
}
