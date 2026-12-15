using System;

namespace GameProject3D.Domain.Networking
{
    public static class ProtocolHandshake
    {
        // Both candidates must speak the same first revision. Reject unknown layouts before decoding.
        public const int CurrentProtocolVersion = 1;
        // Leave space for transport headers below a typical Ethernet MTU and bound decoder work.
        public const int MaxPayloadBytes = 1024;

        public static string Validate(ConnectRequest request, int payloadBytes)
        {
            if (payloadBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(payloadBytes));
            if (payloadBytes > MaxPayloadBytes)
                return "ERR_PAYLOAD_TOO_LARGE";
            return request.Version == CurrentProtocolVersion ? null : "ERR_PROTOCOL_MISMATCH";
        }
    }
}
