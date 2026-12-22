namespace OpenNFS.Server.Internal.V42
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes NFSv4.2 COMPOUND4args one operation at a time (RFC 8881 Sections 15.2 and 16.2.3, RFC 7862 Section 2):
    /// an undefined operation number (or OP_ILLEGAL itself) stops decoding with an OP_ILLEGAL result carrying
    /// NFS4ERR_OP_ILLEGAL, and arguments that fail to decode stop it with NFS4ERR_BADXDR in that operation's result.
    /// The operations before the failure are still executed.
    /// </summary>
    internal static class Nfs42CompoundDecoder
    {
        private const uint MaximumTagLength = 4096;
        private const uint MaximumDecodedOperations = 1024;

        /// <summary>
        /// Decodes the payload.
        /// </summary>
        /// <param name="payload">COMPOUND4args bytes.</param>
        /// <param name="trailingFailure">Receives the result to append after the decoded operations, or null when every
        /// operation decoded.</param>
        /// <returns>The arguments with every operation before the failure, or null when even the COMPOUND header
        /// (tag, minor version and operation count) cannot be decoded, which the caller answers with GARBAGE_ARGS.</returns>
        internal static COMPOUND4args? Decode(ReadOnlyMemory<byte> payload, out nfs_resop4? trailingFailure)
        {
            trailingFailure = null;
            utf8str_cs tag;
            uint minorVersion;
            uint count;
            int offset;
            try
            {
                XdrReader header = new XdrReader(payload);
                tag = new utf8str_cs { Value = new utf8string { Value = header.ReadVariableOpaque(MaximumTagLength) } };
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

            List<nfs_argop4> operations = new List<nfs_argop4>();
            COMPOUND4args arguments = new COMPOUND4args { tag = tag, minorversion = minorVersion, argarray = Array.Empty<nfs_argop4>() };
            if (minorVersion != 2U)
            {
                // RFC 8881 16.2.3: the executor answers NFS4ERR_MINOR_VERS_MISMATCH without looking at the operations.
                return arguments;
            }

            uint decodeLimit = Math.Min(count, MaximumDecodedOperations);
            for (uint index = 0; index < decodeLimit; index++)
            {
                ReadOnlyMemory<byte> remaining = payload.Slice(offset);
                if (remaining.Length < 4)
                {
                    trailingFailure = Nfs42ResultFactory.CreateStatus(nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_BADXDR);
                    break;
                }

                uint opnum = new XdrReader(remaining).ReadUInt32();
                if (opnum < (uint)nfs_opnum4.OP_ACCESS || opnum > (uint)nfs_opnum4.OP_CLONE)
                {
                    trailingFailure = Nfs42ResultFactory.CreateStatus(nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_OP_ILLEGAL);
                    break;
                }

                XdrReader reader = new XdrReader(remaining);
                try
                {
                    operations.Add(nfs_argop4.ReadFrom(reader));
                    offset += reader.Position;
                }
                catch (Exception exception) when (exception is XdrDataException || exception is ArgumentException || exception is InvalidOperationException)
                {
                    trailingFailure = Nfs42ResultFactory.CreateStatus((nfs_opnum4)opnum, nfsstat4.NFS4ERR_BADXDR);
                    break;
                }
            }

            if (trailingFailure is null && offset != payload.Length)
            {
                // Bytes after the last operation: the call body does not match COMPOUND4args (GARBAGE_ARGS, RFC 5531 9).
                return null;
            }

            arguments.argarray = operations.ToArray();
            return arguments;
        }
    }
}
