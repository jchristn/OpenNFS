namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Encodes and decodes the RPCSEC_GSS verifier values that accompany call and reply messages.
    /// </summary>
    /// <remarks>
    /// RFC 2203 Section 5.2.2 defines the call verifier as <c>AUTH_NONE</c> during context creation, and Section 5.3.1 as
    /// the GSS-API MIC over the RPC header up to and including the credential during data exchange
    /// (<see cref="WriteCallHeaderChecksumInput"/>). The reply verifier carries the MIC over the request's sequence number
    /// (Section 5.3.3.2), or over the sequence window for a completed creation (Section 5.2.3.1); both are an XDR unsigned
    /// integer (<see cref="WriteUnsignedInteger"/>). This helper centralizes the envelope shape; the MIC itself is computed
    /// by the GSS mechanism implementation.
    /// </remarks>
    public static class RpcSecGssVerifierCodec
    {
        /// <summary>
        /// Builds the call-time verifier for the supplied <paramref name="checksum"/>.
        /// </summary>
        /// <param name="checksum">
        /// The MIC bytes computed over the encoded credential body. Pass an empty span to produce a
        /// verifier suitable for context-establishment calls.
        /// </param>
        /// <returns>The encoded authentication envelope.</returns>
        public static opaque_auth WriteCallVerifier(ReadOnlySpan<byte> checksum)
        {
            if (checksum.Length > RpcSecGssProtocolConstants.MaximumAuthenticationBodyLength)
            {
                throw new RpcSecGssCodecException(
                    "The RPCSEC_GSS call verifier checksum length " + checksum.Length
                    + " exceeds the RFC 5531 maximum authentication body length "
                    + RpcSecGssProtocolConstants.MaximumAuthenticationBodyLength + ".");
            }

            return new opaque_auth
            {
                flavor = auth_flavor.RPCSEC_GSS,
                body = checksum.ToArray(),
            };
        }

        /// <summary>
        /// Builds the reply-time verifier for the supplied <paramref name="checksum"/> bytes.
        /// </summary>
        /// <param name="checksum">
        /// The MIC bytes computed over the per-call sequence number, or the empty <c>RPCSEC_GSS_DESTROY</c>
        /// reply verifier when the request destroyed an existing context.
        /// </param>
        /// <returns>The encoded authentication envelope.</returns>
        public static opaque_auth WriteReplyVerifier(ReadOnlySpan<byte> checksum)
        {
            return WriteCallVerifier(checksum);
        }

        /// <summary>
        /// Reads the verifier checksum bytes from <paramref name="verifier"/>.
        /// </summary>
        /// <param name="verifier">The authentication envelope to inspect.</param>
        /// <returns>The verifier checksum bytes.</returns>
        public static byte[] ReadVerifierBytes(opaque_auth verifier)
        {
            ArgumentNullException.ThrowIfNull(verifier);

            if (verifier.flavor != auth_flavor.RPCSEC_GSS)
            {
                throw new RpcSecGssCodecException(
                    "Expected an RPCSEC_GSS verifier envelope, but found '" + verifier.flavor?.ToString() + "'.");
            }

            return verifier.body ?? Array.Empty<byte>();
        }

        /// <summary>
        /// Encodes the octets the RPCSEC_GSS call verifier checksums: the RPC header from the transaction identifier up to
        /// and including the credential (RFC 2203 Section 5.3.1), that is <c>xid</c>, <c>CALL</c>, <c>rpcvers</c>,
        /// <c>prog</c>, <c>vers</c>, <c>proc</c> and the credential's flavor and opaque body, in XDR (RFC 5531 Section 9).
        /// </summary>
        /// <param name="header">The call header. Must be a CALL message with a credential.</param>
        /// <returns>The checksum input.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="header"/> is <c>null</c>.</exception>
        /// <exception cref="RpcSecGssCodecException"><paramref name="header"/> is not a call or has no credential.</exception>
        public static byte[] WriteCallHeaderChecksumInput(rpc_msg header)
        {
            ArgumentNullException.ThrowIfNull(header);
            call_body? call = header.body?.mtype == msg_type.CALL ? header.body.cbody : null;
            if (call?.cred is null)
            {
                throw new RpcSecGssCodecException("The RPCSEC_GSS header checksum covers a call header with a credential.");
            }

            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(header.xid);
            writer.WriteUInt32((uint)msg_type.CALL);
            writer.WriteUInt32(call.rpcvers);
            writer.WriteUInt32(call.prog);
            writer.WriteUInt32(call.vers);
            writer.WriteUInt32(call.proc);
            writer.WriteUInt32((uint)(call.cred.flavor ?? auth_flavor.AUTH_NONE));
            writer.WriteVariableOpaque(call.cred.body ?? Array.Empty<byte>());
            return writer.ToArray();
        }

        /// <summary>
        /// Encodes an XDR unsigned integer in network order: the checksum input of a reply verifier, which is the request's
        /// sequence number (RFC 2203 Section 5.3.3.2) or the context's sequence window (Section 5.2.3.1).
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>Four octets, most significant first.</returns>
        public static byte[] WriteUnsignedInteger(uint value)
        {
            return new byte[]
            {
                (byte)(value >> 24),
                (byte)(value >> 16),
                (byte)(value >> 8),
                (byte)value,
            };
        }
    }
}
