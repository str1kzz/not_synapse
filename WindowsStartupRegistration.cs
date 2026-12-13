using System;
using System.IO;
using Microsoft.Win32;

namespace BarracudaOverlay
{
    internal sealed class WindowsStartupRegistration
    {
        private readonly string keyPath;
        private readonly string valueName;

        internal WindowsStartupRegistration(string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run",
            string valueName = "Peripheral Battery Overlay")
        {
            this.keyPath = keyPath;
            this.valueName = valueName;
        }

        internal string Read()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath))
                return key == null ? null : ReadValue(key);
        }

        internal bool TrySave(string previous, string command)
        {
            if (command != null && command.Length > 260)
                throw new ArgumentException("The Windows startup command exceeds 260 characters.", "command");

            using (RegistryKey key = command == null
                ? Registry.CurrentUser.OpenSubKey(keyPath, true)
                : Registry.CurrentUser.CreateSubKey(keyPath))
            {
                if (key == null)
                    return previous == null;

                string actual = ReadValue(key);
                if (!String.Equals(actual, previous, StringComparison.Ordinal))
                    return false;

                if (command == null)
                    key.DeleteValue(valueName, false);
                else
                    key.SetValue(valueName, command, RegistryValueKind.String);
                return true;
            }
        }

        private string ReadValue(RegistryKey key)
        {
            object value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value != null && !(value is string))
                throw new IOException("The Windows startup value is not a string.");
            return (string)value;
        }
    }
}
