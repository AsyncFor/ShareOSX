#region License Information (GPL v3)

/*
    ShareX - A program that allows you to take screenshots and share any file type
    Copyright (c) 2007-2026 ShareX Team

    This program is free software; you can redistribute it and/or
    modify it under the terms of the GNU General Public License
    as published by the Free Software Foundation; either version 2
    of the License, or (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301, USA.

    Optionally you can also view the license at <http://www.gnu.org/licenses/>.
*/

#endregion License Information (GPL v3)

using Newtonsoft.Json.Linq;
using ShareX.HelpersLib;
using System;
using System.IO;

namespace ShareX
{
    public static partial class IntegrationHelpers
    {
        // Browsers only read these directories, and the file name has to match the "name" inside the manifest.
        private static readonly string ChromeNativeMessagingHostPath = GetNativeMessagingHostPath("Google/Chrome", "com.getsharex.sharex");
        private static readonly string FirefoxNativeMessagingHostPath = GetNativeMessagingHostPath("Mozilla", "ShareX");
        private static readonly string NativeMessagingHostExecutablePath = FileHelpers.GetAbsolutePath("ShareX_NativeMessagingHost");

        public static bool CheckShellContextMenuButton() => false;

        public static void CreateShellContextMenuButton(bool create) => ReportUnsupported(create);

        public static bool CheckEditShellContextMenuButton() => false;

        public static void CreateEditShellContextMenuButton(bool create) => ReportUnsupported(create);

        public static bool CheckPhotoEditorShellContextMenuButton() => false;

        public static void CreatePhotoEditorShellContextMenuButton(bool create) => ReportUnsupported(create);

        public static bool CheckCustomUploaderExtension() => false;

        public static void CreateCustomUploaderExtension(bool create) => ReportUnsupported(create);

        public static bool CheckImageEffectExtension() => false;

        public static void CreateImageEffectExtension(bool create) => ReportUnsupported(create);

        public static bool CheckSendToMenuButton() => false;

        public static bool CreateSendToMenuButton(bool create)
        {
            ReportUnsupported(create);
            return false;
        }

        private static void ReportUnsupported(bool create)
        {
            if (create)
            {
                DebugHelper.WriteLine("Shell integration is not supported on macOS.");
            }
        }

        public static bool CheckChromeExtensionSupport() => CheckNativeMessagingHost(ChromeNativeMessagingHostPath);

        public static void CreateChromeExtensionSupport(bool create)
        {
            try
            {
                if (create)
                {
                    RegisterNativeMessagingHost("host-manifest-chrome.json", ChromeNativeMessagingHostPath);
                }
                else
                {
                    UnregisterChromeExtensionSupport();
                }
            }
            catch (Exception e)
            {
                DebugHelper.WriteException(e);
            }
        }

        private static void UnregisterChromeExtensionSupport() => UnregisterNativeMessagingHost(ChromeNativeMessagingHostPath);

        public static bool CheckFirefoxAddonSupport() => CheckNativeMessagingHost(FirefoxNativeMessagingHostPath);

        public static void CreateFirefoxAddonSupport(bool create)
        {
            try
            {
                if (create)
                {
                    RegisterNativeMessagingHost("host-manifest-firefox.json", FirefoxNativeMessagingHostPath);
                }
                else
                {
                    UnregisterFirefoxAddonSupport();
                }
            }
            catch (Exception e)
            {
                DebugHelper.WriteException(e);
            }
        }

        private static void UnregisterFirefoxAddonSupport() => UnregisterNativeMessagingHost(FirefoxNativeMessagingHostPath);

        private static string GetNativeMessagingHostPath(string browser, string name)
        {
            // ApplicationData is ~/Library/Application Support on macOS.
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), browser, "NativeMessagingHosts", name + ".json");
        }

        private static bool CheckNativeMessagingHost(string manifestPath)
        {
            try
            {
                return File.Exists(manifestPath) && File.Exists(NativeMessagingHostExecutablePath) &&
                    (string)JObject.Parse(File.ReadAllText(manifestPath))["path"] == NativeMessagingHostExecutablePath;
            }
            catch (Exception e)
            {
                DebugHelper.WriteException(e);
            }

            return false;
        }

        private static void RegisterNativeMessagingHost(string templateFileName, string manifestPath)
        {
            JObject manifest = JObject.Parse(File.ReadAllText(FileHelpers.GetAbsolutePath(templateFileName)));
            manifest["path"] = NativeMessagingHostExecutablePath;

            Directory.CreateDirectory(Path.GetDirectoryName(manifestPath));
            File.WriteAllText(manifestPath, manifest.ToString());
        }

        private static void UnregisterNativeMessagingHost(string manifestPath)
        {
            try
            {
                // File.Delete throws when the directory is missing, which is the case for browsers that are not installed.
                if (File.Exists(manifestPath))
                {
                    File.Delete(manifestPath);
                }
            }
            catch (Exception e)
            {
                DebugHelper.WriteException(e);
            }
        }
    }
}
