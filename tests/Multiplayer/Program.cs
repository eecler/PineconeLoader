using Mgt2.Loader;
using static Mgt2.Loader.NetworkProfile;

void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

void Reject(Action action)
{
    try { action(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Invalid input was accepted");
}

Check(Mode(null, true, false) == ModMode.SinglePlayer, "Legacy code");
Check(Mode(null, false, true) == ModMode.Synchronized, "JSON defaults");
Check(Mode("Client", true, false) == ModMode.Client, "Client only");
Reject(() => Mode("Client", true, true));
Reject(() => Mode("Unknown", true, false));
var options = new Dictionary<string, string> { ["z"] = "1", ["a"] = "2" };
string Pack(string file = "dll", string content = "json", string version = "1.0")
    => Package("pack", version, "manifest", file, content, options);
var first = Pack();
Check(first == Package("pack", "1.0", "manifest", "dll", "json", options.Reverse()), "Setting order");
Check(first != Pack("dll2") && first != Pack(content: "other") && first != Pack(version: "1.1"), "Files and version");
options["a"] = "3";
Check(first != Pack(), "Settings");
Check(Digest(["ab", "c"]) != Digest(["a", "bc"]), "Field boundaries");
var host = Create("1", "game", "ids", [first, Pack()]);
Check(Matches(host, Create("1", "game", "ids", [first, Pack()])), "Same peers");
Check(!Matches(host, Create("1", "game", "ids", [Pack(), first])), "Order");
Check(!Matches(host, Create("1", "game", "other", [first, Pack()])), "IDs");
Check(!Matches(host, Create("2", "game", "ids", [first, Pack()])), "Loader");
Check(!Matches(host, Create("1", "build", "ids", [first, Pack()])), "Build");
Check(!Matches(host, null) && !Matches("", host) && Matches(Create("1", "game", "", []), null), "Vanilla");
Console.WriteLine("Multiplayer profiles passed");

var state = new SharedState();
var slot = new Dictionary<string, string> { ["local"] = "0", ["shared"] = "1" };
state.Receive("shared", "2");
state.Receive("shared", "3");
state.Apply("shared", slot);
Check(slot["shared"] == "3" && slot["local"] == "0", "Remote state wins after scene load");
state.Receive("shared", null);
state.Apply("shared", slot);
Check(!slot.ContainsKey("shared"), "Delete");
state.Receive("shared", "4");
state.Clear();
state.Apply("shared", slot);
Check(!slot.ContainsKey("shared"), "Reconnect");
Reject(() => state.Receive("shared", "\"" + new string('я', 16384) + "\""));
try { state.Receive("shared", "{"); throw new Exception("Invalid JSON accepted"); }
catch (Newtonsoft.Json.JsonException) { }
Console.WriteLine("Shared mod state passed");
Check(Difference("pack@1.0", "pack@1.0,extra@2.0") == "extra@2.0", "Missing mod");
Check(Difference("pack@1.0", "pack@2.0") == "pack@2.0", "Host version");
Check(Difference("pack@1.0", "<color>") == null, "Reject lobby markup");
Check(Summary([new string('a', 2001)]) == "", "Bound lobby metadata");
Console.WriteLine("Lobby diagnostics passed");
