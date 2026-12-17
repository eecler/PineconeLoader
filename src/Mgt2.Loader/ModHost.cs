#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Mgt2.Api;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mgt2.Loader
{
    internal sealed class ModHost
    {
        internal const string AssemblySha256 = "0e47b4877c5a75bc990a87b22a463edbef60a35f08ecd38179b7645f6ff83efa";
        private readonly string root;
        private readonly string settingsPath;
        private readonly string startupMarker;
        private readonly object logLock = new object();
        private readonly List<ModInfo> mods = new List<ModInfo>();
        private readonly List<ModInfo> active = new List<ModInfo>();
        private readonly LoaderSettings settings;
        private Dictionary<string, ModInfo> unique = new Dictionary<string, ModInfo>(StringComparer.Ordinal);
        private GameContent? content;
        private bool initialized;
        private bool attemptedHooks;
        private bool startupSafeMode;
        private bool restarting;
        private readonly bool recoveredStartup;

        internal SharedState RemoteState { get; } = new();
        private IEnumerable<ModInfo> SharedMods => active.Where(m =>
            m.Instance != null && m.Manifest!.Mode == ModMode.Synchronized);

        internal void Command(string id, int company, string command)
        {
            if (!Game.IsWorldReady || (Game.IsMultiplayer && !Game.IsHost)) return;
            var mod = SharedMods.FirstOrDefault(m => m.Id == id);
            if (mod == null) return;
            try { mod.Instance!.OnCommand(company, command); }
            catch (Exception error) { Failure(mod, "OnCommand", error); }
        }

        internal void RestoreSharedState(bool loading)
        {
            foreach (var mod in SharedMods)
            {
                if (Game.IsHost) Multiplayer.Publish(mod.Id, mod.Context!.GetSaveData(), loading);
                else RemoteState.Apply(mod.Id, SaveData);
            }
        }

        internal void ReceiveSharedState(string id, string? json, bool loading)
        {
            var mod = SharedMods.FirstOrDefault(m => m.Id == id)
                ?? throw new InvalidDataException("Unknown shared mod ID.");
            RemoteState.Receive(id, json);
            // MGT2 restores the host first. Never dispatch a snapshot into the old client world.
            if (loading) Game.SuspendWorld();
            if (!Game.IsWorldReady) return;
            RemoteState.Apply(id, SaveData);
            try { mod.Instance!.OnSharedStateChanged(json); }
            catch (Exception error) { Failure(mod, "OnSharedStateChanged", error); }
        }

        internal GameHooks Game { get; }
        internal Dictionary<string, string> SaveData { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
        public string LogPath { get; }
        public IReadOnlyList<ModInfo> Mods => mods;
        public bool SafeMode => settings.SafeMode;
        public bool RestartRequired { get; private set; }

        internal ModHost(string root)
        {
            this.root = Path.GetFullPath(root);
            Directory.CreateDirectory(this.root);
            LogPath = Path.Combine(this.root, "loader.log");
            settingsPath = Path.Combine(this.root, "config.json");
            startupMarker = Path.Combine(this.root, "loading-mods.pending");
            recoveredStartup = File.Exists(startupMarker);
            settings = ReadSettings();
            if (recoveredStartup)
            {
                settings.SafeMode = true;
                SaveSettings();
            }
            startupSafeMode = settings.SafeMode || Environment.GetCommandLineArgs().Contains("--mgt2-safe-mode")
                || Environment.GetEnvironmentVariable("MGT2_SAFE_MODE") == "1";
            Game = new GameHooks(this);
        }

        internal void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Log("Scene " + scene.name + ", data " + Application.persistentDataPath);
            if (attemptedHooks)
                return;
            bool windows = Application.platform == RuntimePlatform.WindowsPlayer;
            // The Windows depot has its own managed build. Wait for the serialized
            // version to become available before patching any of its methods.
            if (windows && scene.name != "scene01")
                return;
            attemptedHooks = true;
            Harmony? harmony = null;
            try
            {
                using var stream = File.OpenRead(typeof(mainScript).Assembly.Location);
                using var sha = SHA256.Create();
                string fingerprint = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (windows)
                {
                    var main = GameObject.FindWithTag("Main")?.GetComponent<mainScript>();
                    if (Application.unityVersion != "2022.3.2f1" || main?.buildVersion != "BUILD REL-2025.04.08A")
                        throw new NotSupportedException("Unsupported Windows game or Unity version.");
                    Log("Experimental Windows/Proton adapter. Assembly-CSharp SHA-256 " + fingerprint);
                }
                else if (fingerprint != AssemblySha256)
                    throw new NotSupportedException("Unsupported Assembly-CSharp SHA-256 " + fingerprint + ".");
                var testProfile = Environment.GetEnvironmentVariable("MGT2_TEST_PROFILE");
                if (!string.IsNullOrWhiteSpace(testProfile) &&
                    !Path.GetFullPath(Application.persistentDataPath).StartsWith(
                        Path.GetFullPath(testProfile).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException("Unity did not use the requested test profile.");
                harmony = new Harmony("mgt2.loader");
                Game.Install(harmony);
                content = new GameContent(harmony, message => Log("[content] " + message));
                content.Install();
                Multiplayer.Install(this, harmony);
                Log("Runtime hooks installed.");
            }
            catch (Exception error)
            {
                Log("Hooks unavailable. Game continues without the loader. " + error);
                try { harmony?.UnpatchAll(harmony.Id); }
                catch (Exception cleanup) { Log("Hook cleanup failed. " + cleanup); }
                content = null;
                if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MGT2_TEST_PROFILE")))
                    Application.Quit(2);
            }
        }

        internal void OpenMenu(Menu_Start menu, mainScript game)
        {
            Game.Bind(game);
            Initialize(game);
            try
            {
                ModsMenu.Attach(menu, this);
                Log("Mods menu attached. " + game.buildVersion);
            }
            catch (Exception error) { Log("Mods menu unavailable. " + error); }
        }

        internal void Initialize(mainScript game)
        {
            if (initialized)
                return;
            initialized = true;
            Game.Bind(game);
            try
            {
                Discover(game.buildVersion);
                if (startupSafeMode)
                {
                    foreach (var mod in mods.Where(mod => mod.Status == "Discovered"))
                        mod.Status = "Safe mode";
                    Log(recoveredStartup ? "Safe mode after interrupted initialization." : "Safe mode enabled.");
                }
                else
                {
                    File.WriteAllText(startupMarker, DateTime.UtcNow.ToString("O"));
                    foreach (var mod in ResolveLoadOrder())
                        Load(mod);
                }
            }
            catch (Exception error) { Log("Loader initialization failed. " + error); }
            finally
            {
                try { File.Delete(startupMarker); }
                catch (IOException error) { Log("Could not clear startup marker. " + error.Message); }
            }
        }

        internal void Log(string message)
        {
            try
            {
                lock (logLock)
                    File.AppendAllText(LogPath, $"[{DateTime.UtcNow:O}] {message}{Environment.NewLine}");
            }
            catch (IOException error) { UnityEngine.Debug.LogWarning("[MGT2] " + error.Message); }
            catch (UnauthorizedAccessException error) { UnityEngine.Debug.LogWarning("[MGT2] " + error.Message); }
        }

        private LoaderSettings ReadSettings()
        {
            if (!File.Exists(settingsPath))
                return new LoaderSettings();
            try
            {
                var result = JsonConvert.DeserializeObject<LoaderSettings>(File.ReadAllText(settingsPath),
                    new JsonSerializerSettings { MaxDepth = 12 });
                if (result?.Disabled == null || result.Values == null)
                    throw new InvalidDataException("Invalid loader settings.");
                return result;
            }
            catch (Exception error)
            {
                Log("Configuration unreadable; using safe mode. " + error.Message);
                return new LoaderSettings { SafeMode = true };
            }
        }

        private void SaveSettings()
        {
            string temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonConvert.SerializeObject(settings, Formatting.Indented));
                if (File.Exists(settingsPath))
                    File.Replace(temporary, settingsPath, null);
                else
                    File.Move(temporary, settingsPath);
            }
            finally { File.Delete(temporary); }
        }

        public bool IsEnabled(string id) => ModManifest.ValidId(id) && !settings.Disabled.Contains(id);

        public void SetEnabled(string id, bool enabled)
        {
            if (!unique.ContainsKey(id) || IsEnabled(id) == enabled)
                return;
            if (enabled) settings.Disabled.Remove(id);
            else settings.Disabled.Add(id);
            try { SaveSettings(); }
            catch
            {
                if (enabled) settings.Disabled.Add(id);
                else settings.Disabled.Remove(id);
                throw;
            }
            RestartRequired = true;
        }

        public void SetSafeMode(bool enabled)
        {
            if (enabled == settings.SafeMode)
                return;
            settings.SafeMode = enabled;
            try { SaveSettings(); }
            catch { settings.SafeMode = !enabled; throw; }
            RestartRequired = true;
        }

        internal string GetSetting(string id, string key)
        {
            var definition = unique[id].Manifest!.Settings.FirstOrDefault(setting => setting.Key == key)
                ?? throw new KeyNotFoundException("Undefined setting " + key + ".");
            if (settings.Values.TryGetValue(id, out var values) && values != null &&
                values.TryGetValue(key, out string value) && definition.Accepts(value))
                return value;
            return definition.Default;
        }

        public void SetOption(string id, string key, string value)
        {
            if (!unique.TryGetValue(id, out var mod))
                return;
            if (mod.Context != null && mod.Context.Actions.TryGetValue(key, out var action))
            {
                try { action.Invoke(); }
                catch (Exception error) { Failure(mod, "Menu action", error); }
                return;
            }
            var definition = mod.Manifest!.Settings.FirstOrDefault(setting => setting.Key == key);
            if (definition == null || !definition.Accepts(value))
                throw new ArgumentException("Invalid value for " + key + ".");
            if (GetSetting(id, key) == value)
                return;
            if (!settings.Values.TryGetValue(id, out var values) || values == null)
                settings.Values[id] = values = new Dictionary<string, string>(StringComparer.Ordinal);
            bool hadValue = values.TryGetValue(key, out string previous);
            values[key] = value;
            try { SaveSettings(); }
            catch
            {
                if (hadValue) values[key] = previous;
                else values.Remove(key);
                throw;
            }
            if (mod.Manifest.Mode == ModMode.Synchronized) RestartRequired = true;
            RefreshOptions(mod);
        }

        public void Restart()
        {
            if (restarting)
                return;
            restarting = true;
            try
            {
                var restartFlag = Environment.GetEnvironmentVariable("MGT2_RESTART_FILE");
                if (!string.IsNullOrEmpty(restartFlag))
                {
                    File.WriteAllText(restartFlag, "restart");
                    Application.Quit();
                    return;
                }
                Log("Settings saved. Relaunch from Steam.");
                Application.Quit();
            }
            catch { restarting = false; throw; }
        }

        private void Discover(string build)
        {
            var directory = Directory.CreateDirectory(Path.Combine(root, "Mods"));
            foreach (var folder in directory.EnumerateDirectories().OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                string manifestPath = Path.Combine(folder.FullName, "manifest.json");
                if (!File.Exists(manifestPath))
                {
                    if (!folder.Name.StartsWith(".", StringComparison.Ordinal))
                        mods.Add(new ModInfo(folder.FullName, null, "Missing manifest.json."));
                    continue;
                }
                try
                {
                    var manifest = ModManifest.Read(ChildFile(folder.FullName, "manifest.json"));
                    mods.Add(new ModInfo(folder.FullName, manifest));
                }
                catch (Exception error) { mods.Add(new ModInfo(folder.FullName, null, error.Message)); }
            }
            foreach (var group in mods.Where(mod => mod.Manifest != null).GroupBy(mod => mod.Id, StringComparer.Ordinal))
            {
                if (group.Count() != 1)
                {
                    foreach (var mod in group)
                        Block(mod, "Duplicate", "Duplicate mod ID " + group.Key + ".");
                    continue;
                }
                var item = group.Single();
                unique.Add(item.Id, item);
                RefreshOptions(item);
                if (!IsEnabled(item.Id)) item.Status = "Disabled";
                else if (!item.Manifest!.GameVersions.Contains(build, StringComparer.Ordinal))
                    Block(item, "Incompatible", "Game build " + build + " is not listed in the manifest.");
            }
            Log($"Discovered {mods.Count} mods for {build}.");
        }

        private IReadOnlyList<ModInfo> ResolveLoadOrder()
        {
            var candidates = unique.Values.Where(item => item.Status == "Discovered")
                .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
            var eligible = candidates.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
            foreach (var mod in candidates)
            {
                foreach (var conflict in mod.Manifest!.Incompatibilities)
                {
                    if (eligible.TryGetValue(conflict.Id, out var other) && conflict.Matches(other.Version))
                    {
                        Block(mod, "Conflict", "Conflicts with " + other.Id + ".");
                        Block(other, "Conflict", "Conflicts with " + mod.Id + ".");
                    }
                }
            }
            var result = new List<ModInfo>();
            var tracked = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mod in candidates)
                Visit(mod);
            return result;

            void Visit(ModInfo mod)
            {
                if (mod.Status != "Discovered" || ordered.Contains(mod.Id))
                    return;
                if (!tracked.Add(mod.Id))
                {
                    Block(mod, "Blocked", "Dependency cycle involving " + mod.Id + ".");
                    return;
                }
                foreach (var rule in mod.Manifest!.Dependencies)
                {
                    if (eligible.TryGetValue(rule.Id, out var target) && rule.Matches(target.Version))
                    {
                        Visit(target);
                        if (ordered.Contains(target.Id))
                            continue;
                    }
                    if (mod.Status == "Discovered")
                        Block(mod, "Blocked", "Dependency unavailable: " + rule + ".");
                    break;
                }
                tracked.Remove(mod.Id);
                if (mod.Status == "Discovered")
                {
                    ordered.Add(mod.Id);
                    result.Add(mod);
                }
            }
        }

        internal string PackageSummary => NetworkProfile.Summary(active
            .Where(mod => mod.Manifest!.Mode == ModMode.Synchronized)
            .Select(mod => mod.Id + "@" + Version.Parse(mod.Version)));

        internal string SessionProfile(mainScript game)
        {
            if (RestartRequired) throw new InvalidOperationException("Restart MGT2 after changing mods or settings.");
            var packages = new List<string>();
            foreach (var mod in active)
            {
                var manifest = mod.Manifest!;
                if (manifest.Mode == ModMode.SinglePlayer)
                    throw new InvalidOperationException("Single-player mod: " + mod.Id);
                if (manifest.Mode == ModMode.Client) continue;
                if (manifest.Dependencies.Any(d => unique[d.Id].Manifest!.Mode != ModMode.Synchronized))
                    throw new InvalidOperationException("Non-synchronized dependency: " + mod.Id);
                packages.Add(mod.Fingerprint);
            }
            return NetworkProfile.Create(typeof(ModHost).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0],
                game.buildVersion, content!.LayoutHash(), packages);
        }

        private string Fingerprint(ModInfo mod)
        {
            string Hash(string? name) => name == null ? "" : NetworkProfile.FileHash(ChildFile(mod.Folder, name));
            var manifest = mod.Manifest!;
            return NetworkProfile.Package(mod.Id, mod.Version, Hash("manifest.json"), Hash(manifest.Entry),
                Hash(manifest.Content), manifest.Settings.Select(s =>
                    new KeyValuePair<string, string>(s.Key, GetSetting(mod.Id, s.Key))));
        }

        private void Load(ModInfo mod)
        {
            foreach (var rule in mod.Manifest!.Dependencies)
            {
                if (unique[rule.Id].Status != "Loaded")
                {
                    Block(mod, "Blocked", "Dependency failed to load: " + rule.Id + ".");
                    return;
                }
            }
            try
            {
                if (mod.Manifest.Mode == ModMode.Synchronized)
                    mod.Fingerprint = Fingerprint(mod);
                if (mod.Manifest.Content != null)
                    content!.Register(mod.Id, ChildFile(mod.Folder, mod.Manifest.Content));
                if (mod.Manifest.Entry != null)
                {
                    string assemblyPath = ChildFile(mod.Folder, mod.Manifest.Entry);
                    var entry = Assembly.LoadFrom(assemblyPath).GetType(mod.Manifest.Type!, throwOnError: true)!;
                    if (entry.IsAbstract || !typeof(Mod).IsAssignableFrom(entry))
                        throw new InvalidDataException("Entry type must inherit Mgt2.Api.Mod.");
                    mod.Context = new ModContext(this, mod);
                    mod.Instance = (Mod)Activator.CreateInstance(entry)!;
                    mod.Instance.OnLoad(mod.Context);
                }
                mod.Status = "Loaded";
                RefreshOptions(mod);
                active.Add(mod);
                Log("Loaded " + mod.Id + " " + mod.Version + ".");
            }
            catch (Exception error)
            {
                content?.Remove(mod.Id);
                Failure(mod, "OnLoad", error);
            }
        }

        private static string ChildFile(string root, string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
                throw new InvalidDataException("Mod paths must be relative.");
            string fullRoot = Path.GetFullPath(root);
            string file = Path.GetFullPath(Path.Combine(fullRoot, relative));
            if (!file.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("Mod file escaped its folder.");
            for (string? item = file; item != null; item = Path.GetDirectoryName(item))
            {
                if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Symbolic links are not supported in mod packages.");
                if (item == fullRoot)
                    break;
            }
            if (!File.Exists(file))
                throw new FileNotFoundException("Mod file does not exist.", relative);
            return file;
        }

        private void RefreshOptions(ModInfo mod)
        {
            var list = mod.Manifest!.Settings.Select(option => new ModOption(option.Key, option.Label, option.Kind,
                GetSetting(mod.Id, option.Key))).ToList();
            if (mod.Context != null)
                list.AddRange(mod.Context.Actions.Select(action => new ModOption(action.Key, action.Value.Label, "action", "")));
            mod.Options = list;
        }

        private void Block(ModInfo mod, string status, string reason)
        {
            mod.Status = status;
            mod.Error = reason;
            Log("[" + mod.Id + "] " + reason);
        }

        private void Failure(ModInfo mod, string stage, Exception error)
        {
            Block(mod, "Failed", stage + ": " + error.GetBaseException().Message);
            Log(error.ToString());
            Stop(mod);
            if (Game.IsMultiplayer && mod.Manifest!.Mode == ModMode.Synchronized)
                Multiplayer.Abort(mod.Id);
            foreach (var dependent in active.Where(item =>
                item.Manifest!.Dependencies.Any(rule => rule.Id == mod.Id)).ToArray())
                Failure(dependent, "Dependency", new InvalidOperationException(mod.Id + " stopped."));
        }

        private void Stop(ModInfo mod)
        {
            active.Remove(mod);
            try { mod.Instance?.OnUnload(); }
            catch (Exception error) { Log("[" + mod.Id + "] OnUnload: " + error); }
            try { mod.Context?.Cleanup(); }
            catch (Exception error) { Log("[" + mod.Id + "] Patch cleanup: " + error); }
            mod.Instance = null;
            mod.Context = null;
            if (mod.Manifest!.Mode == ModMode.Synchronized) RestartRequired = true;
            RefreshOptions(mod);
        }

        internal void Dispatch(string stage, Action<Mod> callback)
        {
            foreach (var mod in active.ToArray())
            {
                if (mod.Instance == null)
                    continue;
                try { callback(mod.Instance); }
                catch (Exception error) { Failure(mod, stage, error); }
            }
        }

        internal void Shutdown()
        {
            foreach (var mod in active.AsEnumerable().Reverse().ToArray())
                Stop(mod);
            Log("Game exited.");
        }

        private sealed class LoaderSettings
        {
            public bool SafeMode { get; set; }
            public HashSet<string> Disabled { get; set; } = new HashSet<string>(StringComparer.Ordinal);
            public Dictionary<string, Dictionary<string, string>> Values { get; set; } =
                new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        }
    }
}
