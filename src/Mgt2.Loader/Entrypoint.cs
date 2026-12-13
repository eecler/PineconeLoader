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
            string root = Environment.GetEnvironmentVariable("MGT2_LOADER_DIR");
            if (string.IsNullOrWhiteSpace(root))
                return;

            try
            {
                StartManaged(root);
            }
            catch (Exception error)
            {
                try { File.AppendAllText(Path.Combine(root, "bootstrap-error.log"), error + Environment.NewLine); }
                catch (IOException) { }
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
