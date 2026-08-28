using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    // The first four little-endian slot bytes are private Netcode 1.14.3 layout.
    public static class Netcode143SnapshotHistory
    {
        public const string PackageVersion = "1.14.3";
        public static bool TryGetTick(SnapshotData header, DynamicBuffer<SnapshotDataBuffer> buffer,
            int slot, out NetworkTick tick)
        {
            tick = default;
            int size = header.SnapshotSize;
            if (!System.BitConverter.IsLittleEndian || size < 4 || size % 4 != 0
                || buffer.Length == 0 || buffer.Length % size != 0) return false;
            int count = buffer.Length / size;
            if (count > 64 || header.LatestIndex < 0 || header.LatestIndex >= count || slot < 0 || slot >= count) return false;
            int offset = slot * size;
            uint raw = buffer[offset].Value | (uint)buffer[offset + 1].Value << 8
                | (uint)buffer[offset + 2].Value << 16 | (uint)buffer[offset + 3].Value << 24;
            var value = new NetworkTick { SerializedData = raw };
            if (!value.IsValid) return false;
            tick = value;
            return true;
        }
        public static double RelativeRenderTime(NetworkTick interpolationTick, float fraction, NetworkTick anchor)
            => interpolationTick.IsValid && anchor.IsValid && fraction > 0 && fraction <= 1
                ? interpolationTick.TicksSince(anchor) - 1.0 + fraction : double.NaN;
    }
}
