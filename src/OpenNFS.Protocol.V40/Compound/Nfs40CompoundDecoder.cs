namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes COMPOUND4args one operation at a time (RFC 7530 15.2.4), so an operation number outside OP_ACCESS to
    /// OP_RELEASE_LOCKOWNER is answered with an OP_ILLEGAL result carrying NFS4ERR_OP_ILLEGAL, and undecodable arguments
    /// with NFS4ERR_BADXDR at that operation, after the operations before it have been executed.
    /// </summary>
    internal static class Nfs40CompoundDecoder
    {
        private const uint MaximumTagLength = 4096U;
        private const uint MaximumOperations = 1024U;

        /// <summary>
        /// Decodes the payload, or returns null when the COMPOUND header itself (tag, minor version, count) cannot be
        /// decoded, which the caller answers with GARBAGE_ARGS.
        /// </summary>
        internal static Nfs40DecodedCompound? Decode(ReadOnlyMemory<byte> payload)
        {
            byte[] tag;
            uint minorVersion;
            uint count;
            int offset;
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

            COMPOUND4args arguments = new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = tag } },
                minorversion = minorVersion,
                argarray = Array.Empty<nfs_argop4>(),
            };
            if (minorVersion != 0U)
            {
                // RFC 7530 15.2.4: the reply is NFS4ERR_MINOR_VERS_MISMATCH with no results, so nothing else is decoded.
                return new Nfs40DecodedCompound(arguments, null, nfsstat4.NFS4_OK);
            }

            List<nfs_argop4> operations = new List<nfs_argop4>();
            uint limit = Math.Min(count, MaximumOperations);
            for (uint index = 0; index < limit; index++)
            {
                ReadOnlyMemory<byte> remaining = payload.Slice(offset);
                if (remaining.Length < 4)
                {
                    arguments.argarray = operations.ToArray();
                    return new Nfs40DecodedCompound(arguments, nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_BADXDR);
                }

                uint opnum = new XdrReader(remaining).ReadUInt32();
                if (!IsDefinedOperation(opnum))
                {
                    arguments.argarray = operations.ToArray();
                    return new Nfs40DecodedCompound(arguments, nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_OP_ILLEGAL);
                }

                XdrReader reader = new XdrReader(remaining);
                try
                {
                    operations.Add(nfs_argop4.ReadFrom(reader));
                    offset += reader.Position;
                }
                catch (Exception exception) when (exception is XdrDataException || exception is ArgumentException || exception is InvalidOperationException)
                {
                    arguments.argarray = operations.ToArray();
                    return new Nfs40DecodedCompound(arguments, (nfs_opnum4)opnum, nfsstat4.NFS4ERR_BADXDR);
                }
            }

            arguments.argarray = operations.ToArray();
            if (count > MaximumOperations)
            {
                // More operations than the server will process: RFC 7530 15.2.4 answers resource exhaustion with
                // NFS4ERR_RESOURCE at the operation where it occurs.
                return new Nfs40DecodedCompound(arguments, nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_RESOURCE);
            }

            if (offset != payload.Length)
            {
                // Bytes after the last operation: the call as a whole does not decode (GARBAGE_ARGS).
                return null;
            }

            return new Nfs40DecodedCompound(arguments, null, nfsstat4.NFS4_OK);
        }

        /// <summary>
        /// Gets a value indicating whether the number is an operation of minor version 0: OP_ACCESS (3) to
        /// OP_RELEASE_LOCKOWNER (39), or OP_ILLEGAL (10044), which is decoded and answered with NFS4ERR_OP_ILLEGAL.
        /// </summary>
        internal static bool IsDefinedOperation(uint opnum)
        {
            return (opnum >= (uint)nfs_opnum4.OP_ACCESS && opnum <= (uint)nfs_opnum4.OP_RELEASE_LOCKOWNER)
                || opnum == (uint)nfs_opnum4.OP_ILLEGAL;
        }
    }
}
