namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes COMPOUND4args one operation at a time, so an undefined operation number yields OP_ILLEGAL and
    /// malformed arguments yield NFS4ERR_BADXDR at the failing operation instead of rejecting the whole call.
    /// </summary>
    internal static class Nfs41CompoundDecoder
    {
        private const uint MaximumTagLength = 4096;

        /// <summary>
        /// Decodes the payload, or returns null when even the COMPOUND header cannot be decoded (GARBAGE_ARGS).
        /// </summary>
        internal static Nfs41DecodedCompound? Decode(ReadOnlyMemory<byte> payload, uint maximumOperations)
        {
            int offset;
            byte[] tag;
            uint minorVersion;
            uint count;
            try
            {
                XdrReader header = new XdrReader(payload);
                tag = header.ReadVariableOpaque(MaximumTagLength);
                minorVersion = header.ReadUInt32();
                count = header.ReadUInt32();
                offset = header.Position;
            }
            catch (XdrDataException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }

            List<Nfs41DecodedOperation> operations = new List<Nfs41DecodedOperation>();
            if (minorVersion != 1U)
            {
                return new Nfs41DecodedCompound(tag, minorVersion, count, operations);
            }

            uint decodeLimit = Math.Min(count, maximumOperations);
            for (uint index = 0; index < decodeLimit; index++)
            {
                ReadOnlyMemory<byte> remaining = payload.Slice(offset);
                if (remaining.Length < 4)
                {
                    operations.Add(new Nfs41DecodedOperation(nfs_opnum4.OP_ILLEGAL, null, nfsstat4.NFS4ERR_BADXDR));
                    break;
                }

                uint opnum = new XdrReader(remaining).ReadUInt32();
                if (!IsDefinedOperation(opnum))
                {
                    operations.Add(new Nfs41DecodedOperation(nfs_opnum4.OP_ILLEGAL, null, nfsstat4.NFS4ERR_OP_ILLEGAL));
                    break;
                }

                XdrReader reader = new XdrReader(remaining);
                try
                {
                    nfs_argop4 arguments = nfs_argop4.ReadFrom(reader);
                    operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, arguments, nfsstat4.NFS4_OK));
                    offset += reader.Position;
                }
                catch (XdrDataException)
                {
                    operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, null, nfsstat4.NFS4ERR_BADXDR));
                    break;
                }
                catch (ArgumentException)
                {
                    operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, null, nfsstat4.NFS4ERR_BADXDR));
                    break;
                }
                catch (InvalidOperationException)
                {
                    operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, null, nfsstat4.NFS4ERR_BADXDR));
                    break;
                }
            }

            return new Nfs41DecodedCompound(tag, minorVersion, count, operations);
        }

        internal static bool IsDefinedOperation(uint opnum)
        {
            // RFC 8881 Section 16.2.3: operation numbers 3 to 58 are defined for minor version 1; OP_ILLEGAL
            // itself (10044) is decoded as an operation and answered with NFS4ERR_OP_ILLEGAL.
            return opnum >= (uint)nfs_opnum4.OP_ACCESS && opnum <= (uint)nfs_opnum4.OP_RECLAIM_COMPLETE;
        }
    }
}
