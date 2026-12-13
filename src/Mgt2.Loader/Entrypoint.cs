#nullable enable

using System;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Doorstop
{
    public static class Entrypoint
    {
        public static void Start()
        {
            string? root = Environment.GetEnvironmentVariable("MGT2_LOADER_DIR");
            if (string.IsNullOrWhiteSpace(root) && Path.DirectorySeparatorChar == '\\')
            {
                // Windows and Proton use the per-game Doorstop configuration.
                string? core = Path.GetDirectoryName(typeof(Entrypoint).Assembly.Location);
                if (string.IsNullOrEmpty(core))
                    core = Path.GetDirectoryName(Environment.GetEnvironmentVariable("DOORSTOP_INVOKE_DLL_PATH"));
                if (string.Equals(Path.GetFileName(core), "core", StringComparison.OrdinalIgnoreCase))
                    root = Path.GetDirectoryName(core);
            }
            if (string.IsNullOrWhiteSpace(root))
                return;

            try
            {
                StartManaged(root!);
            }
            catch (Exception error)
            {
                try { File.AppendAllText(Path.Combine(root!, "bootstrap-error.log"), error + Environment.NewLine); }
                catch (Exception) { /* Bootstrap must not abort the player. */ }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StartManaged(string root)
        {
            var host = new Mgt2.Loader.ModHost(root);
            host.Log("Doorstop bootstrap, Unity Mono process " + IntPtr.Size * 8 + "-bit.");
            SceneManager.sceneLoaded += host.SceneLoaded;
            Application.quitting += host.Shutdown;
        }
    }
}
