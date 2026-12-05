namespace SimpleWamp.Core
{
    public static class ThemePreference
    {
        public static bool IsDark(string mode, object appsUseLightTheme) => mode == "dark" ||
            (mode == "system" && appsUseLightTheme is int preference && preference == 0);
    }
}
