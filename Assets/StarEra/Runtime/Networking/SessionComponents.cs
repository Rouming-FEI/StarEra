using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public struct SessionStatus : IComponentData
    {
        public int JoinedTotal, LeftTotal, ActiveConnections, RejectedTotal, NetworkId;
        public ulong SessionId, ConnectionEpoch;
    }

    internal struct SessionConfiguration : IComponentData
    {
        public NetworkRole Role;
        public int ProtocolVersion;
        public uint Nonce;
    }

    public struct SessionJoinRequest : IRpcCommand
    {
        public int ProtocolVersion;
        public uint Nonce;
    }

    public struct SessionJoinAccepted : IRpcCommand
    {
        public uint Nonce;
        public int NetworkId;
        public ulong SessionId, ConnectionEpoch;
    }

    internal struct SessionJoinSent : IComponentData { public uint Nonce; }

    internal struct SessionConnection : ICleanupComponentData
    {
        public uint Nonce;
        public int NetworkId;
        public ulong ConnectionEpoch;
    }
}
