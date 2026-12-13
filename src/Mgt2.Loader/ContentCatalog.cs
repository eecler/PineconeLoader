using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Mgt2.Loader;

// Compile the JSON before entering game setup. Only the game's own parsers create
// entities, populate parallel arrays and assign Unity objects.
internal sealed class ContentCatalog
{
    internal static readonly Regex EntryId = new("^[a-z0-9][a-z0-9._-]*\\z", RegexOptions.CultureInvariant);
    internal const int GenreCount = 19;
    internal const int GameplayCount = 75;
    private static readonly Dictionary<string, (string File, int First, int Count)> Tables = new()
    {
        ["Genres"] = ("Genres", 0, GenreCount),
        ["Companies"] = ("Publisher", 0, 100),
        ["GameplayFeatures"] = ("GameplayFeatures", 0, GameplayCount),
        ["EngineFeatures"] = ("EngineFeatures", 0, 67),
        ["Hardware"] = ("Hardware", 0, 172),
        ["HardwareFeatures"] = ("HardwareFeatures", 0, 30),
        ["Platforms"] = ("Platforms", 1, 133)
    };

    private readonly Dictionary<string, List<Entry>> entries = Tables.Keys.ToDictionary(k => k, _ => new List<Entry>());
    private readonly HashSet<string> checkedTables = new();
    private readonly string folder;
    internal ContentCatalog(string folder) => this.folder = folder;
    internal bool Any => entries.Values.Any(list => list.Count != 0);

    private sealed class Entry
    {
        internal string Key;
        internal JObject Fields;
        internal string Text;
        internal int BaseGenre;
    }

    // References can point forward within a pack. Stage IDs before compiling any rows.
    internal bool Register(string mod, JObject pack)
    {
        var pending = new List<(string Table, Entry Row)>();
        try
        {
            foreach (var property in pack.Properties())
            {
                if (property.Name == "Topics") continue;
                if (!Tables.ContainsKey(property.Name) || property.Value is not JArray rows)
                    throw new InvalidDataException("Unknown or invalid content array " + property.Name + ".");
                var table = property.Name;
                var list = entries[table];
                foreach (var token in rows)
                {
                    if (token is not JObject fields || fields["Id"]?.Type != JTokenType.String ||
                        !EntryId.IsMatch((string)fields["Id"]))
                        throw new InvalidDataException(table + " requires a valid Id.");
                    var key = mod + ":" + fields["Id"];
                    if (list.Any(row => row.Key == key))
                        throw new InvalidDataException("Duplicate " + table + " ID " + key + ".");
                    var row = new Entry { Key = key, Fields = (JObject)fields.DeepClone() };
                    list.Add(row);
                    pending.Add((table, row));
                }
                if (rows.Count > 0) CheckSource(table);
            }
            if (pending.Count == 0 && pack["Topics"] is not JArray { Count: > 0 })
                throw new InvalidDataException("The content pack contains no entries.");
            foreach (var (table, row) in pending)
            {
                var def = Tables[table];
                var id = def.First + def.Count + entries[table].IndexOf(row);
                if (id >= 100000) throw new InvalidDataException("Too many entries in " + table + ".");
                try
                {
                    row.Text = new ContentRow(row.Fields, id, (target, value) => Resolve(mod, target, value))
                        .Compile(table, out row.BaseGenre);
                    row.Fields = null;
                }
                catch (Exception e)
                {
                    throw new InvalidDataException(table + " " + row.Key + ": " + e.Message, e);
                }
            }
        }
        catch
        {
            foreach (var (table, row) in pending) entries[table].Remove(row);
            throw;
        }
        return pending.Count > 0;
    }

    internal void Remove(string mod)
    {
        // ModHost rolls back only the last pack if its C# entry point fails.
        foreach (var list in entries.Values)
            list.RemoveAll(row => row.Key.StartsWith(mod + ":", StringComparison.Ordinal));
    }

    internal int Resolve(string mod, string table, JToken value)
    {
        var def = Tables[table];
        if (value.Type == JTokenType.Integer && (int)value >= def.First && (int)value < def.First + def.Count)
            return (int)value;
        if (value.Type == JTokenType.String)
        {
            var index = entries[table].FindIndex(row => row.Key == mod + ":" + (string)value);
            if (index >= 0) return def.First + def.Count + index;
        }
        throw new InvalidDataException("Unknown " + table + " reference " + value + ".");
    }

    private void CheckSource(string table)
    {
        if (checkedTables.Contains(table)) return;
        var def = Tables[table];
        var path = Path.Combine(folder, def.File + ".txt");
        var text = File.ReadAllText(path, Encoding.Unicode);
        var ids = text.Split('\n').Where(line => !line.Contains("//") && line.Contains("[ID]"))
            .Select(line => line.TrimEnd('\r')).OrderBy(line => line, StringComparer.Ordinal);
        var expected = Enumerable.Range(def.First, def.Count).Select(i => "[ID]" + i).OrderBy(line => line, StringComparer.Ordinal);
        if (!ids.SequenceEqual(expected) || !text.TrimEnd().EndsWith("[EOF]", StringComparison.Ordinal))
            throw new InvalidDataException("Unexpected game catalog layout in " + path + ".");
        checkedTables.Add(table);
    }

    internal string Expand(string filename, string original)
    {
        foreach (var pair in Tables)
            if (filename == "DATA/" + pair.Value.File + ".txt" && entries[pair.Key].Count != 0)
                return original.Insert(original.LastIndexOf("[EOF]", StringComparison.Ordinal),
                    string.Concat(entries[pair.Key].Select(row => row.Text)));
        return original;
    }

    // MGT2 serializes all seven catalogs. A loaded world keeps its own indices
    // even after a pack is reordered or more packs are installed.
    internal sealed class Layout
    {
        public Dictionary<string, string[]> Ids { get; set; } = new();
        public int[] BaseGenres { get; set; } = Array.Empty<int>();
        internal int GenreIndex(string key)
        {
            var index = Ids.TryGetValue("Genres", out var ids) ? Array.IndexOf(ids, key) : -1;
            return index < 0 ? -1 : GenreCount + index;
        }

        internal int Count(string table) => Tables[table].Count + (Ids.TryGetValue(table, out var ids) ? ids.Length : 0);
    }

    internal Layout Snapshot() => new()
    {
        Ids = entries.Where(p => p.Value.Count > 0).ToDictionary(p => p.Key, p => p.Value.Select(e => e.Key).ToArray()),
        BaseGenres = entries["Genres"].Select(e => e.BaseGenre).ToArray()
    };

    internal Layout ReadLayout(string json)
    {
        if (json == null) return new Layout();
        var layout = JsonConvert.DeserializeObject<Layout>(json, new JsonSerializerSettings
            { MissingMemberHandling = MissingMemberHandling.Error, MaxDepth = 8 });
        if (layout?.Ids == null || layout.BaseGenres == null ||
            layout.BaseGenres.Length != (layout.Ids.TryGetValue("Genres", out var genres) ? genres?.Length : 0) ||
            layout.BaseGenres.Any(id => id < 0 || id >= GenreCount))
            throw new InvalidDataException("Invalid content index map.");
        foreach (var pair in layout.Ids)
        {
            if (!entries.TryGetValue(pair.Key, out var list) || pair.Value == null ||
                pair.Value.Distinct(StringComparer.Ordinal).Count() != pair.Value.Length)
                throw new InvalidDataException("Invalid content table " + pair.Key + ".");
            var keys = new HashSet<string>(list.Select(e => e.Key), StringComparer.Ordinal);
            foreach (var key in pair.Value)
                if (!keys.Contains(key)) throw new InvalidDataException("Missing " + pair.Key + " entry " + key + ".");
        }
        return layout;
    }
}
