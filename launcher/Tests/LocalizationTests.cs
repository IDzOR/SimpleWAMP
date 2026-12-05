using System;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class LocalizationTests
    {
        [Fact]
        public void LanguageFallsBackPerKeyThenToBuiltInEnglishThenToKey()
        {
            using var pkg = new TempPackage();
            pkg.Write("lang/en.ini", "[strings]\nStart=Custom start\nStop=Custom stop\n");
            pkg.Write("lang/cs.ini", "[strings]\nStart=Spustit\nStop=\n");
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
            pkg.Write("lang/en.ini", "[strings]\nStart=Custom start\nPortConflict={999}\n");
            pkg.Write("lang/cs.ini", "");
            System.IO.File.WriteAllBytes(pkg.PathFor("lang/cs.ini"), new byte[] { 0xff, 0x80 });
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
    }
}
