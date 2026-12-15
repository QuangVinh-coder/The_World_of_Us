using System;
using System.Threading.Tasks;

namespace GameProject3D.Domain.Networking
{
    // The peer is assigned by the transport. Never use an identity claimed by the payload.
    public interface INetworkTransportAdapter : IDisposable
    {
        event Action<int, byte[]> Received;
        event Action<DisconnectNotice> Disconnected;
        Task StartAsync(bool server, ushort port, int capacity, string sessionName);
        void Send(int peer, byte[] payload);
    }

    public readonly struct ConnectRequest
    {
        public readonly int Version;
        public ConnectRequest(int version) => Version = version;
    }

    public readonly struct DisconnectNotice
    {
        public readonly int Peer;
        public readonly string Reason;

        public DisconnectNotice(int peer, string reason)
        {
            Peer = peer;
            Reason = reason;
        }
    }

    public readonly struct PlayerCommand
    {
        public readonly int Sequence;
        public readonly int Direction;
        public readonly int Action;

        public PlayerCommand(int sequence, int direction, int action)
        {
            Sequence = sequence;
            Direction = direction;
            Action = action;
        }
    }

    public readonly struct SessionSnapshot
    {
        public readonly int Sequence;
        public readonly int Position;
        public readonly int Actions;

        public SessionSnapshot(int sequence, int position, int actions)
        {
            Sequence = sequence;
            Position = position;
            Actions = actions;
        }
    }
}
