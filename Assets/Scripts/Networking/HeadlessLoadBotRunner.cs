using System;
using System.IO;
using GameProject3D.Domain.Networking;

namespace GameProject3D.Networking
{
    internal sealed class HeadlessLoadBotRunner
    {
        private readonly AuthoritativeSessionSimulator replay = new AuthoritativeSessionSimulator();
        private readonly Action<byte[]> send;
        private readonly int target;
        private int sent;
        private bool started;
        public bool Complete { get; private set; }
        public int VerifiedSnapshots => replay.Snapshot.Sequence;

        public HeadlessLoadBotRunner(Action<byte[]> send, int target)
        {
            this.send = send;
            this.target = target;
        }

        public void Connect() => send(new BakeoffPacket(PacketKind.Connect).Encode());

        // Cycle through the three legal directions and pulse once per second.
        // No random input or local frame timing affects the command stream.
        private static PlayerCommand Command(int sequence) =>
            new PlayerCommand(sequence, sequence % 3 - 1,
                sequence % AuthoritativeSessionSimulator.TargetTickRateHz == 0 ? 1 : 0);

        public void Tick()
        {
            if (!started || sent >= target)
                return;
            PlayerCommand command = Command(++sent);
            send(new BakeoffPacket(PacketKind.Command, command.Sequence, command.Direction, command.Action).Encode());
        }

        public void Receive(byte[] payload)
        {
            BakeoffPacket packet = BakeoffPacket.Decode(payload);
            if (packet.Kind != PacketKind.Snapshot || packet.Sequence > sent || Complete)
                throw new InvalidDataException("ERR_UNEXPECTED_SNAPSHOT");
            if (!started && packet.Sequence == 0 && packet.Movement == 0 && packet.Action == 0)
            {
                started = true;
                return;
            }
            if (!started || replay.Apply(Command(packet.Sequence)) != null ||
                packet.Movement != replay.Snapshot.Position || packet.Action != replay.Snapshot.Actions)
                throw new InvalidDataException("ERR_REPLAY_DIVERGENCE");
            if (packet.Sequence == target)
            {
                Complete = true;
                send(new BakeoffPacket(PacketKind.Complete, target).Encode());
            }
        }
    }
}
