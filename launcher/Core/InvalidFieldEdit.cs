using System;

namespace SimpleWamp.Core
{
    public readonly struct InvalidFieldEdit
    {
        public SettingsStatusKind Kind { get; }
        public string Message { get; }
        public string RestoredValue { get; }

        private InvalidFieldEdit(SettingsStatusKind kind, string message, string restoredValue)
        {
            Kind = kind;
            Message = message;
            RestoredValue = restoredValue;
        }

        public static InvalidFieldEdit Decide(bool leavingField, string savedValue, string error, Func<string, string> formatRevert) =>
            leavingField ? new InvalidFieldEdit(SettingsStatusKind.Reverted, formatRevert(savedValue), savedValue)
                : new InvalidFieldEdit(SettingsStatusKind.Invalid, error, null);
    }
}
