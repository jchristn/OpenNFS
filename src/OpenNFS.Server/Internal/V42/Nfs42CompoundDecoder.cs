namespace OpenNFS.Server.Internal.V42
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes an NFSv4.2 COMPOUND one operation at a time (RFC 8881 Section 16.2.3 and Section 15.1.1.1, RFC 7862 Section
    /// 15), so that an operation that cannot be decoded gets NFS4ERR_BADXDR after the results of the operations before it,
    /// an operation number outside minor version 2 gets OP_ILLEGAL with NFS4ERR_OP_ILLEGAL, and nothing is allocated from
    /// the declared operation count before the operations are actually present in the request.
    /// </summary>
    internal static class Nfs42CompoundDecoder
    {
        /// <summary>
        /// The most operations decoded from one COMPOUND; the operation after this many gets NFS4ERR_RESOURCE. A session's
        /// ca_maxoperations, checked by SEQUENCE (RFC 8881 Section 18.46.3, NFS4ERR_TOO_MANY_OPS), is far lower. Matches the
        /// NFSv4.1 decoder's limit.
        /// </summary>
        internal const uint MaximumOperations = 1024U;

        private const uint FileHandleSize = (uint)Nfs42Constants.NFS4_FHSIZE;

        /// <summary>
        /// Decodes the request. Returns null when the COMPOUND header (tag, minorversion, operation count) cannot be decoded,
        /// or when bytes remain after the last declared operation; both are answered with GARBAGE_ARGS (RFC 5531 Section 9).
        /// </summary>
        internal static Nfs42DecodedCompound? Decode(ReadOnlyMemory<byte> payload)
        {
            XdrReader header = new XdrReader(payload);
            byte[] tag;
            uint minorVersion;
            uint declaredCount;
            try
            {
                tag = header.ReadVariableOpaque();
                minorVersion = header.ReadUInt32();
                declaredCount = header.ReadUInt32();
            }
            catch (XdrDataException)
            {
                return null;
            }

            COMPOUND4args arguments = new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = tag } },
                minorversion = minorVersion,
                argarray = Array.Empty<nfs_argop4>(),
            };

            if (minorVersion != Nfs42CompoundExecutor.SupportedMinorVersion)
            {
                // RFC 8881 Section 16.2.3: an unsupported minor version gets NFS4ERR_MINOR_VERS_MISMATCH and no results, so no
                // operation is decoded.
                return new Nfs42DecodedCompound(arguments, declaredCount, null, nfsstat4.NFS4_OK);
            }

            int offset = header.Position;
            List<nfs_argop4> operations = new List<nfs_argop4>();
            nfs_resop4? failure = null;
            nfsstat4 failureStatus = nfsstat4.NFS4_OK;
            for (uint index = 0; index < declaredCount; index++)
            {
                ReadOnlyMemory<byte> remaining = payload.Slice(offset);
                if (remaining.Length < 4)
                {
                    // RFC 8881 Section 15.1.1.1: the request ended before all the arguments were seen.
                    failureStatus = nfsstat4.NFS4ERR_BADXDR;
                    failure = CreateStatusResult(nfs_opnum4.OP_ILLEGAL, failureStatus);
                    break;
                }

                uint opnum = new XdrReader(remaining).ReadUInt32();
                if (!IsDefinedOperation(opnum))
                {
                    // RFC 8881 Section 15.1.3.4: an operation number outside the minor version is answered with OP_ILLEGAL.
                    failureStatus = nfsstat4.NFS4ERR_OP_ILLEGAL;
                    failure = CreateStatusResult(nfs_opnum4.OP_ILLEGAL, failureStatus);
                    break;
                }

                if (index == MaximumOperations)
                {
                    failureStatus = nfsstat4.NFS4ERR_RESOURCE;
                    failure = CreateStatusResult((nfs_opnum4)opnum, failureStatus);
                    break;
                }

                XdrReader reader = new XdrReader(remaining);
                try
                {
                    operations.Add(nfs_argop4.ReadFrom(reader));
                    offset += reader.Position;
                }
                catch (XdrDataException)
                {
                    failureStatus = IsOversizedFileHandle(opnum, remaining) ? nfsstat4.NFS4ERR_BADHANDLE : nfsstat4.NFS4ERR_BADXDR;
                    failure = CreateStatusResult((nfs_opnum4)opnum, failureStatus);
                    break;
                }
            }

            if (failure is null && offset != payload.Length)
            {
                // Every declared operation decoded and bytes remain: the request does not match the XDR definition, and this
                // is known before any operation runs (RFC 8881 Section 15.1.1.1 allows an RPC-level error for a pre-parsed request).
                return null;
            }

            arguments.argarray = operations.ToArray();
            return new Nfs42DecodedCompound(arguments, declaredCount, failure, failureStatus);
        }

        /// <summary>
        /// Builds the result an operation carries when it fails with <paramref name="status"/> before executing. Every
        /// NFSv4.2 result union has a void arm for the statuses used here except SETATTR, whose attrsset bitmap is always
        /// present.
        /// </summary>
        internal static nfs_resop4 CreateStatusResult(nfs_opnum4 operation, nfsstat4 status)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32((uint)operation);
            writer.WriteInt32((int)status);
            if (operation == nfs_opnum4.OP_SETATTR)
            {
                writer.WriteUInt32(0U);
            }

            XdrReader reader = new XdrReader(writer.ToArray());
            return nfs_resop4.ReadFrom(reader);
        }

        internal static bool IsDefinedOperation(uint opnum)
        {
            // RFC 7862 Section 15: operations 3 (ACCESS) to 71 (CLONE). OP_ILLEGAL itself (10044) is not one: like any other number outside the range it gets an OP_ILLEGAL
            // result with NFS4ERR_OP_ILLEGAL and ends decoding, as on the NFSv4.1 listener.
            return opnum >= (uint)nfs_opnum4.OP_ACCESS && opnum <= (uint)nfs_opnum4.OP_CLONE;
        }

        private static bool IsOversizedFileHandle(uint opnum, ReadOnlyMemory<byte> operation)
        {
            // RFC 8881 Section 15.1.2.1 and Section 18.19: a handle the server could never have issued fails its consistency
            // checks and is NFS4ERR_BADHANDLE; nfs_fh4 is opaque<NFS4_FHSIZE>, so a longer handle whose bytes are present is one.
            if (opnum != (uint)nfs_opnum4.OP_PUTFH || operation.Length < 8)
            {
                return false;
            }

            XdrReader reader = new XdrReader(operation.Slice(4));
            uint length = reader.ReadUInt32();
            return length > FileHandleSize && length <= (uint)reader.RemainingLength;
        }
    }
}
