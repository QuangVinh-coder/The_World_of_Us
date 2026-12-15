#if GAMEPROJECT3D_PHOTON_FUSION || FUSION2
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using Fusion.Sockets;
using GameProject3D.Domain.Networking;
using UnityEngine;

namespace GameProject3D.Networking
{
    // The official portal import defines FUSION2. The assembly version define also
    // supports an SDK delivered as a Unity package without changing PlayerSettings.
    public sealed class PhotonFusionTransportAdapter : INetworkTransportAdapter, INetworkRunnerCallbacks
    {
        private NetworkRunner runner;
        private int stream;
        private readonly Dictionary<int, PlayerRef> players = new Dictionary<int, PlayerRef>();
        public event Action<int, byte[]> Received;
        public event Action<DisconnectNotice> Disconnected;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() =>
            DedicatedServerBootstrap.FusionFactory = () => new PhotonFusionTransportAdapter();

        public async Task StartAsync(bool server, ushort port, int capacity, string sessionName)
        {
            string applicationId = Environment.GetEnvironmentVariable("PHOTON_FUSION_APP_ID");
            if (string.IsNullOrWhiteSpace(applicationId))
                throw new InvalidOperationException("ERR_PHOTON_APP_ID_MISSING");

            runner = new GameObject("Bakeoff Fusion").AddComponent<NetworkRunner>();
            runner.AddCallbacks(this);
            // Use a fresh in-memory configuration. All local peers must select the same
            // region or they can end up looking for the same room in different regions.
            var options = new StartGameArgs
            {
                GameMode = server ? GameMode.Server : GameMode.Client,
                SessionName = sessionName,
                PlayerCount = capacity,
                IsVisible = false,
                EnableClientSessionCreation = false,
                CustomPhotonAppSettings = new() { AppIdFusion = applicationId, FixedRegion = "asia" }
            };
            if (server)
                options.Address = NetAddress.Any(port);
            StartGameResult result = await runner.StartGame(options);
            if (!result.Ok)
                throw new InvalidOperationException("ERR_FUSION_START");
        }

        public void Send(int peer, byte[] payload)
        {
            // Unique keys prevent two outstanding reliable messages sharing a stream.
            var key = ReliableKey.FromInts(++stream, 0, 0, 0);
            if (runner.IsServer)
                runner.SendReliableDataToPlayer(players[peer], key, payload);
            else
                runner.SendReliableDataToServer(key, payload);
        }

        // Fusion 2.0 and 2.1 use different receive buffer types. Copy while the SDK
        // owns the buffer so the command queue cannot retain recycled network memory.
        public void OnReliableDataReceived(NetworkRunner source, PlayerRef player, ReliableKey key,
            ArraySegment<byte> data) => Deliver(player, data.AsSpan());

        public void OnReliableDataReceived(NetworkRunner source, PlayerRef player, ReliableKey key,
            ReadOnlySpan<byte> data) => Deliver(player, data);

        private void Deliver(PlayerRef player, ReadOnlySpan<byte> data)
        {
            if (data.Length > ProtocolHandshake.MaxPayloadBytes)
            {
                Disconnected(new DisconnectNotice(player.RawEncoded, "ERR_PAYLOAD_TOO_LARGE"));
                return;
            }
            Received(player.RawEncoded, data.ToArray());
        }

        public void OnPlayerJoined(NetworkRunner source, PlayerRef player) => players[player.RawEncoded] = player;

        public void OnPlayerLeft(NetworkRunner source, PlayerRef player)
        {
            players.Remove(player.RawEncoded);
            Disconnected(new DisconnectNotice(player.RawEncoded, "ERR_PEER_LEFT"));
        }

        public void OnConnectRequest(NetworkRunner source, NetworkRunnerCallbackArgs.ConnectRequest request,
            byte[] token) => request.Accept();

        public void OnDisconnectedFromServer(NetworkRunner source, NetDisconnectReason reason) =>
            Disconnected(new DisconnectNotice(-1, "ERR_CONNECTION_STOPPED"));

        public void OnConnectFailed(NetworkRunner source, NetAddress remoteAddress, NetConnectFailedReason reason) =>
            Disconnected(new DisconnectNotice(-1, "ERR_CONNECT_FAILED"));

        public void OnShutdown(NetworkRunner source, ShutdownReason reason) =>
            Disconnected(new DisconnectNotice(-1, "ERR_RUNNER_SHUTDOWN"));

        public void OnHostMigration(NetworkRunner source, HostMigrationToken token) =>
            Disconnected(new DisconnectNotice(-1, "ERR_UNEXPECTED_MIGRATION"));

        public void OnUserSimulationMessage(NetworkRunner source, SimulationMessagePtr message) =>
            Disconnected(new DisconnectNotice(-1, "ERR_UNEXPECTED_MESSAGE"));

        // StartGame supplies readiness. Reliable data carries all workload inputs.
        // There are no replicated scene objects, lobby subscriptions or custom authentication.
        public void OnConnectedToServer(NetworkRunner source) { }
        public void OnInput(NetworkRunner source, NetworkInput input) { }
        public void OnInputMissing(NetworkRunner source, PlayerRef player, NetworkInput input) { }
        public void OnObjectEnterAOI(NetworkRunner source, NetworkObject instance, PlayerRef player) { }
        public void OnObjectExitAOI(NetworkRunner source, NetworkObject instance, PlayerRef player) { }
        public void OnSceneLoadDone(NetworkRunner source) { }
        public void OnSceneLoadStart(NetworkRunner source) { }
        public void OnSessionListUpdated(NetworkRunner source, List<SessionInfo> sessions) { }
        public void OnCustomAuthenticationResponse(NetworkRunner source, Dictionary<string, object> data) { }
        public void OnReliableDataProgress(NetworkRunner source, PlayerRef player, ReliableKey key, float progress) { }

        public void Dispose()
        {
            if (runner == null)
                return;
            runner.RemoveCallbacks(this);
            _ = runner.Shutdown();
        }
    }
}
#endif
