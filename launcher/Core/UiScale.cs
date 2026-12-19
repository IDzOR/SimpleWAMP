using System;
using System.Globalization;

namespace SimpleWamp.Core
{
    // Single source of truth for the launcher's deterministic DPI scale factor.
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

        // Total extra physical pixels per Logs row, with diminishing growth above 150%.
        public static int LogsRowExtraHeight(double scale)
        {
            if (double.IsNaN(scale) || scale <= 1) return 0;
            return (int)Math.Round(12 * Math.Min(scale - 1, 0.5) + 4 * Math.Min(Math.Max(scale - 1.5, 0), 1.5));
        }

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

        // Verifies post-SetWindowPos ClientSize against target scaled client size (including oversized clients).
        public static bool NeedsClientCorrection(int actualClientWidth, int actualClientHeight,
            int targetClientWidth, int targetClientHeight, int tolerancePx,
            out int correctedWidth, out int correctedHeight)
        {
            int tol = Math.Max(0, tolerancePx);
            bool wrongW = Math.Abs(actualClientWidth - targetClientWidth) > tol;
            bool wrongH = Math.Abs(actualClientHeight - targetClientHeight) > tol;
            correctedWidth = wrongW ? targetClientWidth : actualClientWidth;
            correctedHeight = wrongH ? targetClientHeight : actualClientHeight;
            return wrongW || wrongH;
        }
    }
}
