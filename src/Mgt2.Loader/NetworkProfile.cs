#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Mgt2.Loader;

internal enum ModMode { SinglePlayer, Client, Synchronized }

internal static class NetworkProfile
{
    internal const string LobbyKey = "pinecone.mp.v1";
    internal const string SaveKey = "pinecone.multiplayer.v1";

    internal static ModMode Mode(string? value, bool code, bool content)
    {
        var mode = value switch
        {
            null => code ? ModMode.SinglePlayer : ModMode.Synchronized,
            "SinglePlayer" => ModMode.SinglePlayer,
            "Client" => ModMode.Client,
            "Synchronized" => ModMode.Synchronized,
            _ => throw new InvalidDataException("Unknown Multiplayer mode.")
        };
        if (content && mode == ModMode.Client)
            throw new InvalidDataException("Client mods cannot add content.");
        return mode;
    }

    // Length-prefixed fields prevent ambiguity even for empty or multiline settings.
    internal static string Digest(IEnumerable<string> fields)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, new UTF8Encoding(false, true), true))
            foreach (var field in fields) writer.Write(field);
        buffer.Position = 0;
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(buffer));
    }

    internal static string FileHash(string path)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(file));
    }

    internal static string Package(string id, string version, string manifest, string entry, string content,
        IEnumerable<KeyValuePair<string, string>> settings)
        => Digest(new[] { id, version, manifest, entry, content }.Concat(settings
            .OrderBy(p => p.Key, StringComparer.Ordinal).SelectMany(p => new[] { p.Key, p.Value })));

    internal static string Create(string loader, string build, string layout, IReadOnlyList<string> packages)
        => packages.Count == 0 ? "" : Digest(new[] { LobbyKey, loader, build, layout }.Concat(packages));

    internal static bool Matches(string local, string? remote) =>
        string.Equals(local, remote ?? "", StringComparison.Ordinal);
}
