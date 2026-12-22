namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Concurrent;
    using System.Security.Cryptography;
    using System.Text;
    using OpenNFS.Protocol.V41.Generated;

    internal sealed class Nfs41OpenStateTable
    {
        private readonly ConcurrentDictionary<string, Nfs41OpenState> openStates =
            new ConcurrentDictionary<string, Nfs41OpenState>(StringComparer.Ordinal);
        private long nextToken;

        internal stateid4 Register(Nfs41ResolvedHandle handle, uint sequenceId)
        {
            ArgumentNullException.ThrowIfNull(handle);

            byte[] other = new byte[12];
            ulong token = unchecked((ulong)System.Threading.Interlocked.Increment(ref nextToken));
            BinaryPrimitives.WriteUInt64BigEndian(other.AsSpan(0, 8), token);
            uint pathHash = ComputePathHash(handle.Target.SourcePath);
            BinaryPrimitives.WriteUInt32BigEndian(other.AsSpan(8, 4), pathHash);

            stateid4 stateId = new stateid4
            {
                seqid = sequenceId,
                other = other,
            };

            openStates[CreateKey(stateId)] = new Nfs41OpenState(stateId, handle);
            return CloneStateId(stateId);
        }

        internal bool TryGet(stateid4? stateId, out Nfs41OpenState? openState)
        {
            string? key = TryCreateKey(stateId);
            if (key is null)
            {
                openState = null;
                return false;
            }

            return openStates.TryGetValue(key, out openState);
        }

        internal bool Close(stateid4? stateId, out stateid4? closedStateId)
        {
            string? key = TryCreateKey(stateId);
            if (key is null)
            {
                closedStateId = null;
                return false;
            }

            if (openStates.TryRemove(key, out Nfs41OpenState? openState) && openState is not null)
            {
                closedStateId = CloneStateId(openState.StateId);
                return true;
            }

            closedStateId = null;
            return false;
        }

        private static uint ComputePathHash(string value)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty));
            return BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(0, 4));
        }

        private static string? TryCreateKey(stateid4? stateId)
        {
            if (stateId?.other is null || stateId.other.Length != 12)
            {
                return null;
            }

            return CreateKey(stateId);
        }

        private static string CreateKey(stateid4 stateId)
        {
            return stateId.seqid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ":"
                + Convert.ToHexString(stateId.other ?? Array.Empty<byte>());
        }

        private static stateid4 CloneStateId(stateid4 stateId)
        {
            byte[] other = new byte[12];
            Buffer.BlockCopy(stateId.other ?? Array.Empty<byte>(), 0, other, 0, other.Length);

            return new stateid4
            {
                seqid = stateId.seqid,
                other = other,
            };
        }
    }

    internal sealed class Nfs41OpenState
    {
        internal Nfs41OpenState(stateid4 stateId, Nfs41ResolvedHandle handle)
        {
            ArgumentNullException.ThrowIfNull(stateId);
            ArgumentNullException.ThrowIfNull(handle);

            StateId = stateId;
            Handle = handle;
        }

        internal stateid4 StateId { get; }

        internal Nfs41ResolvedHandle Handle { get; }
    }
}
