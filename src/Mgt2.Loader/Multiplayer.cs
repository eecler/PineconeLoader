using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Mirror;
using Steamworks;
using UnityEngine;

namespace Mgt2.Loader;

// Steam gives early feedback. Mirror is the admission point even for direct connections.
internal static class Multiplayer
{
    internal static ModHost Host { get; private set; }
    internal static string Profile { get; private set; } = "";
    internal static mainScript Game => GameObject.FindWithTag("Main").GetComponent<mainScript>();

    internal static void Install(ModHost host, Harmony harmony)
    {
        Host = host;
        void Before(Type type, string name, string handler)
        {
            var method = AccessTools.DeclaredMethod(type, name, Type.EmptyTypes)
                ?? throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(Multiplayer), handler));
        }
        harmony.Patch(AccessTools.Method(typeof(mpCalls), nameof(mpCalls.AddPlayerNew)),
            postfix: new HarmonyMethod(typeof(Multiplayer), nameof(BindPlayer)));
        Before(typeof(Menu_Start), nameof(Menu_Start.BUTTON_Multiplayer), nameof(Prepare));
        Before(typeof(Menu_Start), nameof(Menu_Start.BUTTON_MultiplayerJoin), nameof(Prepare));
        Before(typeof(mpMain), nameof(mpMain.BUTTON_StartClient), nameof(Prepare));
        Before(typeof(NetworkManager), nameof(NetworkManager.StartHost), nameof(Configure));
        Before(typeof(NetworkManager), nameof(NetworkManager.StartClient), nameof(Configure));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SteamLobby), "OnLobbyCreated"),
            postfix: new HarmonyMethod(typeof(Multiplayer), nameof(Created)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SteamLobby), "OnLobbyEntered"),
            prefix: new HarmonyMethod(typeof(Multiplayer), nameof(Entering)));
        // This Mirror build includes unauthenticated connections in SendToAll.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NetworkConnection), "Send",
                new[] { typeof(ArraySegment<byte>), typeof(int) }),
            prefix: new HarmonyMethod(typeof(Multiplayer), nameof(AllowSend)));
    }

    // Capture the server-assigned slot before gameplay messages update player_mp.
    internal static readonly Dictionary<int, (NetworkConnectionToClient Peer, int Company)> Slots = new();
    private static void BindPlayer(int __0, int __result)
    {
        if (__result >= 0 && NetworkServer.connections.TryGetValue(__0, out var peer))
            Slots[__0] = (peer, __result);
    }

    private static bool AllowSend(NetworkConnection __instance, ArraySegment<byte> __0)
    {
        if (Profile.Length == 0 || __instance.isAuthenticated) return true;
        // mpMain may also send player info while the client is still waiting for a reply.
        ushort allowed = __instance is NetworkConnectionToClient
            ? NetworkMessageId<ProfileReply>.Id : NetworkMessageId<ProfileRequest>.Id;
        return __0.Count >= 2 && BitConverter.ToUInt16(__0.Array, __0.Offset) == allowed;
    }

    internal static void Error(string detail)
    {
        Host.Log("[multiplayer] " + detail);
        var game = Game;
        game.guiMain_.MessageBox((game.GetComponent<settingsScript>().language == 9
            ? "PineconeLoader — проверьте моды, их версии и настройки.\n"
            : "PineconeLoader — check mods, versions and settings.\n") + detail, closeMenu: false);
    }

    internal static void Abort(string id)
    {
        var manager = NetworkManager.singleton;
        if (NetworkServer.activeHost) manager.StopHost();
        else if (NetworkClient.active) manager.StopClient();
        Error("Synchronized mod stopped: " + id);
    }

    internal static void Publish(string id, string json, bool loading = false)
    {
        SharedState.Validate(json);
        foreach (var peer in NetworkServer.connections.Values)
            if (peer.isAuthenticated && peer != NetworkServer.localConnection)
                peer.Send(new StateUpdate { Id = id, Json = json, Loading = loading });
    }

    private static bool Prepare()
    {
        try
        {
            Profile = Host.SessionProfile(Game);
            Host.Log("[multiplayer] Profile " + (Profile.Length == 0 ? "vanilla" : Profile));
            return true;
        }
        catch (Exception e) { Error(e.Message); return false; }
    }

    private static bool Configure(NetworkManager __instance)
    {
        if (__instance is not networkNew) return true;
        if (!Prepare()) return false;
        if (Profile.Length == 0) return true;
        if (__instance.authenticator && __instance.authenticator is not ModAuthenticator)
        {
            Error("A different network authenticator is active.");
            return false;
        }
        if (!__instance.authenticator)
            __instance.authenticator = __instance.gameObject.AddComponent<ModAuthenticator>();
        return true;
    }

    private static void Created(LobbyCreated_t __0)
    {
        if (__0.m_eResult != EResult.k_EResultOK || Profile.Length == 0) return;
        var id = new CSteamID(__0.m_ulSteamIDLobby);
        if (Host.PackageSummary.Length != 0)
            SteamMatchmaking.SetLobbyData(id, NetworkProfile.SummaryKey, Host.PackageSummary);
        if (!SteamMatchmaking.SetLobbyData(id, NetworkProfile.LobbyKey, Profile))
            Error("Steam could not publish the mod profile.");
    }

    private static bool Entering(SteamLobby __instance, LobbyEnter_t __0)
    {
        if (NetworkServer.active || __instance.mpCalls_.isServer) return true;
        var id = new CSteamID(__0.m_ulSteamIDLobby);
        var prepared = Prepare();
        if (prepared && NetworkProfile.Matches(Profile, SteamMatchmaking.GetLobbyData(id, NetworkProfile.LobbyKey)))
            return true;
        var difference = NetworkProfile.Difference(Host.PackageSummary,
            SteamMatchmaking.GetLobbyData(id, NetworkProfile.SummaryKey));
        SteamMatchmaking.LeaveLobby(id);
        Game.guiMain_.uiObjects[461].GetComponent<mpLobbyList>().RefreshLobbyList();
        if (prepared)
            Error(string.IsNullOrEmpty(difference)
                ? (Host.Game.LanguageIndex == 9 ? "Профили лобби и клиента не совпадают." : "Steam lobby profile mismatch.")
                : difference.Substring(0, Math.Min(130, difference.Length)));
        return false;
    }
}

internal struct ModRequest : NetworkMessage { public string Id, Command; }
internal struct StateUpdate : NetworkMessage { public string Id, Json; public bool Loading; }
internal struct ProfileRequest : NetworkMessage { public string Value; }
internal struct ProfileReply : NetworkMessage { public string Value; }

internal sealed class ModAuthenticator : NetworkAuthenticator
{
    private readonly HashSet<NetworkConnectionToClient> pending = new();
    private NetworkConnection waiting;
    private readonly Dictionary<int,(float Start,int Count)> requests = new();

    private bool Admit(int peer)
    {
        float now = Time.realtimeSinceStartup;
        if (!requests.TryGetValue(peer,out var window) || now-window.Start >= 1f)
            window = (now,0);
        if (window.Count >= 12) return false;
        requests[peer] = (window.Start,window.Count+1);
        return true;
    }

    public override void OnStartServer()
    {
        Multiplayer.Slots.Clear();
        Reader<ModRequest>.read = r => new ModRequest { Id = r.ReadString(), Command = r.ReadString() };
        NetworkServer.RegisterHandler<ModRequest>((peer, m) =>
        {
            if (!peer.isAuthenticated || string.IsNullOrEmpty(m.Command) || m.Command.Length > 160 ||
                !Multiplayer.Slots.TryGetValue(peer.connectionId, out var slot) || slot.Peer != peer || !Admit(peer.connectionId) ||
                Multiplayer.Game.mpLobbyOpen || Multiplayer.Game.mpCalls_.FindPlayer(slot.Company) == null) return;
            Multiplayer.Host.Command(m.Id, slot.Company, m.Command);
        });
        Writer<StateUpdate>.write = (w, m) => { w.WriteString(m.Id); w.WriteString(m.Json); w.WriteBool(m.Loading); };
        Writer<ProfileReply>.write = (w, m) => w.WriteString(m.Value);
        Reader<ProfileRequest>.read = r => new ProfileRequest { Value = r.ReadString() };
        NetworkServer.RegisterHandler<ProfileRequest>(Receive, requireAuthentication: false);
    }

    public override void OnStartClient()
    {
        Multiplayer.Host.RemoteState.Clear();
        Writer<ModRequest>.write = (w, m) => { w.WriteString(m.Id); w.WriteString(m.Command); };
        Reader<StateUpdate>.read = r => new StateUpdate { Id = r.ReadString(), Json = r.ReadString(), Loading = r.ReadBool() };
        NetworkClient.RegisterHandler<StateUpdate>(m => Multiplayer.Host.ReceiveSharedState(m.Id, m.Json, m.Loading));
        Writer<ProfileRequest>.write = (w, m) => w.WriteString(m.Value);
        Reader<ProfileReply>.read = r => new ProfileReply { Value = r.ReadString() };
        NetworkClient.RegisterHandler<ProfileReply>(Reply, requireAuthentication: false);
    }

    public override void OnServerAuthenticate(NetworkConnectionToClient conn)
    {
        if (conn == NetworkServer.localConnection) ServerAccept(conn);
        else if (pending.Add(conn)) StartCoroutine(Expire(conn));
    }

    private IEnumerator Expire(NetworkConnectionToClient conn)
    {
        yield return new WaitForSecondsRealtime(12);
        if (pending.Remove(conn) && NetworkServer.connections.TryGetValue(conn.connectionId, out var live) && live == conn)
            ServerReject(conn);
    }

    private void Receive(NetworkConnectionToClient conn, ProfileRequest request)
    {
        if (!pending.Remove(conn) || !Multiplayer.Game.mpLobbyOpen ||
            !NetworkProfile.Matches(Multiplayer.Profile, request.Value))
        {
            Multiplayer.Host.Log("[multiplayer] Rejected incompatible or unexpected client.");
            ServerReject(conn);
            return;
        }
        // Reliable channel ordering puts acceptance before MGT2's ID and catalog messages.
        conn.Send(new ProfileReply { Value = Multiplayer.Profile });
        ServerAccept(conn);
    }

    public override void OnClientAuthenticate()
    {
        if (NetworkServer.activeHost) { ClientAccept(); return; }
        waiting = NetworkClient.connection;
        NetworkClient.Send(new ProfileRequest { Value = Multiplayer.Profile });
        StartCoroutine(Timeout(waiting));
    }

    private IEnumerator Timeout(NetworkConnection conn)
    {
        yield return new WaitForSecondsRealtime(12);
        if (waiting == conn && NetworkClient.connection == conn)
        {
            waiting = null;
            ClientReject();
            Multiplayer.Error("Mod check timed out.");
        }
    }

    private void Reply(ProfileReply reply)
    {
        bool accepted = waiting != null && waiting == NetworkClient.connection &&
            NetworkProfile.Matches(Multiplayer.Profile, reply.Value);
        waiting = null;
        if (accepted) ClientAccept();
        else ClientReject();
    }

    public override void OnStopServer()
    {
        pending.Clear();
        requests.Clear();
        Multiplayer.Slots.Clear();
        NetworkServer.UnregisterHandler<ModRequest>();
        NetworkServer.UnregisterHandler<ProfileRequest>();
    }

    public override void OnStopClient()
    {
        waiting = null;
        Multiplayer.Host.RemoteState.Clear();
        NetworkClient.UnregisterHandler<StateUpdate>();
        NetworkClient.UnregisterHandler<ProfileReply>();
    }
}
