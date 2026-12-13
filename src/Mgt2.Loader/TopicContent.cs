using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Mgt2.Loader;

internal sealed class TopicContent
{
    private const int VanillaTopics = 303;
    private const int VanillaGenres = 19;
    private const string SaveKey = "mgt2.modloader.topics.v1";
    private static readonly string[] Languages =
    {
        "EN", "GE", "TU", "CH", "FR", "ES", "KO", "PB", "HU", "RU",
        "CT", "PL", "CZ", "AR", "IT", "RO", "JA", "UA", "LA", "TH"
    };
    private static readonly Regex TopicId = new("^[a-z0-9][a-z0-9._-]*\\z", RegexOptions.CultureInvariant);
    private static readonly FieldInfo[] NameFields = Languages
        .Select(code => AccessTools.Field(typeof(textScript), "themes_" + code))
        .ToArray();
    private static TopicContent current;

    private readonly Harmony harmony;
    private readonly Action<string> log;
    private readonly SortedDictionary<string, Topic> topics = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<themes, string[]> layouts = new();

    internal TopicContent(Harmony harmony, Action<string> log)
    {
        this.harmony = harmony;
        this.log = log;
    }

    internal void Register(string modId, string packPath)
    {
        if (modId == null || !TopicId.IsMatch(modId))
            throw new InvalidDataException("A topic pack requires a valid mod ID.");
        var json = JObject.Parse(File.ReadAllText(packPath), new JsonLoadSettings
        {
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
        });
        var pack = json.ToObject<Pack>(JsonSerializer.Create(new JsonSerializerSettings
        {
            MissingMemberHandling = MissingMemberHandling.Error,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore
        }));
        if (pack?.Topics == null || pack.Topics.Length == 0)
            throw new InvalidDataException("A topic pack must contain at least one topic.");

        var pending = new Dictionary<string, Topic>(StringComparer.Ordinal);
        foreach (var topic in pack.Topics)
        {
            if (topic?.Id == null || !TopicId.IsMatch(topic.Id))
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
            if (topic.FitsGenres == null || topic.FitsGenres.Any(genre => genre < 0 || genre >= VanillaGenres))
                throw new InvalidDataException("Topic " + key + " must use built-in genre IDs from 0 through 18.");
            if (topic.MarketGroup < 0 || topic.MarketGroup > 5)
                throw new InvalidDataException("Topic " + key + " must use a market group from 0 through 5.");
            pending.Add(key, topic);
        }

        foreach (var entry in pending)
            topics.Add(entry.Key, entry.Value);
    }

    internal void Remove(string modId)
    {
        var prefix = modId + ":";
        foreach (var key in topics.Keys.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            topics.Remove(key);
    }

    internal void Install()
    {
        if (NameFields.Any(field => field?.FieldType != typeof(string[])))
            throw new MissingFieldException("MGT2 topic localization fields differ from the supported build.");
        current = this;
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
            prefix == null ? null : new HarmonyMethod(typeof(TopicContent), prefix),
            postfix == null ? null : new HarmonyMethod(typeof(TopicContent), postfix));
    }

    private static void AfterLoadContent(mainScript __instance)
    {
        var catalog = __instance.GetComponent<themes>();
        try
        {
            if (__instance.multiplayer)
            {
                // Backing out of single-player setup can leave its catalog on this scene instance.
                if (current.layouts.TryGetValue(catalog, out _))
                {
                    __instance.GetComponent<textScript>().LoadContent_Themes();
                    current.layouts.Remove(catalog);
                }
                return;
            }
            if (current.topics.Count != 0 && !current.layouts.TryGetValue(catalog, out _))
                current.Apply(catalog, __instance.GetComponent<textScript>(), null);
        }
        catch (Exception e)
        {
            current.log("Could not apply topic packs: " + e);
        }
    }

    private static void AfterSaveThemes(savegameScript __instance, ES3Writer writer)
    {
        var catalog = __instance.GetComponent<themes>();
        if (!__instance.GetComponent<mainScript>().multiplayer && current.layouts.TryGetValue(catalog, out var ids))
            writer.Write<string>(SaveKey, string.Join("\n", ids));
    }

    private static void AfterLoadThemes(savegameScript __instance, ES3Reader reader)
    {
        var game = __instance.GetComponent<mainScript>();
        if (game.multiplayer || current.topics.Count == 0)
            return;

        // The game holds an exclusive read handle throughout savegameScript.Load.
        var saved = current.ReadSave(reader);
        var catalog = __instance.GetComponent<themes>();
        // The base loader clears the market groups on a different topic count.
        if (saved.Research.Length != VanillaTopics)
            catalog.Load_THEMES_MGSR("EN/Themes_EN.txt");
        current.Apply(catalog, __instance.GetComponent<textScript>(), saved);
    }

    private static bool BeforeLoadButton(int i)
    {
        var game = GameObject.FindGameObjectWithTag("Main")?.GetComponent<mainScript>();
        return !game || game.multiplayer || current.CanLoad(game, i);
    }

    private static void BeforePendingLoad(loadSavegame __instance)
    {
        var slot = PlayerPrefs.GetInt("LoadSavegame", -1);
        if (slot >= 0 && !current.CanLoad(__instance.GetComponent<mainScript>(), slot))
            PlayerPrefs.SetInt("LoadSavegame", -1);
    }

    private bool CanLoad(mainScript game, int slot)
    {
        try
        {
            ReadSave(game.GetSavegameTitle() + slot + ".sav");
            return true;
        }
        catch (Exception e)
        {
            log("Blocked load of save slot " + slot + ": " + e);
            var canvas = GameObject.Find("CanvasInGameMenu");
            var gui = canvas ? canvas.GetComponent<GUI_Main>() : null;
            if (gui)
            {
                var settings = game.GetComponent<settingsScript>();
                string message = settings && settings.language == 9
                    ? "Не удалось загрузить сохранение. Проверьте набор тематик в разделе Mods."
                    : "Could not load the save. Check the topic packs in Mods.";
                gui.MessageBox(message + "\n" + e.Message, closeMenu: false);
            }
            return false;
        }
    }

    private SavedTopics ReadSave(string filename)
    {
        using var reader = ES3Reader.Create(filename);
        if (reader == null)
            throw new FileNotFoundException("The save file is missing.");

        return ReadSave(reader);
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
            if (separator <= 0 || !TopicId.IsMatch(id.Substring(0, separator)) || !TopicId.IsMatch(id.Substring(separator + 1)))
                throw new InvalidDataException("The save has an invalid topic ID in its index map.");
            if (!topics.ContainsKey(id))
                throw new InvalidDataException("Missing required topic " + id + ".");
        }
        return new SavedTopics(ids, research, levels, market, uses ?? new int[count]);
    }

    private void Apply(themes catalog, textScript text, SavedTopics saved)
    {
        var savedIds = saved?.Ids ?? Array.Empty<string>();
        var ids = savedIds.Concat(topics.Keys.Except(savedIds, StringComparer.Ordinal)).ToArray();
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
            foreach (var genre in topic.FitsGenres)
                fit[slot, genre] = true;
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

    private sealed class Pack
    {
        public Topic[] Topics { get; set; }
    }

    private sealed class Topic
    {
        public string Id { get; set; }
        public Dictionary<string, string> Names { get; set; }
        public int[] FitsGenres { get; set; } = Array.Empty<int>();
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
