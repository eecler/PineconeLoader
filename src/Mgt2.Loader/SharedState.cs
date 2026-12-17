#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Mgt2.Loader;

// The connection survives a scene change. The client's ES3 slot must never
// overwrite a newer value received from the host while the office was loading.
internal sealed class SharedState
{
    private readonly Dictionary<string, string?> latest = new();

    internal static void Validate(string? json)
    {
        if (json == null) return;
        if (Encoding.UTF8.GetByteCount(json) > 32768)
            throw new InvalidDataException("Shared mod state exceeds 32 KiB.");
        JToken.Parse(json);
    }

    internal void Receive(string id, string? json)
    {
        Validate(json);
        latest[id] = json;
    }

    internal void Apply(string id, Dictionary<string, string> data)
    {
        if (latest.TryGetValue(id, out var value) && value != null) data[id] = value;
        else data.Remove(id);
    }

    internal void Clear() => latest.Clear();
}
