#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mgt2.Api;
using Newtonsoft.Json.Linq;

namespace Mgt2.Loader
{
    internal sealed class ModContext : IModContext, ICommandContext
    {
        private readonly ModHost host;
        private readonly Harmony harmony;
        private readonly bool shared;
        internal readonly Dictionary<string, (string Label, Action Invoke)> Actions =
            new Dictionary<string, (string, Action)>(StringComparer.Ordinal);

        public string Id { get; }
        public string DirectoryPath { get; }
        public IGameApi Game => host.Game;

        internal ModContext(ModHost host, ModInfo info)
        {
            this.host = host;
            Id = info.Id;
            shared = info.Manifest!.Mode == ModMode.Synchronized;
            DirectoryPath = info.Folder;
            harmony = new Harmony("mgt2.loader.mod." + Id);
        }

        public string GetSetting(string key) => host.GetSetting(Id, key);
        public string? GetSaveData() => host.SaveData.TryGetValue(Id, out var data) ? data : null;

        public void SetSaveData(string? json)
        {
            if (!Game.IsWorldReady)
                throw new InvalidOperationException("Save data is available after OnWorldReady.");
            if (shared && Game.IsMultiplayer)
            {
                if (!Game.IsHost) throw new InvalidOperationException("Only the host can publish shared mod state.");
                if (GetSaveData() == json) return;
                Multiplayer.Publish(Id, json);
            }
            if (json == null)
            {
                host.SaveData.Remove(Id);
                return;
            }
            if (json.Length > 256_000)
                throw new ArgumentException("Mod save data exceeds 256 KB.", nameof(json));
            JToken.Parse(json);
            host.SaveData[Id] = json;
        }

        // Local ES3 cursor stays paired with this computer's vanilla cash.
        public long AppliedBalance
        {
            get => host.SaveData.TryGetValue("@cash/" + Id, out var s) ? long.Parse(s, System.Globalization.CultureInfo.InvariantCulture) : 0;
            set => host.SaveData["@cash/" + Id] = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public string? LocalCheckpoint
        {
            get => host.SaveData.TryGetValue("@local/" + Id, out var s) ? s : null;
            set
            {
                if (!Game.IsWorldReady) throw new InvalidOperationException("No active world.");
                if (value == null) host.SaveData.Remove("@local/" + Id);
                else if (value.Length <= 256000) host.SaveData["@local/" + Id] = value;
                else throw new ArgumentException("Local checkpoint exceeds 256 KB.");
            }
        }

        public void Request(string command)
        {
            if (!shared || !Game.IsWorldReady || string.IsNullOrEmpty(command) || command.Length > 160) return;
            if (!Game.IsMultiplayer || Game.IsHost) host.Command(Id, Game.PlayerCompanyId, command);
            else Mirror.NetworkClient.Send(new ModRequest { Id = Id, Command = command });
        }

        public void Log(string message) => host.Log("[" + Id + "] " + message);

        public void RegisterMenuAction(string id, string label, Action invoke)
        {
            if (!ModManifest.ValidId(id) || string.IsNullOrWhiteSpace(label) || invoke == null)
                throw new ArgumentException("A menu action needs a valid ID, label and callback.");
            Actions.Add("action:" + id, (label, invoke));
        }

        public void Patch(MethodBase target, MethodInfo? prefix = null, MethodInfo? postfix = null)
        {
            if (target == null || prefix == null && postfix == null)
                throw new ArgumentException("Provide a target and a prefix or postfix.");
            harmony.Patch(target, prefix == null ? null : new HarmonyMethod(prefix),
                postfix == null ? null : new HarmonyMethod(postfix));
        }

        internal void Cleanup()
        {
            Actions.Clear();
            harmony.UnpatchAll(harmony.Id);
        }
    }
}
