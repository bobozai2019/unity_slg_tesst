using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Sanguo.Platform
{
    public static class WindowsQuitGuard
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private static bool installed;
        [DllImport("SanguoWindowGuard", CallingConvention = CallingConvention.Cdecl)]
        private static extern int SanguoGuardInstall();
        [DllImport("SanguoWindowGuard", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern void SanguoGuardSetEvidencePath(string path);
        [DllImport("SanguoWindowGuard", CallingConvention = CallingConvention.Cdecl)]
        private static extern void SanguoGuardBeginShutdown();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            try
            {
                installed = SanguoGuardInstall() == 1;
                if (!installed) Debug.LogError("Windows quit guard could not bind the player window");
            }
            catch (Exception failure)
            {
                Debug.LogException(failure);
            }
            Application.quitting -= BeginShutdown;
            Application.quitting += BeginShutdown;
        }

        private static void BeginShutdown()
        {
            installed = SanguoGuardInstall() == 1;
            if (installed) SanguoGuardBeginShutdown();
        }
#endif
        public static bool PrepareForQuit(string evidenceDirectory)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            installed = SanguoGuardInstall() == 1;
            if (!installed) return false;
            if (!string.IsNullOrEmpty(evidenceDirectory))
                SanguoGuardSetEvidencePath(Path.Combine(evidenceDirectory, "windows-quit-guard.json"));
            BeginShutdown();
#endif
            return true;
        }
    }
}
