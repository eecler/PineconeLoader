#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Mgt2.Api;
using Newtonsoft.Json;
using UnityEngine;

namespace Mgt2.Loader
{
    internal sealed class GameHooks : IGameApi
    {
        private const string StateKey = "mgt2.loader.modstate.v1";
        private static GameHooks instance = null!;
        private readonly ModHost host;
        private mainScript? current;
        private bool worldReady;
        private bool networkWorld;

        internal GameHooks(ModHost host) => this.host = host;

        public string Build => Current.buildVersion;
        public int LanguageIndex => Current.GetComponent<settingsScript>().language;
        public bool IsMultiplayer => current is not null && current && current.multiplayer;
        public bool IsHost => IsMultiplayer && Mirror.NetworkServer.activeHost;
        public bool IsWorldReady => worldReady && current is not null && current &&
            networkWorld == IsMultiplayer && (!networkWorld || Mirror.NetworkClient.connection?.isAuthenticated == true);
        public GameDate Date => GameDateOf(World);
        public long Cash => World.money;
        public int PlayerCompanyId => World.myID;

        private mainScript Current => current ? current! : throw new InvalidOperationException("No active game scene.");
        private mainScript World => IsWorldReady ? Current : throw new InvalidOperationException("No active world.");

        internal void SuspendWorld() => worldReady = false;

        internal void Bind(mainScript game)
        {
            if (current == game)
                return;
            current = game;
            worldReady = false;
            host.SaveData.Clear();
        }

        public IReadOnlyList<GameEntity> GetEntities(EntityKind kind)
        {
            var game = World;
            switch (kind)
            {
                case EntityKind.Games:
                    return Snapshot(game.GetComponent<games>().arrayGamesScripts,
                        entry => new GameEntity(entry.myID, entry.myName, entry.ownerID));
                case EntityKind.Companies:
                    return Snapshot(game.arrayPublisherScripts,
                        entry => new GameEntity(entry.myID, entry.GetName(), entry.ownerID));
                case EntityKind.Employees:
                    return Snapshot(game.arrayCharactersScripts,
                        entry => new GameEntity(entry.myID, entry.myName, game.myID));
                case EntityKind.Platforms:
                    return Snapshot(game.arrayPlatformsScripts,
                        entry => new GameEntity(entry.myID, entry.GetName(), entry.ownerID));
                case EntityKind.Engines:
                    return Snapshot(game.arrayEnginesScripts,
                        entry => new GameEntity(entry.myID, entry.myName, entry.ownerID));
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        public IReadOnlyList<string> GetTopics()
        {
            var game = World;
            var text = game.GetComponent<textScript>();
            return Enumerable.Range(0, game.GetComponent<themes>().themes_LEVEL.Length).Select(text.GetThemes).ToArray();
        }

        public IReadOnlyList<string> GetGenres()
        {
            var catalog = World.GetComponent<genres>();
            return Enumerable.Range(0, catalog.genres_LEVEL.Length).Select(catalog.GetName).ToArray();
        }

        public string GetGameText(int index) => Current.GetComponent<textScript>().GetText(index);

        public void Notify(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                throw new ArgumentException("A notification must contain text.", nameof(message));
            World.guiMain_.CreateTopNewsInfo(message);
        }

        private static IReadOnlyList<GameEntity> Snapshot<T>(T[]? entries, Func<T, GameEntity> project)
            where T : UnityEngine.Object
            => entries?.Where(entry => entry).Select(project).ToArray() ?? Array.Empty<GameEntity>();

        internal void Install(Harmony harmony)
        {
            instance = this;
            Patch(typeof(Menu_Start), nameof(Menu_Start.Init), Type.EmptyTypes, postfix: nameof(MenuReady));
            Patch(typeof(loadSavegame), "Start", Type.EmptyTypes, prefix: nameof(BeforeInitialLoad));
            Patch(typeof(mainScript), nameof(mainScript.InitNewGame), Type.EmptyTypes, postfix: nameof(NewGame));
            Patch(typeof(mainScript), nameof(mainScript.WochenUpdates), Type.EmptyTypes,
                prefix: nameof(BeforeWeek), postfix: nameof(AfterWeek));
            Patch(typeof(mainScript), nameof(mainScript.Pay), new[] { typeof(long), typeof(int) }, postfix: nameof(Paid));
            Patch(typeof(mainScript), nameof(mainScript.Earn), new[] { typeof(long), typeof(int) }, postfix: nameof(Earned));
            Patch(typeof(gameScript), nameof(gameScript.SetOnMarket), Type.EmptyTypes,
                prefix: nameof(BeforeRelease), postfix: nameof(AfterRelease));
            Patch(typeof(savegameScript), nameof(savegameScript.Save), new[] { typeof(int) },
                prefix: nameof(BeforeSave), postfix: nameof(AfterSave));
            Patch(typeof(savegameScript), "SaveHistory", new[] { typeof(ES3Writer) }, postfix: nameof(WriteModState));
            Patch(typeof(savegameScript), nameof(savegameScript.Load), new[] { typeof(int) },
                prefix: nameof(BeforeLoad), postfix: nameof(AfterLoad));

            void Patch(Type owner, string name, Type[] arguments, string? prefix = null, string? postfix = null)
            {
                var method = AccessTools.DeclaredMethod(owner, name, arguments)
                    ?? throw new MissingMethodException(owner.FullName, name);
                harmony.Patch(method,
                    prefix == null ? null : new HarmonyMethod(typeof(GameHooks), prefix),
                    postfix == null ? null : new HarmonyMethod(typeof(GameHooks), postfix));
            }
        }

        private static void MenuReady(Menu_Start __instance)
        {
            var game = GameObject.FindWithTag("Main")?.GetComponent<mainScript>();
            if (game)
                instance.host.OpenMenu(__instance, game!);
        }

        private static void BeforeInitialLoad(loadSavegame __instance)
        {
            var game = __instance.GetComponent<mainScript>();
            if (game)
                instance.host.Initialize(game);
        }

        private static void NewGame(mainScript __instance)
        {
            instance.Bind(__instance);
            instance.host.SaveData.Clear();
            instance.worldReady = false;
            __instance.StartCoroutine(instance.WaitForWorld(__instance));
        }

        private IEnumerator WaitForWorld(mainScript game)
        {
            yield return new WaitUntil(() => !game || game.officeLoaded);
            if (game && current == game)
                Ready(false);
        }

        private void Ready(bool loaded)
        {
            networkWorld = IsMultiplayer;
            worldReady = true;
            if (IsMultiplayer) host.RestoreSharedState(loaded);
            host.Log($"World ready, multiplayer={IsMultiplayer}, host={IsHost}, loadedFromSave={loaded}.");
            host.Dispatch(nameof(Mod.OnWorldReady), mod => mod.OnWorldReady(this, loaded));
        }

        private static GameDate GameDateOf(mainScript game) => new GameDate(game.year, game.month, game.week);

        private static void BeforeWeek(mainScript __instance, out GameDate __state) => __state = GameDateOf(__instance);

        private static void AfterWeek(mainScript __instance, GameDate __state)
        {
            if (instance.IsWorldReady && instance.current == __instance)
                instance.host.Dispatch(nameof(Mod.OnWeekCompleted), mod => mod.OnWeekCompleted(__state));
        }

        private static void Paid(mainScript __instance, long amount, int what) => PublishTransaction(__instance, amount, what, false);

        private static void Earned(mainScript __instance, long amount, int what) => PublishTransaction(__instance, amount, what, true);

        private static void PublishTransaction(mainScript game, long amount, int category, bool income)
        {
            if (!instance.IsWorldReady || instance.current != game)
                return;
            var transaction = new Transaction(amount, category, game.money, income);
            instance.host.Dispatch(nameof(Mod.OnTransaction), mod => mod.OnTransaction(transaction));
        }

        private static void BeforeRelease(gameScript __instance, out bool __state) => __state = __instance.isOnMarket;

        private static void AfterRelease(gameScript __instance, bool __state)
        {
            if (!instance.IsWorldReady || __state || !__instance.isOnMarket)
                return;
            var release = new Release(__instance.myID, __instance.myName, __instance.developerID,
                __instance.publisherID, __instance.reviewTotal);
            instance.host.Dispatch(nameof(Mod.OnRelease), mod => mod.OnRelease(release));
        }

        private static void BeforeSave(savegameScript __instance, int i)
        {
            if (instance.IsWorldReady && instance.current == __instance.GetComponent<mainScript>())
                instance.host.Dispatch(nameof(Mod.OnSaving), mod => mod.OnSaving(i));
        }

        private static void WriteModState(savegameScript __instance, ES3Writer writer)
        {
            if (instance.IsWorldReady && instance.current == __instance.GetComponent<mainScript>() &&
                instance.host.SaveData.Count > 0)
                writer.Write<string>(StateKey, JsonConvert.SerializeObject(instance.host.SaveData));
        }

        private static void AfterSave(savegameScript __instance, int i)
        {
            if (instance.IsWorldReady && instance.current == __instance.GetComponent<mainScript>())
                instance.host.Dispatch(nameof(Mod.OnSaved), mod => mod.OnSaved(i));
        }

        private static void BeforeLoad(savegameScript __instance)
        {
            var game = __instance.GetComponent<mainScript>();
            if (!game)
                return;
            instance.Bind(game);
            instance.worldReady = false;
            instance.host.SaveData.Clear();
        }

        private static void AfterLoad(savegameScript __instance, int i, bool __runOriginal)
        {
            var game = __instance.GetComponent<mainScript>();
            if (!__runOriginal || !game)
                return;
            string filename = game.GetSavegameTitle() + i + ".sav";
            try
            {
                if (ES3.KeyExists(StateKey, filename))
                {
                    string json = ES3.Load<string>(StateKey, filename);
                    var state = JsonConvert.DeserializeObject<Dictionary<string, string>>(json,
                        new JsonSerializerSettings { MaxDepth = 12 });
                    if (state == null)
                        throw new InvalidDataException("Mod save state must be a JSON object.");
                    foreach (var entry in state)
                        instance.host.SaveData[entry.Key] = entry.Value;
                }
            }
            catch (Exception error) { instance.host.Log("Could not read mod save state: " + error); }
            instance.Ready(true);
        }
    }
}
