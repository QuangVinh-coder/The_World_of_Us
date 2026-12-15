#if GAMEPROJECT3D_FISHNET
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using FishNet.Broadcast;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Managing.Server;
using FishNet.Transporting;
using FishNet.Transporting.Tugboat;
using GameProject3D.Domain.Networking;
using UnityEngine;

namespace GameProject3D.Networking
{
    public struct BakeoffBroadcast : IBroadcast
    {
        public byte[] Payload;
    }

    public sealed class FishNetTransportAdapter : INetworkTransportAdapter
    {
        private NetworkManager manager;
        private bool isServer;
        private readonly TaskCompletionSource<bool> connected = new TaskCompletionSource<bool>();
        public event Action<int, byte[]> Received;
        public event Action<DisconnectNotice> Disconnected;

        // Keep the optional assembly downstream of the harness. Removing the package
        // excludes this entire assembly without introducing a dependency cycle.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() =>
            DedicatedServerBootstrap.FishNetFactory = () => new FishNetTransportAdapter();

        public Task StartAsync(bool server, ushort port, int capacity, string sessionName)
        {
            isServer = server;
            var root = new GameObject("Bakeoff FishNet");
            root.SetActive(false);
            // Both processes are headless. Disable automatic hosting before Awake,
            // otherwise every client would try to bind the server port.
            var authority = root.AddComponent<ServerManager>();
            authority.SetStartOnHeadless(false);
            manager = root.AddComponent<NetworkManager>();
            manager.SpawnablePrefabs = ScriptableObject.CreateInstance<SinglePrefabObjects>();
            root.SetActive(true);
            manager.TimeManager.SetTickRate(AuthoritativeSessionSimulator.TargetTickRateHz);
            // Match the harness polling frequency. FishNet otherwise changes the rate on connect.
            authority.SetFrameRate(AuthoritativeSessionSimulator.TargetTickRateHz * 2);
            manager.ClientManager.SetFrameRate(AuthoritativeSessionSimulator.TargetTickRateHz * 2);
            var transport = (Tugboat)manager.TransportManager.Transport;
            transport.SetPort(port);
            if (server)
            {
                transport.SetServerBindAddress("127.0.0.1", IPAddressType.IPv4);
                transport.SetServerBindAddress("::1", IPAddressType.IPv6);
                transport.SetMaximumClients(capacity);
                authority.RegisterBroadcast<BakeoffBroadcast>((connection, message, channel) =>
                    Received(connection.ClientId, message.Payload));
                authority.OnRemoteConnectionState += (connection, change) =>
                {
                    if (change.ConnectionState == RemoteConnectionState.Stopped)
                        Disconnected(new DisconnectNotice(change.ConnectionId, "ERR_PEER_LEFT"));
                };
                authority.OnServerConnectionState += change => ObserveState(change.ConnectionState, true);
                StartServer();
            }
            else
            {
                manager.ClientManager.RegisterBroadcast<BakeoffBroadcast>((message, channel) =>
                    Received(0, message.Payload));
                manager.ClientManager.OnAuthenticated += () => connected.TrySetResult(true);
                manager.ClientManager.OnClientConnectionState += change => ObserveState(change.ConnectionState, false);
                if (!manager.ClientManager.StartConnection("127.0.0.1", port))
                    throw new InvalidOperationException("ERR_CLIENT_START");
            }
            return connected.Task;
        }

        private void ObserveState(LocalConnectionState state, bool server)
        {
            if (server && state == LocalConnectionState.Started)
                connected.TrySetResult(true);
            if (state == LocalConnectionState.Stopped)
            {
                connected.TrySetException(new InvalidOperationException("ERR_CONNECTION_STOPPED"));
                Disconnected(new DisconnectNotice(-1, "ERR_CONNECTION_STOPPED"));
            }
        }

        [Conditional("UNITY_SERVER")]
        private void StartServer()
        {
            if (!manager.ServerManager.StartConnection())
                throw new InvalidOperationException("ERR_SERVER_START");
        }

        public void Send(int peer, byte[] payload)
        {
            var message = new BakeoffBroadcast { Payload = payload };
            if (isServer)
                manager.ServerManager.Broadcast(manager.ServerManager.Clients[peer], message);
            else
                manager.ClientManager.Broadcast(message);
        }

        public void Dispose()
        {
            if (manager == null)
                return;
            if (isServer && manager.ServerManager.Started)
                manager.ServerManager.StopConnection(true);
            if (!isServer && manager.ClientManager.Started)
                manager.ClientManager.StopConnection();
            UnityEngine.Object.Destroy(manager.gameObject);
        }
    }
}
#endif
