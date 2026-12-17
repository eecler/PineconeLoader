#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace Mgt2.Loader
{
    internal sealed class ModManifest
    {
        private static readonly Regex IdFormat = new Regex(@"^[a-z0-9][a-z0-9._-]{0,79}\z", RegexOptions.CultureInvariant);

        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public string? Multiplayer { get; set; }
        internal ModMode Mode => NetworkProfile.Mode(Multiplayer, Entry != null, Content != null);
        public string? Entry { get; set; }
        public string? Type { get; set; }
        public string? Content { get; set; }
        public string[] GameVersions { get; set; } = Array.Empty<string>();
        public Dependency[] Dependencies { get; set; } = Array.Empty<Dependency>();
        public Dependency[] Incompatibilities { get; set; } = Array.Empty<Dependency>();
        public OptionDefinition[] Settings { get; set; } = Array.Empty<OptionDefinition>();

        internal static bool ValidId(string? id) => id != null && IdFormat.IsMatch(id);

        public static ModManifest Read(string path)
        {
            if (new FileInfo(path).Length > 256_000)
                throw new InvalidDataException("Manifest exceeds 256 KB.");
            var manifest = JsonConvert.DeserializeObject<ModManifest>(File.ReadAllText(path),
                new JsonSerializerSettings { MaxDepth = 16 });
            if (manifest == null || !ValidId(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Name)
                || !System.Version.TryParse(manifest.Version, out _))
                throw new InvalidDataException("Manifest requires a stable Id, a Name and a numeric Version.");
            if (manifest.GameVersions == null || manifest.GameVersions.Length == 0 ||
                manifest.GameVersions.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("GameVersions must list the supported in-game build labels.");
            if (manifest.Entry == null && manifest.Content == null ||
                manifest.Entry != null && string.IsNullOrWhiteSpace(manifest.Type))
                throw new InvalidDataException("Provide Entry and Type, or provide Content.");
            _ = manifest.Mode;
            foreach (var rule in (manifest.Dependencies ?? throw new InvalidDataException("Null dependencies."))
                         .Concat(manifest.Incompatibilities ?? throw new InvalidDataException("Null incompatibilities.")))
            {
                if (rule == null || !ValidId(rule.Id) || rule.Id == manifest.Id)
                    throw new InvalidDataException("Invalid dependency or incompatibility ID.");
                rule.Validate();
            }
            if (manifest.Dependencies.Select(rule => rule.Id).Distinct().Count() != manifest.Dependencies.Length)
                throw new InvalidDataException("Duplicate dependency ID.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var option in manifest.Settings ?? throw new InvalidDataException("Null settings."))
            {
                if (option == null || !ValidId(option.Key) || !keys.Add(option.Key) ||
                    string.IsNullOrWhiteSpace(option.Label) || !option.Accepts(option.Default))
                    throw new InvalidDataException("Invalid or duplicate setting key, kind or default.");
            }
            return manifest;
        }
    }

    internal sealed class Dependency
    {
        public string Id { get; set; } = "";
        public string? MinVersion { get; set; }
        public string? BeforeVersion { get; set; }

        internal void Validate()
        {
            if (MinVersion != null && !Version.TryParse(MinVersion, out _) ||
                BeforeVersion != null && !Version.TryParse(BeforeVersion, out _) ||
                MinVersion != null && BeforeVersion != null && Version.Parse(MinVersion) >= Version.Parse(BeforeVersion))
                throw new InvalidDataException("Invalid version interval for " + Id + ".");
        }

        internal bool Matches(string version)
        {
            var parsed = Version.Parse(version);
            return (MinVersion == null || parsed >= Version.Parse(MinVersion)) &&
                   (BeforeVersion == null || parsed < Version.Parse(BeforeVersion));
        }

        public override string ToString() => Id
            + (MinVersion == null ? "" : " ≥ " + MinVersion)
            + (BeforeVersion == null ? "" : " < " + BeforeVersion);
    }

    internal sealed class OptionDefinition
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Kind { get; set; } = "text";
        public string Default { get; set; } = "";

        internal bool Accepts(string? value)
        {
            if (value == null || value.Length > 8192)
                return false;
            switch (Kind)
            {
                case "text": return true;
                case "bool": return bool.TryParse(value, out _);
                case "int": return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
                case "float":
                    return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                        && !double.IsNaN(number) && !double.IsInfinity(number);
                default: return false;
            }
        }
    }

    internal sealed class ModOption
    {
        public string Key { get; }
        public string Label { get; }
        public string Kind { get; }
        public string Value { get; }

        internal ModOption(string key, string label, string kind, string value)
        {
            Key = key;
            Label = label;
            Kind = kind;
            Value = value;
        }
    }

    internal sealed class ModInfo
    {
        internal ModManifest? Manifest { get; }
        internal string Folder { get; }
        internal string Fingerprint { get; set; } = "";
        internal ModContext? Context { get; set; }
        internal Mgt2.Api.Mod? Instance { get; set; }
        public string Id { get; }
        public string Name => Manifest?.Name ?? Path.GetFileName(Folder);
        public string Description => Manifest?.Description ?? "";
        public string Author => Manifest?.Author ?? "";
        public string Version => Manifest?.Version ?? "";
        public string Status { get; internal set; } = "Discovered";
        public string Error { get; internal set; } = "";
        public IReadOnlyList<string> Dependencies => Manifest?.Dependencies.Select(rule => rule.ToString()).ToArray()
            ?? Array.Empty<string>();
        public IReadOnlyList<string> Incompatibilities => Manifest?.Incompatibilities.Select(rule => rule.ToString()).ToArray()
            ?? Array.Empty<string>();
        public IReadOnlyList<ModOption> Options { get; internal set; } = Array.Empty<ModOption>();

        internal ModInfo(string folder, ModManifest? manifest, string? error = null)
        {
            Folder = folder;
            Manifest = manifest;
            Id = manifest?.Id ?? "invalid:" + Path.GetFileName(folder);
            if (error != null)
            {
                Status = "Invalid";
                Error = error;
            }
        }
    }
}
