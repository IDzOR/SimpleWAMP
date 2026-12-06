using System;
using System.Globalization;

namespace SimpleWamp.Core
{
    // Single source of truth for the launcher's deterministic DPI scale factor (SPEC D-R3-9).
    public static class UiScale
    {
        public const string TestDpiEnvironmentVariable = "SIMPLEWAMP_TEST_DPI";
        private static readonly int[] AllowedTestDpi = { 100, 125, 150, 175, 200 };

        public static int? ParseTestDpi(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            int parsed;
            if (!int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parsed)) return null;
            for (int i = 0; i < AllowedTestDpi.Length; i++)
                if (AllowedTestDpi[i] == parsed) return parsed;
            return null;
        }

        public static double Resolve(int monitorDpi, int? testDpiPercent, double previewScale = 0)
        {
            if (previewScale > 0) return previewScale;
            if (testDpiPercent.HasValue) return testDpiPercent.Value / 100.0;
            int effectiveDpi = monitorDpi > 0 ? monitorDpi : 96;
            return effectiveDpi / 96.0;
        }

        public static int Pixels(int logicalUnits, double scale) => (int)Math.Round(logicalUnits * scale);

        // Pure window size computation using the target DPI's own non-client frame (from AdjustWindowRectExForDpi).
        public static void ComputeWindowSizeForDpi(int logicalClientWidth, int logicalClientHeight,
            int targetDpi, int? testDpiPercent, double previewScale,
            int frameWidthAtTargetDpi, int frameHeightAtTargetDpi,
            out int targetClientWidth, out int targetClientHeight,
            out int targetWindowWidth, out int targetWindowHeight)
        {
            double scale = Resolve(targetDpi, testDpiPercent, previewScale);
            targetClientWidth = Pixels(logicalClientWidth, scale);
            targetClientHeight = Pixels(logicalClientHeight, scale);
            targetWindowWidth = targetClientWidth + Math.Max(0, frameWidthAtTargetDpi);
            targetWindowHeight = targetClientHeight + Math.Max(0, frameHeightAtTargetDpi);
        }

        // Combines Windows' WM_DPICHANGED suggested RECT with the recomputed minimum window size at the new DPI.
        public static void ComputeDpiChangedBounds(int suggestedLeft, int suggestedTop, int suggestedWidth, int suggestedHeight,
            int minWindowWidth, int minWindowHeight,
            out int x, out int y, out int width, out int height)
        {
            x = suggestedLeft;
            y = suggestedTop;
            int safeMinW = Math.Max(0, minWindowWidth);
            int safeMinH = Math.Max(0, minWindowHeight);
            width = suggestedWidth > 0 ? Math.Max(suggestedWidth, safeMinW) : safeMinW;
            height = suggestedHeight > 0 ? Math.Max(suggestedHeight, safeMinH) : safeMinH;
        }

        // Verifies post-SetWindowPos ClientSize against target scaled client size (tolerancePx = 1).
        public static bool NeedsClientCorrection(int actualClientWidth, int actualClientHeight,
            int targetClientWidth, int targetClientHeight, int tolerancePx,
            out int correctedWidth, out int correctedHeight)
        {
            int tol = Math.Max(0, tolerancePx);
            bool shortW = actualClientWidth < targetClientWidth - tol;
            bool shortH = actualClientHeight < targetClientHeight - tol;
            correctedWidth = shortW ? targetClientWidth : actualClientWidth;
            correctedHeight = shortH ? targetClientHeight : actualClientHeight;
            return shortW || shortH;
        }
    }
}
