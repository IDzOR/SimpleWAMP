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
    }
}
