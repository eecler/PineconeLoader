using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Mgt2.Loader;

internal sealed class GameContent
{
    private const int VanillaTopics = 303;
    private const int VanillaGenres = ContentCatalog.GenreCount;
    private const string ContentKey = "pinecone.catalogs.v1";
    private readonly ContentCatalog catalogs = new(Path.Combine(Application.dataPath, "Extern", "Text", "DATA"));
    private readonly ConditionalWeakTable<themes, ContentCatalog.Layout> worlds = new();
    private const string SaveKey = "mgt2.modloader.topics.v1";
    private static readonly string[] Languages =
    {
        "EN", "GE", "TU", "CH", "FR", "ES", "KO", "PB", "HU", "RU",
        "CT", "PL", "CZ", "AR", "IT", "RO", "JA", "UA", "LA", "TH"
    };
    private static readonly FieldInfo[] NameFields = Languages
        .Select(code => AccessTools.Field(typeof(textScript), "themes_" + code))
        .ToArray();
    private static GameContent current;

    private readonly Harmony harmony;
    private readonly Action<string> log;
    private readonly SortedDictionary<string, Topic> topics = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<themes, string[]> layouts = new();

    internal GameContent(Harmony harmony, Action<string> log)
    {
        this.harmony = harmony;
        this.log = log;
    }

    internal void Register(string modId, string packPath)
    {
        if (modId == null || !ContentCatalog.EntryId.IsMatch(modId))
            throw new InvalidDataException("A content pack requires a valid mod ID.");
        var json = JObject.Parse(File.ReadAllText(packPath), new JsonLoadSettings
        {
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
        });
        // Older topic-only packs also accepted camel-case property names.
        var topicProperty = json.Properties().SingleOrDefault(p => p.Name.Equals("Topics", StringComparison.OrdinalIgnoreCase));
        if (topicProperty != null && topicProperty.Name != "Topics")
            topicProperty.Replace(new JProperty("Topics", topicProperty.Value));
        var definitions = json["Topics"]?.ToObject<Topic[]>(JsonSerializer.Create(new JsonSerializerSettings
        {
            MissingMemberHandling = MissingMemberHandling.Error,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore
        }));
        if (json["Topics"] != null && definitions == null)
            throw new InvalidDataException("Topics must be an array.");

        var pending = new Dictionary<string, Topic>(StringComparer.Ordinal);
        foreach (var topic in definitions ?? Array.Empty<Topic>())
        {
            if (topic?.Id == null || !ContentCatalog.EntryId.IsMatch(topic.Id))
                throw new InvalidDataException("Topic IDs must use lowercase ASCII letters, digits, dots, hyphens or underscores.");
            var key = modId + ":" + topic.Id;
            if (topics.ContainsKey(key) || pending.ContainsKey(key))
                throw new InvalidDataException("Duplicate topic ID " + key + ".");
            if (topic.Names == null || !topic.Names.TryGetValue("EN", out var english) || string.IsNullOrWhiteSpace(english))
                throw new InvalidDataException("Topic " + key + " requires a nonempty EN name.");
            foreach (var name in topic.Names)
            {
                if (!Languages.Contains(name.Key) || string.IsNullOrWhiteSpace(name.Value) ||
                    name.Value.Any(char.IsControl) || name.Value.Contains("<") || name.Value.Contains(">"))
                    throw new InvalidDataException("Invalid localized name for topic " + key + " (" + name.Key + ").");
            }
            if (topic.FitsGenres == null) throw new InvalidDataException("Missing FitsGenres for " + key + ".");
            if (topic.MarketGroup < 0 || topic.MarketGroup > 5)
                throw new InvalidDataException("Topic " + key + " must use a market group from 0 through 5.");
            pending.Add(key, topic);
        }

        bool mixed = catalogs.Register(modId, json);
        try
        {
            foreach (var topic in pending.Values)
            {
                topic.MixedPack = mixed;
                foreach (var genre in topic.FitsGenres)
                    catalogs.Resolve(modId, "Genres", genre);
            }
        }
        catch
        {
            catalogs.Remove(modId);
            throw;
        }
        foreach (var entry in pending)
            topics.Add(entry.Key, entry.Value);
    }

    internal void Remove(string modId)
    {
        catalogs.Remove(modId);
        var prefix = modId + ":";
        foreach (var key in topics.Keys.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            topics.Remove(key);
    }

    internal string LayoutHash() => LayoutHash(catalogs.Snapshot(), topics.Keys);

    private static string LayoutHash(ContentCatalog.Layout layout, IEnumerable<string> topicIds)
        => NetworkProfile.Digest(layout.Ids.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => NetworkProfile.Digest(p.Value.Prepend(p.Key)))
            .Append(NetworkProfile.Digest(topicIds)));

    internal void Install()
    {
        if (NameFields.Any(field => field?.FieldType != typeof(string[])))
            throw new MissingFieldException("MGT2 topic localization fields differ from the supported build.");
        current = this;
        foreach (var (type, method) in new[]
        {
            (typeof(genres), nameof(genres.LoadGenres)),
            (typeof(gameplayFeatures), nameof(gameplayFeatures.LoadGameplayFeatures)),
            (typeof(engineFeatures), nameof(engineFeatures.LoadEngineFeatures)),
            (typeof(publisher), nameof(publisher.LoadPublisher)),
            (typeof(hardware), nameof(hardware.LoadHardwareKomponenten)),
            (typeof(hardwareFeatures), nameof(hardwareFeatures.LoadHardwareFeatures)),
            (typeof(platforms), nameof(platforms.LoadPlatforms))
        })
        {
            var original = AccessTools.DeclaredMethod(type, method, new[] { typeof(string) })
                ?? throw new MissingMethodException(type.FullName, method);
            harmony.Patch(original, transpiler: new HarmonyMethod(typeof(GameContent), nameof(ExtendRead)));
        }
        Patch(typeof(mainScript), nameof(mainScript.UnlockRandomThemeAndGenre),
            prefix: nameof(PrepareClientTopics), postfix: nameof(UnlockPackTopics));
        Patch(typeof(mpCalls), nameof(mpCalls.SERVER_Get_Topics), prefix: nameof(CheckTopics), postfix: nameof(AfterTopics));
        Patch(typeof(mpCalls), nameof(mpCalls.SERVER_Get_Genres), prefix: nameof(CheckGenres));
        Patch(typeof(loadSavegame), "ShouldMultiplayerSavegameLoad", prefix: nameof(BeforeNetworkLoad));
        Patch(typeof(genres), nameof(genres.GetScreenshot), prefix: nameof(UseBaseScreenshots));
        Patch(typeof(genres), nameof(genres.GetScreenshotTexture2D), prefix: nameof(UseBaseScreenshots));
        Patch(typeof(mainScript), nameof(mainScript.LoadContent), postfix: nameof(AfterLoadContent));
        Patch(typeof(savegameScript), "SaveThemes", postfix: nameof(AfterSaveThemes));
        Patch(typeof(savegameScript), "LoadThemes", postfix: nameof(AfterLoadThemes));
        Patch(typeof(Menu_LoadGame), nameof(Menu_LoadGame.BUTTON_LoadGame), prefix: nameof(BeforeLoadButton));
        Patch(typeof(loadSavegame), "ShouldSavegameLoad", prefix: nameof(BeforePendingLoad));
    }

    private void Patch(Type type, string method, string prefix = null, string postfix = null)
    {
        var original = AccessTools.DeclaredMethod(type, method)
            ?? throw new MissingMethodException(type.FullName, method);
        harmony.Patch(original,
            prefix == null ? null : new HarmonyMethod(typeof(GameContent), prefix),
            postfix == null ? null : new HarmonyMethod(typeof(GameContent), postfix));
    }

    // Only transform the string consumed by these seven game methods. No global
    // file hooks, temporary files or writes into the Steam installation.
    private static IEnumerable<CodeInstruction> ExtendRead(IEnumerable<CodeInstruction> instructions)
    {
        int reads = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (instruction.operand is not MethodInfo method || method.Name != nameof(TextReader.ReadToEnd) ||
                !typeof(TextReader).IsAssignableFrom(method.DeclaringType)) continue;
            reads++;
            yield return new CodeInstruction(OpCodes.Ldarg_1);
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameContent), nameof(Expand)));
        }
        if (reads != 1) throw new InvalidDataException("Unexpected catalog reader in this build.");
    }

    private static string Expand(string original, string filename, Component component)
    {
        var game = component.GetComponent<mainScript>();
        return game ? current.catalogs.Expand(filename, original) : original;
    }

    private static void CheckGenres(mpCalls.s_Genres msg)
    {
        if (Multiplayer.Profile.Length != 0 && msg.genres_LEVEL.Length != current.catalogs.Snapshot().Count("Genres"))
            throw new InvalidDataException("Unexpected network genre count.");
    }

    // MGT2 installs the host's genres, reads local topic names, then randomizes research.
    // The later s_Topics message reshapes its matrix using the local topic count.
    private static void PrepareClientTopics(mainScript __instance)
    {
        if (!__instance.multiplayer || !__instance.mpCalls_.isClient || Multiplayer.Profile.Length == 0) return;
        var catalog = __instance.GetComponent<themes>();
        if (catalog.themes_LEVEL.Length != VanillaTopics) return;
        var layout = current.catalogs.Snapshot();
        current.worlds.Remove(catalog);
        current.worlds.Add(catalog, layout);
        current.layouts.Remove(catalog);
        ApplyGenreFit(catalog, layout);
        current.Apply(catalog, __instance.GetComponent<textScript>(), null, layout);
    }

    private static void CheckTopics(mpCalls __instance, mpCalls.s_Topics msg)
    {
        if (Multiplayer.Profile.Length == 0) return;
        var count = VanillaTopics + current.topics.Count;
        if (msg.themes_MGSR.Length != count || msg.themes_FITGENRE.Length != count * current.catalogs.Snapshot().Count("Genres")
            || __instance.mS_.GetComponent<themes>().themes_LEVEL.Length != count)
            throw new InvalidDataException("Unexpected network topic dimensions.");
    }

    private static void AfterTopics(mpCalls __instance) => UnlockPackTopics(__instance.mS_);

    private static void UnlockPackTopics(mainScript __instance)
    {
        if (!__instance.multiplayer) return;
        var catalog = __instance.GetComponent<themes>();
        if (!current.layouts.TryGetValue(catalog, out var ids)) return;
        for (int i = 0; i < ids.Length; i++)
            if (current.topics[ids[i]].InitiallyResearched)
                catalog.themes_RES_POINTS_LEFT[VanillaTopics + i] = 0f;
    }

    private static void UseBaseScreenshots(genres __instance, ref int genre_)
    {
        if (genre_ < VanillaGenres || !current.worlds.TryGetValue(__instance.GetComponent<themes>(), out var layout)) return;
        int index = genre_ - VanillaGenres;
        if (index < layout.BaseGenres.Length) genre_ = layout.BaseGenres[index];
    }

    private static void AfterLoadContent(mainScript __instance)
    {
        var catalog = __instance.GetComponent<themes>();
        try
        {
            if (!current.worlds.TryGetValue(catalog, out var layout))
            {
                layout = current.catalogs.Snapshot();
                current.worlds.Add(catalog, layout);
                if (layout.BaseGenres.Length > 0)
                {
                    var features = __instance.GetComponent<gameplayFeatures>();
                    for (int i = 0; i < layout.BaseGenres.Length; i++)
                        for (int j = 0; j < Math.Min(ContentCatalog.GameplayCount, features.gameplayFeatures_GOOD.GetLength(0)); j++)
                        {
                            features.gameplayFeatures_GOOD[j, VanillaGenres + i] = features.gameplayFeatures_GOOD[j, layout.BaseGenres[i]];
                            features.gameplayFeatures_BAD[j, VanillaGenres + i] = features.gameplayFeatures_BAD[j, layout.BaseGenres[i]];
                        }
                    ApplyGenreFit(catalog, layout);
                }
                if (layout.Ids.Count > 0) current.log("Applied catalogs: " + JsonConvert.SerializeObject(layout.Ids));
            }
            if (current.topics.Count != 0 && !current.layouts.TryGetValue(catalog, out _))
                current.Apply(catalog, __instance.GetComponent<textScript>(), null, layout);
        }
        catch (Exception e)
        {
            current.log("Could not apply content packs: " + e);
            if (__instance.multiplayer) throw;
        }
    }

    private static void ApplyGenreFit(themes catalog, ContentCatalog.Layout layout)
    {
        for (int i = 0; i < layout.BaseGenres.Length; i++)
            for (int j = 0; j < VanillaTopics; j++)
                catalog.themes_FITGENRE[j, VanillaGenres + i] = catalog.themes_FITGENRE[j, layout.BaseGenres[i]];
    }

    private static void AfterSaveThemes(savegameScript __instance, ES3Writer writer)
    {
        if (__instance.GetComponent<mainScript>().multiplayer && Multiplayer.Profile.Length != 0)
            writer.Write<string>(NetworkProfile.SaveKey, Multiplayer.Profile);
        var catalog = __instance.GetComponent<themes>();
        if (current.layouts.TryGetValue(catalog, out var ids) && ids.Length > 0)
            writer.Write<string>(SaveKey, string.Join("\n", ids));
        if (current.worlds.TryGetValue(catalog, out var layout) && layout.Ids.Count > 0)
            writer.Write<string>(ContentKey, JsonConvert.SerializeObject(layout));
    }

    private static void AfterLoadThemes(savegameScript __instance, ES3Reader reader)
    {
        // The game holds an exclusive read handle throughout savegameScript.Load.
        var layout = current.ReadCatalogs(reader);
        var catalog = __instance.GetComponent<themes>();
        current.worlds.Remove(catalog);
        current.worlds.Add(catalog, layout);
        current.layouts.Remove(catalog);
        ApplyGenreFit(catalog, layout);
        if (current.topics.Count == 0) return;
        var saved = current.ReadSave(reader);
        if (saved.Research.Length != VanillaTopics)
            catalog.Load_THEMES_MGSR("EN/Themes_EN.txt");
        current.Apply(catalog, __instance.GetComponent<textScript>(), saved, layout);
    }

    private ContentCatalog.Layout ReadCatalogs(ES3Reader reader)
    {
        var layout = catalogs.ReadLayout(reader.Read<string>(ContentKey, default(string)));
        foreach (var table in layout.Ids.Keys)
        {
            // Companies and platforms are live objects and may change in number.
            var count = table switch
            {
                "Genres" => reader.Read<int[]>("genres_LEVEL").Length,
                "EngineFeatures" => reader.Read<int[]>("engineFeatures_TYP").Length,
                "GameplayFeatures" => reader.Read<int[]>("gameplayFeatures_TYP").Length,
                "Hardware" => reader.Read<int[]>("hardware_TYP").Length,
                "HardwareFeatures" => reader.Read<float[]>("hardFeat_QUALITY").Length,
                _ => layout.Count(table)
            };
            if (count != layout.Count(table))
                throw new InvalidDataException(table + " count does not match the content index map.");
        }
        return layout;
    }

    private static bool BeforeLoadButton(int i)
    {
        var game = GameObject.FindGameObjectWithTag("Main")?.GetComponent<mainScript>();
        return !game || current.CanLoad(game, i, game.multiplayer);
    }

    private static void BeforePendingLoad(loadSavegame __instance)
    {
        var slot = PlayerPrefs.GetInt("LoadSavegame", -1);
        if (slot >= 0 && !current.CanLoad(__instance.GetComponent<mainScript>(), slot))
            PlayerPrefs.SetInt("LoadSavegame", -1);
    }

    private static void BeforeNetworkLoad(loadSavegame __instance)
    {
        var slot = PlayerPrefs.GetInt("LoadMPSavegame", -1);
        if (slot >= 0 && !current.CanLoad(__instance.GetComponent<mainScript>(), slot, true))
            PlayerPrefs.SetInt("LoadMPSavegame", -1);
    }

    private bool CanLoad(mainScript game, int slot, bool network = false)
    {
        try
        {
            if (network && !Mirror.NetworkClient.active)
                throw new InvalidDataException("Open a multiplayer lobby first.");
            ReadSave((network ? "mp" : game.GetSavegameTitle()) + slot + ".sav", network);
            return true;
        }
        catch (Exception e)
        {
            // A client missing its corresponding ES3 slot cannot acknowledge a host load.
            if (network && !Mirror.NetworkServer.active && Mirror.NetworkClient.active)
                Mirror.NetworkManager.singleton.StopClient();
            log("Blocked load of save slot " + slot + ": " + e);
            var canvas = GameObject.Find("CanvasInGameMenu");
            var gui = canvas ? canvas.GetComponent<GUI_Main>() : null;
            if (gui)
            {
                var settings = game.GetComponent<settingsScript>();
                string message = settings && settings.language == 9
                    ? "Не удалось загрузить сохранение. Проверьте пакеты контента в разделе «Моды»."
                    : "Could not load the save. Check the content packs in Mods.";
                gui.MessageBox(message + "\n" + e.Message, closeMenu: false);
            }
            return false;
        }
    }

    private SavedTopics ReadSave(string filename, bool network)
    {
        using var reader = ES3Reader.Create(filename);
        if (reader == null)
            throw new FileNotFoundException("The save file is missing.");

        var layout = ReadCatalogs(reader);
        var saved = ReadSave(reader);
        if (network && (!NetworkProfile.Matches(Multiplayer.Profile, reader.Read<string>(NetworkProfile.SaveKey, null))
            || LayoutHash(layout, saved.Ids) != LayoutHash()
            || !layout.BaseGenres.SequenceEqual(catalogs.Snapshot().BaseGenres)))
            throw new InvalidDataException("Multiplayer profile or catalog order differs from this save.");
        return saved;
    }

    private SavedTopics ReadSave(ES3Reader reader)
    {
        var research = reader.Read<float[]>("themes_RES_POINTS_LEFT");
        var levels = reader.Read<int[]>("themes_LEVEL");
        var market = reader.Read<int[]>("themes_MARKT");
        var uses = reader.Read<int[]>("themes_USES", default(int[]));
        var metadata = reader.Read<string>(SaveKey, default(string));
        var count = research?.Length ?? 0;
        if (count == 0 || levels?.Length != count || market?.Length != count || (uses != null && uses.Length != count))
            throw new InvalidDataException("The save contains inconsistent topic arrays.");

        var ids = metadata == null ? Array.Empty<string>() : metadata.Split('\n');
        if ((metadata == null && count > VanillaTopics) ||
            (metadata != null && (count != VanillaTopics + ids.Length || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)))
            throw new InvalidDataException("The save has an unsupported topic index map.");
        foreach (var id in ids)
        {
            var separator = id.IndexOf(':');
            if (separator <= 0 || !ContentCatalog.EntryId.IsMatch(id.Substring(0, separator)) || !ContentCatalog.EntryId.IsMatch(id.Substring(separator + 1)))
                throw new InvalidDataException("The save has an invalid topic ID in its index map.");
            if (!topics.ContainsKey(id))
                throw new InvalidDataException("Missing required topic " + id + ".");
        }
        return new SavedTopics(ids, research, levels, market, uses ?? new int[count]);
    }

    private void Apply(themes catalog, textScript text, SavedTopics saved, ContentCatalog.Layout layout)
    {
        var savedIds = saved?.Ids ?? Array.Empty<string>();
        // Keep the old topic-only behavior, but do not introduce half of a
        // mixed pack into a world that predates its native catalogs.
        var additions = topics.Keys.Where(key => saved == null || !topics[key].MixedPack);
        var ids = savedIds.Concat(additions.Except(savedIds, StringComparer.Ordinal)).ToArray();
        if (ids.Length == 0) return;
        var total = VanillaTopics + ids.Length;
        var sourceFit = catalog.themes_FITGENRE;
        if (sourceFit.GetLength(0) != VanillaTopics || sourceFit.GetLength(1) < VanillaGenres ||
            catalog.themes_MGSR.Length != VanillaTopics)
            throw new InvalidDataException("The vanilla topic matrix differs from the supported build.");

        var genreCount = sourceFit.GetLength(1);
        var fit = new bool[total, genreCount];
        Array.Copy(sourceFit, fit, sourceFit.Length);
        var groups = Extend(catalog.themes_MGSR, total);
        var research = Enumerable.Repeat((float)catalog.RES_POINTS, total).ToArray();
        var sourceResearch = saved?.Research ?? catalog.themes_RES_POINTS_LEFT;
        Array.Copy(sourceResearch, research, sourceResearch.Length);
        var levels = Extend(saved?.Levels ?? catalog.themes_LEVEL, total);
        var market = Extend(saved?.Market ?? catalog.themes_MARKT, total);
        var uses = Extend(saved?.Uses ?? catalog.themes_USES, total);
        var names = new string[Languages.Length][];
        for (var language = 0; language < Languages.Length; language++)
        {
            var originalNames = (string[])NameFields[language].GetValue(text);
            if (originalNames?.Length != VanillaTopics)
                throw new InvalidDataException("The vanilla topic list differs for language " + Languages[language] + ".");
            names[language] = Extend(originalNames, total);
        }

        for (var index = 0; index < ids.Length; index++)
        {
            var slot = VanillaTopics + index;
            var topic = topics[ids[index]];
            var prefix = ids[index].Substring(0, ids[index].IndexOf(':') + 1);
            foreach (var genre in topic.FitsGenres)
            {
                int column = genre.Type == JTokenType.Integer ? (int)genre : layout.GenreIndex(prefix + (string)genre);
                if (column >= 0) fit[slot, column] = true;
            }
            groups[slot] = topic.MarketGroup;
            if (index >= savedIds.Length && topic.InitiallyResearched)
                research[slot] = 0f;
            for (var language = 0; language < Languages.Length; language++)
                names[language][slot] = topic.Names.TryGetValue(Languages[language], out var name) ? name : topic.Names["EN"];
        }

        for (var language = 0; language < Languages.Length; language++)
            NameFields[language].SetValue(text, names[language]);
        catalog.themes_FITGENRE = fit;
        catalog.themes_MGSR = groups;
        catalog.themes_RES_POINTS_LEFT = research;
        catalog.themes_LEVEL = levels;
        catalog.themes_MARKT = market;
        catalog.themes_USES = uses;
        layouts.Remove(catalog);
        layouts.Add(catalog, ids);
        log("Applied " + ids.Length + " mod topics.");
    }

    private static T[] Extend<T>(T[] input, int size)
    {
        var result = new T[size];
        Array.Copy(input, result, input.Length);
        return result;
    }

    private sealed class Topic
    {
        internal bool MixedPack;
        public string Id { get; set; }
        public Dictionary<string, string> Names { get; set; }
        public JToken[] FitsGenres { get; set; } = Array.Empty<JToken>();
        public int MarketGroup { get; set; }
        public bool InitiallyResearched { get; set; }
    }

    private sealed class SavedTopics
    {
        internal SavedTopics(string[] ids, float[] research, int[] levels, int[] market, int[] uses)
        {
            Ids = ids;
            Research = research;
            Levels = levels;
            Market = market;
            Uses = uses;
        }

        internal string[] Ids { get; }
        internal float[] Research { get; }
        internal int[] Levels { get; }
        internal int[] Market { get; }
        internal int[] Uses { get; }
    }
}
