using System;
using System.Collections.Generic;
using System.IO;
using GameProject3D.Domain.Networking;

namespace GameProject3D.Networking
{
    internal sealed class ServerWorkload
    {
        private sealed class Participant
        {
            public readonly AuthoritativeSessionSimulator Simulator = new AuthoritativeSessionSimulator();
            public readonly Queue<PlayerCommand> Pending = new Queue<PlayerCommand>();
            public bool Confirmed;
        }

        private readonly Dictionary<int, Participant> peers = new Dictionary<int, Participant>();
        private readonly Action<int, byte[]> send;
        private readonly int capacity;
        private readonly int target;
        public int Connected => peers.Count;
        public int Confirmed { get; private set; }
        public int Commands { get; private set; }
        public long ApplicationBytes { get; private set; }
        public bool Ready => Connected == capacity;

        public ServerWorkload(int capacity, int target, Action<int, byte[]> send)
        {
            this.capacity = capacity;
            this.target = target;
            this.send = send;
        }

        public void Receive(int peer, byte[] payload)
        {
            BakeoffPacket packet = BakeoffPacket.Decode(payload);
            if (packet.Kind == PacketKind.Connect)
            {
                if (Ready || peers.ContainsKey(peer) || packet.Sequence != 0)
                    throw new InvalidDataException("ERR_UNEXPECTED_CONNECT");
                peers.Add(peer, new Participant());
                if (Ready)
                {
                    // Start together. Early clients must not receive a longer measurement window.
                    foreach (int recipient in peers.Keys)
                        send(recipient, new BakeoffPacket(PacketKind.Snapshot).Encode());
                }
                return;
            }
            if (!Ready || !peers.TryGetValue(peer, out Participant participant) || participant.Confirmed)
                throw new InvalidDataException("ERR_NOT_CONNECTED");
            if (packet.Kind == PacketKind.Complete && packet.Sequence == target &&
                participant.Simulator.Snapshot.Sequence == target)
            {
                participant.Confirmed = true;
                Confirmed++;
                return;
            }
            // Limit the queue to the requested run length. The server controls the rate
            // even when several reliable packets arrive during one frame.
            if (packet.Kind != PacketKind.Command || packet.Sequence > target ||
                packet.Sequence != participant.Simulator.Snapshot.Sequence + participant.Pending.Count + 1)
                throw new InvalidDataException("ERR_UNEXPECTED_COMMAND");
            participant.Pending.Enqueue(new PlayerCommand(packet.Sequence, packet.Movement, packet.Action));
            ApplicationBytes += payload.Length;
        }

        public void Tick()
        {
            foreach (var entry in peers)
            {
                Participant participant = entry.Value;
                if (participant.Pending.Count == 0)
                    continue;
                string error = participant.Simulator.Apply(participant.Pending.Dequeue());
                if (error != null)
                    throw new InvalidDataException(error);
                SessionSnapshot snapshot = participant.Simulator.Snapshot;
                byte[] payload = new BakeoffPacket(PacketKind.Snapshot, snapshot.Sequence,
                    snapshot.Position, snapshot.Actions).Encode();
                send(entry.Key, payload);
                ApplicationBytes += payload.Length;
                Commands++;
            }
        }
    }
}
