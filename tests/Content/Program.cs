using System;
using System.IO;
using System.Linq;
using System.Text;
using Mgt2.Loader;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static void Reject(Action operation, string reason)
{
    try { operation(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Accepted " + reason);
}

var folder = Directory.CreateTempSubdirectory("pinecone-test-");
try
{
    var tables = new[] { ("Genres", 19), ("Publisher", 100), ("EngineFeatures", 67), ("GameplayFeatures", 75),
        ("Hardware", 172), ("HardwareFeatures", 30), ("Platforms", 133) };
    foreach (var (file, count) in tables)
    {
        var lines = Enumerable.Range(file == "Platforms" ? 1 : 0, count).Select(i => "[ID]" + i);
        File.WriteAllText(Path.Combine(folder.FullName, file + ".txt"),
            "// [ID] comment\r\n" + string.Join("\r\n", lines) + "\r\n[EOF]", Encoding.UTF8);
    }

    var catalog = new ContentCatalog(folder.FullName);
    var sample = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content.json")));
    string Expanded(string table) => catalog.Expand("DATA/" + table + ".txt", "original\r\n[EOF]");
    catalog.Register("alpha", sample);
    var snapshot = JsonConvert.SerializeObject(catalog.Snapshot());
    Check(catalog.Snapshot().Ids.Count == 7, "missing catalog");
    foreach (var (file, count) in tables)
    {
        var id = file == "Platforms" ? 134 : count;
        var result = Expanded(file);
        Check(result.StartsWith("original\r\n[ID]" + id + "\r\n") && result.EndsWith("\r\n[EOF]"), file);
    }
    Check(Expanded("Platforms").Contains("[PUB]100\r\n") && Expanded("Platforms").Contains("[NEED-1]75\r\n"), "forward links");
    Check(Expanded("GameplayFeatures").Contains("[GOOD]<19><4>"), "genre references");
    Check(Expanded("Genres").Contains("[NAME RU]Экспедиция\r\n"), "localization");
    Check(Expanded("EngineFeatures").Contains("[DATE]JUN 1977\r\n"), "date conversion");
    Check(!catalog.ReadLayout(null).Ids.Any(), "legacy save acquired unrelated content");

    void Invalid(string path, JToken value)
    {
        var pack = (JObject)sample.DeepClone();
        pack.SelectToken(path).Replace(value);
        Reject(() => catalog.Register("bad", pack), path);
        Check(JsonConvert.SerializeObject(catalog.Snapshot()) == snapshot, "partial registration after " + path);
    }
    Invalid("Genres[0].Names.EN", "[ID]1");
    Invalid("Genres[0].Names.EN", "test\n[EOF]");
    Invalid("Genres[0].Icon", "../test.png");
    Invalid("Genres[0].Focus", new JArray(1, 2));
    Invalid("Platforms[0].Company", "missing");
    Invalid("Platforms[0].Date", "1976-14");
    Invalid("Hardware[0].Type", 10);
    Invalid("HardwareFeatures[0].Quality", 1.5);
    Invalid("GameplayFeatures[0].GoodGenres", new JArray(19));
    Invalid("GameplayFeatures[0].BadGenres", new JArray("expedition"));
    var duplicate = (JObject)sample.DeepClone();
    ((JArray)duplicate["Genres"]).Add(duplicate["Genres"][0].DeepClone());
    Reject(() => catalog.Register("bad", duplicate), "duplicate genre");
    Reject(() => catalog.Register("bad", JObject.Parse("{'Unknown':[]}")), "unknown table");
    Reject(() => catalog.Register("bad", new JObject()), "empty pack");

    catalog.Register("beta", sample);
    Check(Expanded("Platforms").Contains("[PUB]101\r\n") && Expanded("Platforms").Contains("[NEED-1]76\r\n"), "mod namespaces");
    var saved = JsonConvert.SerializeObject(catalog.Snapshot());
    var reordered = new ContentCatalog(folder.FullName);
    reordered.Register("beta", sample);
    Reject(() => reordered.ReadLayout(saved), "absent mod");
    reordered.Register("alpha", sample);
    Check(reordered.ReadLayout(saved).GenreIndex("alpha:expedition") == 19, "saved order changed");
    Check(reordered.Snapshot().GenreIndex("alpha:expedition") == 20, "wrong fresh order");
    catalog.Remove("beta");
    Check(JsonConvert.SerializeObject(catalog.Snapshot()) == snapshot, "failed entry point rollback");
    File.WriteAllText(Path.Combine(folder.FullName, "Genres.txt"), "[ID]0\r\n[EOF]", Encoding.UTF8);
    Reject(() => new ContentCatalog(folder.FullName).Register("broken", sample), "conflicting game catalog");
    Console.WriteLine("Content API checks passed.");
}
finally
{
    folder.Delete(recursive: true);
}
