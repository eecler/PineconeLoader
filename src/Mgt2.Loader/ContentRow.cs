using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Mgt2.Loader;

internal sealed class ContentRow
{
    private readonly JObject fields;
    private readonly Func<string, JToken, int> resolve;
    private readonly StringBuilder text = new();
    private static readonly string[] Months = "JAN FEB MAR APR MAY JUN JUL AUG SEP OCT NOV DEC".Split(' ');
    private const string Languages = "EN GE TU CH FR ES KO PB HU RU CT PL CZ AR IT JA UA TH";

    internal ContentRow(JObject fields, int id, Func<string, JToken, int> resolve)
    {
        this.fields = fields;
        this.resolve = resolve;
        fields.Remove("Id");
        Write("ID", id);
    }

    // Each native ParseData removes the last character after splitting on LF.
    private void Write(string tag, object value) => text.Append('[').Append(tag).Append(']')
        .Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append("\r\n");

    private JToken Take(string name)
    {
        var token = fields[name];
        fields.Remove(name);
        return token;
    }

    private static int Number(JToken token, string name, int min, int max)
    {
        if (token?.Type != JTokenType.Integer || (int)token < min || (int)token > max)
            throw new InvalidDataException(name + " must be an integer from " + min + " to " + max + ".");
        return (int)token;
    }

    private void Int(string name, string tag, int min, int max, int? fallback = null)
    {
        var token = Take(name);
        Write(tag, token == null && fallback.HasValue ? fallback.Value : Number(token, name, min, max));
    }

    private bool Flag(string name, bool fallback = false)
    {
        var token = Take(name);
        if (token == null) return fallback;
        if (token.Type != JTokenType.Boolean) throw new InvalidDataException(name + " must be boolean.");
        return (bool)token;
    }

    private void Localize(string name, string tag, string languages, bool required = true)
    {
        var token = Take(name);
        if (token == null && !required)
        {
            Write(tag + " EN", "");
            return;
        }
        if (token is not JObject labels || labels["EN"] == null)
            throw new InvalidDataException(name + ".EN is required.");
        foreach (var label in labels.Properties())
        {
            var value = label.Value.Type == JTokenType.String ? (string)label.Value : null;
            if (!languages.Split(' ').Contains(label.Name) || string.IsNullOrWhiteSpace(value) ||
                value.Any(char.IsControl) || value.IndexOfAny(new[] { '[', ']', '<', '>' }) >= 0 || value.Contains("//"))
                throw new InvalidDataException("Unsupported language or invalid text in " + name + "." + label.Name + ".");
            Write(tag + " " + label.Name, value);
        }
    }

    private void Icon(string tag, string fallback)
    {
        var token = Take("Icon");
        if (token == null) Write(tag, fallback);
        else if (token.Type == JTokenType.String && Regex.IsMatch((string)token, @"^[a-zA-Z0-9_-][a-zA-Z0-9 ._-]*\.png\z"))
            Write(tag, (string)token);
        else throw new InvalidDataException("Icon must be a PNG filename.");
    }

    private DateTime Date(string name, string tag)
    {
        var token = Take(name);
        if (token?.Type != JTokenType.String || !DateTime.TryParseExact((string)token, "yyyy-MM",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date.Year < 1976)
            throw new InvalidDataException(name + " must be YYYY-MM from 1976-01.");
        Write(tag, Months[date.Month - 1] + " " + date.Year);
        return date;
    }

    private void Reference(string name, string tag, string target)
    {
        var token = Take(name);
        if (token != null) Write(tag, resolve(target, token));
    }

    private int[] Genres(string name, string tag)
    {
        var token = Take(name);
        if (token == null) return Array.Empty<int>();
        if (token is not JArray list) throw new InvalidDataException(name + " must be an array.");
        var ids = list.Select(value => resolve("Genres", value)).Distinct().ToArray();
        Write(tag, string.Concat(ids.Select(id => "<" + id + ">")));
        return ids;
    }

    private void Vector(string name, string tags, int max, int[] defaults, int? sum = null)
    {
        var token = Take(name);
        var values = defaults;
        if (token != null)
        {
            if (token is not JArray array || array.Count != defaults.Length)
                throw new InvalidDataException(name + " requires " + defaults.Length + " integers.");
            values = array.Select(value => Number(value, name, 0, max)).ToArray();
            if (sum.HasValue && values.Sum() != sum.Value)
                throw new InvalidDataException(name + " must total " + sum + ".");
        }
        var keys = tags.Split(' ');
        for (int i = 0; i < values.Length; i++) Write(keys.Length == 1 ? tags + i : keys[i], values[i]);
    }

    internal string Compile(string table, out int baseGenre)
    {
        baseGenre = 0;
        var date = Date("Date", "DATE");
        if (table is "Companies" or "Platforms")
        {
            if (fields["EndDate"] != null && Date("EndDate", "DATE END") <= date)
                throw new InvalidDataException("EndDate must follow Date.");
            Localize("Names", "NAME", table == "Companies" ? "EN GE TU CH FR JA UA TH" : "EN GE TU CH FR HU PL JA UA TH");
        }
        else
        {
            Localize("Names", "NAME", Languages);
            Localize("Descriptions", "DESC", Languages, false);
            Int("ResearchPoints", "RES POINTS", 0, 10000000, 0);
        }
        if (table != "Companies")
        {
            Int("Price", "PRICE", 0, 500000000, 0);
            Int("DevCosts", "DEV COSTS", 0, 500000000, 0);
        }
        if (table is "EngineFeatures" or "Hardware" or "Platforms")
            Int("TechLevel", "TECHLEVEL", 1, 9);
        if (table is "Hardware" or "HardwareFeatures")
        {
            var stationary = Flag("StationaryOnly");
            var handheld = Flag("HandheldOnly");
            if (stationary && handheld) throw new InvalidDataException("Conflicting hardware restrictions.");
            if (stationary) Write("ONLY_STATIONARY", "");
            if (handheld) Write("ONLY_HANDHELD", "");
        }
        if (table is "Hardware" or "Platforms")
        {
            Reference("RequiresFeature", "NEED-1", "GameplayFeatures");
            Reference("RequiresFeature2", "NEED-2", "GameplayFeatures");
        }

        switch (table)
        {
            case "Genres":
                baseGenre = Number(Take("BaseGenre"), "BaseGenre", 0, ContentCatalog.GenreCount - 1);
                Icon("PIC", "iconSkill.png");
                Write("TGROUP", "<KID><TEEN><ADULT><OLD><ALL>");
                Genres("Combinations", "GENRE COMB");
                Vector("Priorities", "GAMEPLAY GRAPHIC SOUND CONTROL", 100, new[] { 30, 30, 20, 20 }, 100);
                Vector("Focus", "FOCUS", 10, new[] { 5, 5, 5, 5, 5, 5, 5, 5 }, 40);
                Vector("Alignment", "ALIGN", 10, new[] { 5, 5, 5 });
                Vector("PlatformFit", "P_PC P_CONSOLE P_HANDHELD P_PHONE P_ARCADE", 100, new[] { 100, 100, 100, 100, 100 });
                break;
            case "Companies":
                Int("Logo", "PIC", 1, 196, 1);
                Write("DEVELOPER", Flag("Developer", true) ? "true" : "false");
                Write("PUBLISHER", Flag("Publisher", true) ? "true" : "false");
                Int("Market", "MARKET", 0, 100, 50);
                Int("Share", "SHARE", 1, 100, 10);
                Int("Speed", "SPEED", 0, 10, 0);
                Int("Value", "COMVAL", 1, 1000000000, 10000000);
                Int("Country", "COUNTRY", 0, 15, 0);
                Write("GENRE", resolve("Genres", Take("Genre") ?? new JValue(0)));
                break;
            case "Platforms":
                Int("Type", "TYP", 0, 4);
                Int("Units", "UNITS", 1, 500000000);
                Int("Complexity", "COMPLEX", 0, 2, 0);
                Write("INTERNET", Flag("Internet") ? 1 : 0);
                Localize("Manufacturers", "MANUFACTURER", "EN GE TU CH FR HU PL JA UA TH");
                Reference("Company", "PUB", "Companies");
                Icon("PIC-1", "missing.png");
                Write("END", "");
                break;
            case "GameplayFeatures":
            case "EngineFeatures":
                Int("Type", "TYP", 0, table == "EngineFeatures" ? 3 : 6);
                Icon("PIC", "");
                Vector("Points", "GAMEPLAY GRAPHIC SOUND TECH", 1000000, new[] { 0, 0, 0, 0 });
                if (table == "EngineFeatures") break;
                var good = Genres("GoodGenres", "GOOD");
                var bad = Genres("BadGenres", "BAD");
                if (good.Intersect(bad).Any()) throw new InvalidDataException("Conflicting genre preferences.");
                if (Flag("Internet")) Write("INTERNET", "");
                if (Flag("NoMobile")) Write("NO_MOBILE", "");
                if (Flag("NoArcade")) Write("NO_ARCADE", "");
                break;
            case "Hardware":
                Int("Type", "TYP", 0, 9);
                Icon("PIC", "");
                break;
            case "HardwareFeatures":
                Int("Quality", "QUALITY", 1, 100);
                Icon("PIC", "");
                if (Flag("Internet")) Write("NEEDINTERNET", "");
                break;
        }
        if (fields.HasValues) throw new InvalidDataException("Unknown field " + fields.Properties().First().Name + ".");
        return text.ToString();
    }
}
