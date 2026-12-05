using System;
using System.Linq;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    // Do not attribute port conflicts, file permissions, or wrong credentials to the package path.
    internal sealed class ComponentFailure : Exception
    {
        internal string Component { get; }

        internal ComponentFailure(string component, string message, Exception inner = null) : base(message, inner)
        {
            Component = component;
        }

        internal static string Describe(Exception error, string folder, LauncherSettings settings, Localizer text)
        {
            if (error is ComponentFailure component && (folder.Any(NonAscii) ||
                (settings != null && Configuration.ResolveRoot(folder, settings.RootDirectory).Any(NonAscii))))
                return text.Format("UnicodeComponentFailure", component.Component, component.Message);
            return Configuration.IsIoError(error) ? text.Format("FileOperationFailed", error.Message) : error.Message;
        }

        private static bool NonAscii(char ch) => ch > 127;
    }
}
