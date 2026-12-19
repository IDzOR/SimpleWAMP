using System;
using System.Collections.Generic;

namespace SimpleWamp.Core
{
    // Pure portable font selection and size-clamping rules used by SimpleWamp.App.Ui.UiFonts.
    public static class UiFontPolicy
    {
        public const float MinSizePx = 1f;
        public const float MaxSizePx = 256f;

        public static readonly string[] DefaultFamilyPreferences =
        {
            "Segoe UI Variable Text",
            "Segoe UI Variable",
            "Segoe UI"
        };

        public static readonly string[] FallbackFamilies =
        {
            "Segoe UI",
            "Arial"
        };

        public static float ClampSizePx(float sizePx)
        {
            if (float.IsNaN(sizePx) || float.IsInfinity(sizePx) || sizePx < MinSizePx) return MinSizePx;
            if (sizePx > MaxSizePx) return MaxSizePx;
            return sizePx;
        }

        public static float ScaleSizePx(float pxAt100, double scale)
        {
            if (float.IsNaN(pxAt100) || float.IsInfinity(pxAt100) || pxAt100 <= 0f) return MinSizePx;
            if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0.0) return ClampSizePx(pxAt100);
            return ClampSizePx((float)Math.Round(pxAt100 * scale));
        }

        public static float ScaleSizePxForDpi(float pxAt100, int dpi) =>
            ScaleSizePx(pxAt100, UiScale.Resolve(dpi, null));

        public static float TrayMenuSizePx(float pxAt100, int cursorMonitorDpi, double previewScale) =>
            previewScale > 0 ? ScaleSizePx(pxAt100, previewScale) : ScaleSizePxForDpi(pxAt100, cursorMonitorDpi);

        // Returns the first installed family from preferences -> Segoe UI -> Arial, or null to use SystemFonts.DefaultFont.
        public static string SelectFamily(IEnumerable<string> familyPreferences, IEnumerable<string> installedFamilies)
        {
            var installed = BuildInstalledSet(installedFamilies);
            if (installed.Count == 0) return null;
            foreach (var candidate in BuildCandidateOrder(familyPreferences))
            {
                if (installed.TryGetValue(candidate, out var canonical))
                    return canonical;
            }
            return null;
        }

        // Returns an ordered, deduplicated list of installed families to try (preferences -> Segoe UI -> Arial).
        public static IReadOnlyList<string> BuildInstalledCandidates(IEnumerable<string> familyPreferences, IEnumerable<string> installedFamilies)
        {
            var installed = BuildInstalledSet(installedFamilies);
            var result = new List<string>();
            if (installed.Count == 0) return result;
            foreach (var candidate in BuildCandidateOrder(familyPreferences))
            {
                if (installed.TryGetValue(candidate, out var canonical) && !ContainsIgnoreCase(result, canonical))
                    result.Add(canonical);
            }
            return result;
        }

        private static IEnumerable<string> BuildCandidateOrder(IEnumerable<string> preferences)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (preferences != null)
            {
                foreach (var raw in preferences)
                {
                    var name = raw?.Trim();
                    if (!string.IsNullOrEmpty(name) && seen.Add(name)) yield return name;
                }
            }
            foreach (var fallback in FallbackFamilies)
            {
                if (seen.Add(fallback)) yield return fallback;
            }
        }

        private static Dictionary<string, string> BuildInstalledSet(IEnumerable<string> installedFamilies)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (installedFamilies == null) return map;
            foreach (var raw in installedFamilies)
            {
                var name = raw?.Trim();
                if (!string.IsNullOrEmpty(name) && !map.ContainsKey(name)) map[name] = name;
            }
            return map;
        }

        private static bool ContainsIgnoreCase(List<string> items, string value)
        {
            for (int i = 0; i < items.Count; i++)
                if (string.Equals(items[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
