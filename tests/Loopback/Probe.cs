using System;
using System.IO;
using System.Linq;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using Mgt2.Api;
using Mirror;

// Atomically rename each Mirror batch, preserving order and channel across two processes.
public class Link : Transport
{
    public static string dir = Environment.GetEnvironmentVariable("MP_TEST") + "/";
    public bool server, client, paired;
    int rx, tx;
    public override bool Available() => true;
    public override int GetMaxPacketSize(int channelId = 0) => 512 * 1024;
    public override int GetBatchThreshold(int channelId = 0) => 16000;
    public override bool ClientConnected() => client;
    public override bool ServerActive() => server;
    public override Uri ServerUri() => new Uri("file:///loopback");
    public override string ServerGetClientAddress(int i) => "local";
    public override void ClientConnect(string a) { File.WriteAllText(dir + "client-start", ""); }
    public override void ServerStart() { server = true; File.WriteAllText(dir + "host-start", ""); }
    public override void ServerStop() { server = false; }
    public override void ServerDisconnect(int i) { File.WriteAllText(dir + "reject", ""); }
    public override void ClientDisconnect() { File.WriteAllText(dir + "left", ""); }
    public override void Shutdown() { }
    void Write(ArraySegment<byte> s, int c, string k)
    {
        string path = dir + k + (tx++);
        using (var f = File.Create(path + ".partial")) { f.WriteByte((byte)c); f.Write(s.Array, s.Offset, s.Count); }
        File.Move(path + ".partial", path);
    }
    void Read(string k, Action<ArraySegment<byte>, int> cb)
    {
        for (int i = 0; i < 30 && File.Exists(dir + k + rx); i++)
        {
            var pkt = File.ReadAllBytes(dir + k + (rx++));
            cb(new ArraySegment<byte>(pkt, 1, pkt.Length - 1), pkt[0]);
        }
    }
    public override void ClientSend(ArraySegment<byte> s, int c = 0) => Write(s, c, "c");
    public override void ServerSend(int i, ArraySegment<byte> s, int c = 0) => Write(s, c, "s");
    public override void ServerEarlyUpdate()
    {
        if (!server) return;
        if (!paired && File.Exists(dir + "client-start")) { paired = true; OnServerConnected(42); File.WriteAllText(dir + "ready", ""); }
        if (paired) Read("c", (s, c) => OnServerDataReceived(42, s, c));
    }
    public override void ClientEarlyUpdate()
    {
        if (server) return;
        if (!client && File.Exists(dir + "ready")) { client = true; OnClientConnected(); }
        if (client) Read("s", (s, c) => OnClientDataReceived(s, c));
    }
}
public class Probe : Mod
{
    IModContext ctx;
    bool host;
    string role;
    string F(string key) => Link.dir + key;
    public override void OnLoad(IModContext context)
    {
        ctx = context;
        var path = Environment.GetEnvironmentVariable("MGT2_TEST_PROFILE");
        if (string.IsNullOrEmpty(path) || !Application.persistentDataPath.StartsWith(path + "/", StringComparison.Ordinal)) throw new Exception("Test profile required");
        role = Environment.GetEnvironmentVariable("ROLE");
        host = role == "host";
        var g = GameObject.FindWithTag("Main").GetComponent<mainScript>();
        g.StartCoroutine(Begin(g));
    }
    IEnumerator Begin(mainScript g)
    {
        yield return new WaitForSecondsRealtime(3);
        var m = NetworkManager.singleton;
        ctx.Log("manager=" + m + " transport=" + m.transport + " auth=" + m.authenticator);
        m.transport = Transport.active = m.gameObject.AddComponent<Link>();
        g.multiplayer = true; g.myID = -1; g.playerName = role;
        if (host) g.LoadContent(); else { g.mpCalls_.ResetInit(); g.LoadContent_MultiplayerClient(); }
        var ui = g.guiMain_.uiObjects;
        g.guiMain_.ActivateMenu(ui[201]);
        var menu = ui[201].GetComponent<mpMain>();
        menu.uiObjects[11].GetComponent<InputField>().text = role;
        menu.uiObjects[12].GetComponent<InputField>().text = role + " Studio";
        if (host) menu.StartHost();
        else
        {
            yield return new WaitUntil(() => File.Exists(F("host-start")));
            menu.StartClient_Steam(); m.networkAddress = "localhost"; m.StartClient();
        }
        yield return new WaitUntil(() => g.myID >= 100000 && g.GetComponent<themes>().themes_LEVEL?.Length == 305);
        ctx.Log("player " + g.myID + " topics=305 genres=" + g.GetComponent<genres>().genres_LEVEL.Length);
        File.WriteAllText(F(role + ".lobby"), "");
        if (host)
        {
            yield return new WaitUntil(() => File.Exists(F("client.lobby")));
            yield return new WaitForSecondsRealtime(2);
            menu.BUTTON_StartGame();
        }
        yield return new WaitUntil(() => ui[162].activeSelf);
        yield return new WaitForSecondsRealtime(host ? 1 : 3);
        var ceo = ui[162].GetComponent<Menu_NewGameCEO>();
        ceo.uiObjects[12].GetComponent<InputField>().text = role;
        ceo.s_skills = 0f;
        ceo.BUTTON_RandomPerks();
        ceo.BUTTON_OK();
    }
    public override void OnWorldReady(IGameApi game, bool loaded)
    {
        ctx.Log("ready " + game.IsHost + " " + game.GetTopics().Count + " " + game.GetGenres().Count + " data=" + ctx.GetSaveData() + " loaded=" + loaded);
        if (game.IsHost != host || !game.IsMultiplayer || game.GetTopics().Count != 305 || game.GetGenres().Count != 20) throw new Exception("Incorrect roles or content");
        var main = GameObject.FindWithTag("Main").GetComponent<mainScript>();
        var names = new[] {
            game.GetTopics()[303], game.GetGenres()[19],
            main.GetComponent<gameplayFeatures>().GetName(75),
            main.GetComponent<engineFeatures>().GetName(67),
            main.GetComponent<hardware>().GetName(172),
            main.GetComponent<hardwareFeatures>().GetName(30),
            game.GetEntities(EntityKind.Companies).First(c => c.Id == 100).Name,
            game.GetEntities(EntityKind.Platforms).First(c => c.Id == 134).Name
        };
        ctx.Log("Catalogs " + string.Join(", ", names));
        if (names.Any(string.IsNullOrEmpty) || !main.GetComponent<themes>().themes_FITGENRE[303, 19] ||
            !main.GetComponent<gameplayFeatures>().gameplayFeatures_GOOD[75, 19])
            throw new Exception("Invalid catalog links");
        if (loaded)
        {
            if (ctx.GetSaveData() != "42") throw new Exception("Missing host state");
            File.WriteAllText(F(role + ".done"), "");
            return;
        }
        if (host) main.StartCoroutine(Drive(main));
        else
        {
            try { ctx.SetSaveData("999"); throw new Exception("Client write accepted"); }
            catch (InvalidOperationException) { }
        }
        File.WriteAllText(F(role + ".world"), "");
    }
    public override void OnSharedStateChanged(string json)
    {
        ctx.Log("remote data " + json);
        if (json == "42") File.WriteAllText(F("state"), "");
    }
    public override void OnSaved(int slot) { ctx.Log("saved " + slot); File.WriteAllText(F(role + ".saved"), ""); }
    IEnumerator Drive(mainScript g)
    {
        yield return new WaitUntil(() => File.Exists(F("client.world")));
        g.WochenUpdates();
        yield return new WaitForSecondsRealtime(1);
        ctx.SetSaveData("42");
        yield return new WaitUntil(() => File.Exists(F("state")));
        g.GetComponent<savegameScript>().Save(16);
        yield return new WaitUntil(() => File.Exists(F("client.saved")));
        yield return new WaitForSecondsRealtime(1);
        g.guiMain_.ActivateMenu(g.guiMain_.uiObjects[150]);
        g.guiMain_.uiObjects[150].GetComponent<Menu_LoadGame>().BUTTON_LoadGame(16);
    }
}
