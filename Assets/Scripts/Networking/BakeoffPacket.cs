using System;
using System.IO;
using GameProject3D.Domain.Networking;

namespace GameProject3D.Networking
{
    // Both libraries carry exactly the same application bytes. The SDK supplies
    // framing, delivery, authentication callbacks and the authoritative peer identity.
    internal enum PacketKind : byte { Connect, Command, Snapshot, Complete }

    internal readonly struct BakeoffPacket
    {
        internal readonly PacketKind Kind;
        internal readonly int Sequence;
        internal readonly int Movement;
        internal readonly int Action;

        internal BakeoffPacket(PacketKind kind, int sequence = 0, int movement = 0, int action = 0)
        {
            Kind = kind;
            Sequence = sequence;
            Movement = movement;
            Action = action;
        }

        internal byte[] Encode()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(ProtocolHandshake.CurrentProtocolVersion);
            writer.Write((byte)Kind);
            writer.Write(Sequence);
            writer.Write(Movement);
            writer.Write(Action);
            return stream.ToArray();
        }

        internal static BakeoffPacket Decode(byte[] payload)
        {
            if (payload == null || payload.Length < sizeof(int))
                throw new InvalidDataException("ERR_MALFORMED_PACKET");
            using var reader = new BinaryReader(new MemoryStream(payload));
            string error = ProtocolHandshake.Validate(new ConnectRequest(reader.ReadInt32()), payload.Length);
            if (error != null)
                throw new InvalidDataException(error);
            if (payload.Length != sizeof(byte) + 4 * sizeof(int))
                throw new InvalidDataException("ERR_MALFORMED_PACKET");
            return new BakeoffPacket((PacketKind)reader.ReadByte(), reader.ReadInt32(),
                reader.ReadInt32(), reader.ReadInt32());
        }
    }
}
