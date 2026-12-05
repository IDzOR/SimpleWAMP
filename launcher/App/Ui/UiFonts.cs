using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;
using SimpleWamp.Core;

namespace SimpleWamp.App.Ui
{
    // Defensive Font factory and lifecycle helper.
    // Invariants:
    // 1. Every returned Font is freshly created and owned by exactly one caller (never a shared singleton like SystemFonts.DefaultFont).
    // 2. Controls never dispose a Font before assigning the replacement; when the requested spec is unchanged,
    //    the existing live Font is kept so WinForms Control.set_Font value-equality (Font.Equals) can never leave a disposed Font attached.
    // 3. Family resolution checks InstalledFontCollection (preferences -> Segoe UI -> Arial -> SystemFonts.DefaultFont), sizePx >= 1.
    internal static class UiFonts
    {
        private static readonly string[] InstalledFamilyNames = LoadInstalledFamilies();

        private static string[] LoadInstalledFamilies()
        {
            try
            {
                using (var collection = new InstalledFontCollection())
                {
                    var families = collection.Families;
                    var names = new string[families.Length];
                    for (int i = 0; i < families.Length; i++) names[i] = families[i].Name;
                    return names;
                }
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        internal static Font Create(IEnumerable<string> familyPreferences, float sizePx, FontStyle style = FontStyle.Regular)
        {
            float clamped = UiFontPolicy.ClampSizePx(sizePx);
            var candidates = UiFontPolicy.BuildInstalledCandidates(familyPreferences, InstalledFamilyNames);
            foreach (var name in candidates)
            {
                var created = TryCreateFamilyFont(name, clamped, style);
                if (created != null) return created;
            }
            // Ultimate fallback: construct a brand-new caller-owned Font from SystemFonts.DefaultFont's family.
            var defaultFont = SystemFonts.DefaultFont;
            var fallback = TryCreateFromFamily(defaultFont.FontFamily, clamped, style);
            if (fallback != null) return fallback;
            return (Font)defaultFont.Clone();
        }

        internal static Font CreateScaled(float pxAt100, double scale, FontStyle style = FontStyle.Regular)
        {
            float px = Math.Max(8f, UiFontPolicy.ScaleSizePx(pxAt100, scale));
            return Create(UiFontPolicy.DefaultFamilyPreferences, px, style);
        }

        // Safely updates an owned Font assigned to target.Font (e.g., TextBox, Button, CheckBox, ComboBox, Label).
        // Skips recreation when spec matches so Control.set_Font's Font.Equals shortcut can never retain a disposed Font.
        internal static void Replace(ref Font field, Control target, float pxAt100, double scale, FontStyle style = FontStyle.Regular)
        {
            float px = Math.Max(8f, UiFontPolicy.ScaleSizePx(pxAt100, scale));
            if (MatchesLiveFont(field, px, style))
            {
                if (target != null && !ReferenceEquals(target.Font, field)) target.Font = field;
                return;
            }
            var next = Create(UiFontPolicy.DefaultFamilyPreferences, px, style);
            var previous = field;
            field = next;
            if (target != null)
            {
                target.Font = next;
                if (previous != null && ReferenceEquals(target.Font, previous))
                {
                    // WinForms Control.set_Font kept 'previous' because next.Equals(previous) was true; keep it live.
                    field = previous;
                    next.Dispose();
                    return;
                }
            }
            previous?.Dispose();
        }

        // Safely updates a paint-only owned Font (never attached to Control.Font).
        internal static void ReplaceOwned(ref Font field, float pxAt100, double scale, FontStyle style = FontStyle.Regular)
        {
            float px = Math.Max(8f, UiFontPolicy.ScaleSizePx(pxAt100, scale));
            if (MatchesLiveFont(field, px, style)) return;
            var next = Create(UiFontPolicy.DefaultFamilyPreferences, px, style);
            var previous = field;
            field = next;
            previous?.Dispose();
        }

        internal static void DisposeOwned(ref Font field)
        {
            var current = field;
            field = null;
            current?.Dispose();
        }

        private static bool MatchesLiveFont(Font font, float sizePx, FontStyle style)
        {
            if (font == null) return false;
            try
            {
                // Reading Height touches the native GDI+ handle (unlike Size/Unit/Style metadata), rejecting disposed Fonts.
                if (font.Height <= 0) return false;
                return font.Unit == GraphicsUnit.Pixel && font.Style == style && Math.Abs(font.Size - sizePx) < 0.01f;
            }
            catch (ArgumentException) { return false; }
            catch (ObjectDisposedException) { return false; }
        }

        private static Font TryCreateFamilyFont(string familyName, float sizePx, FontStyle style)
        {
            try
            {
                using (var family = new FontFamily(familyName))
                    return TryCreateFromFamily(family, sizePx, style);
            }
            catch (ArgumentException) { return null; }
        }

        private static Font TryCreateFromFamily(FontFamily family, float sizePx, FontStyle style)
        {
            try
            {
                FontStyle effective = family.IsStyleAvailable(style) ? style
                    : family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular
                    : style;
                return new Font(family, sizePx, effective, GraphicsUnit.Pixel);
            }
            catch (ArgumentException) { return null; }
        }
    }
}
