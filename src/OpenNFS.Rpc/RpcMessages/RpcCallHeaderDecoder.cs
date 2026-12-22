namespace OpenNFS.Rpc.RpcMessages
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes a received record on a server connection. A CALL whose header the codec refuses is still answered when
    /// RFC 5531 names the reply: an RPC version other than 2 gets <c>MSG_DENIED</c> / <c>RPC_MISMATCH</c> with the supported
    /// range (Section 9), a credential that is missing, truncated, or longer than the 400 bytes <c>opaque_auth</c> allows
    /// gets <c>AUTH_ERROR</c> / <c>AUTH_BADCRED</c>, and such a verifier <c>AUTH_ERROR</c> / <c>AUTH_BADVERF</c>
    /// (Sections 8.2 and 9). Anything else that cannot be decoded (no xid and message type, a header cut short before the
    /// credential, an unknown message type) leaves nothing to answer and is reported as an exception so the connection
    /// closes. An AUTH_SYS credential whose body does not decode also gets <c>AUTH_BADCRED</c> (RFC 5531 Appendix A).
    /// </summary>
    internal static class RpcCallHeaderDecoder
    {
        private const int XidOffset = 0;
        private const int MessageTypeOffset = 4;
        private const int RpcVersionOffset = 8;
        private const int CredentialOffset = 24;

        internal static RpcMessageEnvelope? Decode(byte[] record, out RpcMessageEnvelope? rejection)
        {
            ArgumentNullException.ThrowIfNull(record);
            rejection = null;
            RpcMessageEnvelope decoded;
            try
            {
                decoded = RpcMessageCodec.Decode(record);
            }
            catch (Exception exception) when (exception is XdrDataException || exception is InvalidDataException)
            {
                rejection = CreateRejection(record);
                if (rejection is null)
                {
                    throw;
                }

                return null;
            }

            call_body? call = decoded.Header.body?.cbody;
            if (call?.cred?.flavor == auth_flavor.AUTH_SYS && !IsWellFormedAuthSys(call.cred))
            {
                // RFC 5531 Appendix A: an AUTH_SYS body that does not decode (machinename over 255 bytes, more than 16
                // gids, cut short, or trailing bytes) is a bad credential, whatever the procedure.
                rejection = RpcMessageFactory.CreateRejectedReply(decoded.Header.xid, reject_stat.AUTH_ERROR, authenticationStatus: auth_stat.AUTH_BADCRED);
                return null;
            }

            return decoded;
        }

        private static bool IsWellFormedAuthSys(opaque_auth credential)
        {
            try
            {
                RpcAuthenticationCodec.ReadSystem(credential);
                return true;
            }
            catch (Exception exception) when (exception is XdrDataException || exception is InvalidDataException)
            {
                return false;
            }
        }

        private static RpcMessageEnvelope? CreateRejection(byte[] record)
        {
            if (record.Length < RpcVersionOffset + 4)
            {
                return null;
            }

            uint xid = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(XidOffset));
            uint messageType = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(MessageTypeOffset));
            if (messageType != (uint)msg_type.CALL)
            {
                return null;
            }

            uint rpcVersion = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(RpcVersionOffset));
            if (rpcVersion != RpcProtocolConstants.RpcVersion)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    xid,
                    reject_stat.RPC_MISMATCH,
                    mismatchLowVersion: RpcProtocolConstants.RpcVersion,
                    mismatchHighVersion: RpcProtocolConstants.RpcVersion);
            }

            if (record.Length < CredentialOffset)
            {
                // The program, version, and procedure are cut short; there is no call to answer.
                return null;
            }

            int offset = CredentialOffset;
            if (!TrySkipOpaqueAuth(record, ref offset))
            {
                return RpcMessageFactory.CreateRejectedReply(xid, reject_stat.AUTH_ERROR, authenticationStatus: auth_stat.AUTH_BADCRED);
            }

            if (!TrySkipOpaqueAuth(record, ref offset))
            {
                return RpcMessageFactory.CreateRejectedReply(xid, reject_stat.AUTH_ERROR, authenticationStatus: auth_stat.AUTH_BADVERF);
            }

            return null;
        }

        private static bool TrySkipOpaqueAuth(byte[] record, ref int offset)
        {
            if (record.Length - offset < 8)
            {
                return false;
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(offset + 4));
            if (length > RpcProtocolConstants.MaximumAuthenticationBodyLength)
            {
                return false;
            }

            int padded = (int)((length + 3) & ~3U);
            if (record.Length - offset - 8 < padded)
            {
                return false;
            }

            offset += 8 + padded;
            return true;
        }
    }
}
