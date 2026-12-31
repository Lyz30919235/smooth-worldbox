using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;

namespace SmoothWorldBox.UI
{
    public static class GuideLauncher
    {
        public const string GuideFileName = "guide.html";

        private static string _modFolderPath;

        public static void Initialize(string modFolderPath)
        {
            _modFolderPath = modFolderPath;
        }

        public static bool TryGetGuidePath(out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrEmpty(_modFolderPath))
            {
                return false;
            }

            string candidate = Path.Combine(_modFolderPath, GuideFileName);
            if (!File.Exists(candidate))
            {
                return false;
            }

            fullPath = Path.GetFullPath(candidate);
            return true;
        }

        public static bool OpenUserGuide(out string statusZh, out string statusEn)
        {
            try
            {
                if (!TryGetGuidePath(out string fullPath))
                {
                    statusZh = $"未找到 {GuideFileName}，请检查模组目录文件是否完整。";
                    statusEn = $"Could not find {GuideFileName} inside the mod folder.";
                    SmoothWorldBoxMod.LogWarning($"[GuideLauncher] {statusEn}");
                    return false;
                }

                string uri = new Uri(fullPath).AbsoluteUri;
                try
                {
                    Application.OpenURL(uri);
                }
                catch
                {
                    Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
                }

                statusZh = "已在浏览器中打开使用说明页面。";
                statusEn = "Opened user guide in your browser.";
                SmoothWorldBoxMod.LogInfo($"[GuideLauncher] Opened {GuideFileName} in system browser.");
                return true;
            }
            catch (Exception ex)
            {
                statusZh = $"打开浏览器失败：{ex.Message}";
                statusEn = $"Failed to open browser: {ex.Message}";
                SmoothWorldBoxMod.LogWarning($"[GuideLauncher] Failed to open user guide: {ex.Message}");
                return false;
            }
        }
    }
}
