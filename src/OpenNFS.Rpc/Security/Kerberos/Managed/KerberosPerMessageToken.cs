namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Buffers.Binary;
    using System.Security.Cryptography;

    /// <summary>
    /// The Kerberos V5 GSS-API per-message tokens of RFC 4121 Section 4.2: the MIC token (TOK_ID 04 04, Section 4.2.6.1)
    /// and the Wrap token (TOK_ID 05 04, Section 4.2.6.2), with the key usages of Section 2 and the flags of Section
    /// 4.2.2. These are the GSS_GetMIC, GSS_VerifyMIC, GSS_Wrap and GSS_Unwrap that RPCSEC_GSS (RFC 2203) runs for the
    /// header checksum, the reply verifier, and the integrity and privacy services.
    /// </summary>
    /// <remarks>
    /// Tokens are built with EC = 0 and RRC = 0 (AES needs no padding, RFC 4121 Section 4.2.3). Tokens received are
    /// accepted with any RRC (rotation, Section 4.2.5) and any EC. Sequence numbers are written but not checked:
    /// RPCSEC_GSS runs its own replay window (RFC 2203 Section 5.3.3.1). Stateless and thread safe.
    /// </remarks>
    internal static class KerberosPerMessageToken
    {
        /// <summary>
        /// KG-USAGE-ACCEPTOR-SEAL (RFC 4121 Section 2).
        /// </summary>
        internal const int KeyUsageAcceptorSeal = 22;

        /// <summary>
        /// KG-USAGE-ACCEPTOR-SIGN (RFC 4121 Section 2).
        /// </summary>
        internal const int KeyUsageAcceptorSign = 23;

        /// <summary>
        /// KG-USAGE-INITIATOR-SEAL (RFC 4121 Section 2).
        /// </summary>
        internal const int KeyUsageInitiatorSeal = 24;

        /// <summary>
        /// KG-USAGE-INITIATOR-SIGN (RFC 4121 Section 2).
        /// </summary>
        internal const int KeyUsageInitiatorSign = 25;

        /// <summary>
        /// Flag SentByAcceptor (RFC 4121 Section 4.2.2).
        /// </summary>
        internal const byte FlagSentByAcceptor = 0x01;

        /// <summary>
        /// Flag Sealed (RFC 4121 Section 4.2.2).
        /// </summary>
        internal const byte FlagSealed = 0x02;

        /// <summary>
        /// Flag AcceptorSubkey (RFC 4121 Section 4.2.2).
        /// </summary>
        internal const byte FlagAcceptorSubkey = 0x04;

        private const int HeaderLength = 16;

        /// <summary>
        /// GSS_GetMIC: a MIC token over <paramref name="message"/>.
        /// </summary>
        /// <param name="encryptionType">Context key type.</param>
        /// <param name="key">Context key.</param>
        /// <param name="sentByAcceptor">Whether the sender is the context acceptor.</param>
        /// <param name="acceptorSubkey">Whether the context key is an acceptor subkey.</param>
        /// <param name="sequenceNumber">SND_SEQ.</param>
        /// <param name="message">The message.</param>
        /// <returns>The token.</returns>
        internal static byte[] GetMic(KerberosEncryptionType encryptionType, ReadOnlySpan<byte> key, bool sentByAcceptor, bool acceptorSubkey, ulong sequenceNumber, ReadOnlySpan<byte> message)
        {
            byte[] header = new byte[HeaderLength];
            header[0] = 0x04;
            header[1] = 0x04;
            header[2] = Flags(sentByAcceptor, acceptorSubkey, isSealed: false);
            header.AsSpan(3, 5).Fill(0xFF);
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(8), sequenceNumber);

            // Section 4.2.6.1: the checksum is over the message followed by the first 16 octets of the token.
            byte[] input = Concat(message, header);
            byte[] checksum = KerberosCryptography.ComputeChecksum(encryptionType, key, sentByAcceptor ? KeyUsageAcceptorSign : KeyUsageInitiatorSign, input);
            return Concat(header, checksum);
        }

        /// <summary>
        /// GSS_VerifyMIC.
        /// </summary>
        /// <param name="encryptionType">Context key type.</param>
        /// <param name="key">Context key.</param>
        /// <param name="fromAcceptor">Whether the token must come from the acceptor (true) or the initiator (false).</param>
        /// <param name="acceptorSubkey">Whether the context key is an acceptor subkey.</param>
        /// <param name="message">The message the token covers.</param>
        /// <param name="token">The token.</param>
        /// <returns>Whether the token is a MIC token from the expected side whose checksum verifies.</returns>
        internal static bool VerifyMic(KerberosEncryptionType encryptionType, ReadOnlySpan<byte> key, bool fromAcceptor, bool acceptorSubkey, ReadOnlySpan<byte> message, ReadOnlySpan<byte> token)
        {
            if (token.Length <= HeaderLength || token[0] != 0x04 || token[1] != 0x04)
            {
                return false;
            }

            // Section 4.2.2 and 4.2.6.1: the direction flag must name the peer, the Sealed flag is not used in MIC
            // tokens, AcceptorSubkey must match the context, and the filler is five FF octets.
            if (token[2] != Flags(fromAcceptor, acceptorSubkey, isSealed: false))
            {
                return false;
            }

            for (int index = 3; index < 8; index++)
            {
                if (token[index] != 0xFF)
                {
                    return false;
                }
            }

            byte[] input = Concat(message, token.Slice(0, HeaderLength));
            return KerberosCryptography.VerifyChecksum(encryptionType, key, fromAcceptor ? KeyUsageAcceptorSign : KeyUsageInitiatorSign, input, token.Slice(HeaderLength));
        }

        /// <summary>
        /// GSS_Wrap with confidentiality: a sealed Wrap token (RFC 4121 Section 4.2.4) with EC = 0 and RRC = 0.
        /// </summary>
        /// <param name="encryptionType">Context key type.</param>
        /// <param name="key">Context key.</param>
        /// <param name="sentByAcceptor">Whether the sender is the context acceptor.</param>
        /// <param name="acceptorSubkey">Whether the context key is an acceptor subkey.</param>
        /// <param name="sequenceNumber">SND_SEQ.</param>
        /// <param name="plaintext">The data to protect.</param>
        /// <returns>The token.</returns>
        internal static byte[] Wrap(KerberosEncryptionType encryptionType, ReadOnlySpan<byte> key, bool sentByAcceptor, bool acceptorSubkey, ulong sequenceNumber, ReadOnlySpan<byte> plaintext)
        {
            byte[] header = new byte[HeaderLength];
            header[0] = 0x05;
            header[1] = 0x04;
            header[2] = Flags(sentByAcceptor, acceptorSubkey, isSealed: true);
            header[3] = 0xFF;
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(8), sequenceNumber);

            // Section 4.2.4: encrypt {plaintext | filler (EC octets, here none) | token header}; the encrypted header copy
            // carries RRC = 0.
            byte[] toEncrypt = Concat(plaintext, header);
            try
            {
                byte[] ciphertext = KerberosCryptography.Encrypt(encryptionType, key, sentByAcceptor ? KeyUsageAcceptorSeal : KeyUsageInitiatorSeal, toEncrypt);
                return Concat(header, ciphertext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(toEncrypt);
            }
        }

        /// <summary>
        /// GSS_Unwrap.
        /// </summary>
        /// <param name="encryptionType">Context key type.</param>
        /// <param name="key">Context key.</param>
        /// <param name="fromAcceptor">Whether the token must come from the acceptor (true) or the initiator (false).</param>
        /// <param name="acceptorSubkey">Whether the context key is an acceptor subkey.</param>
        /// <param name="token">The Wrap token.</param>
        /// <param name="plaintext">The protected data, when the token verifies.</param>
        /// <param name="confidential">Whether the token was sealed (encrypted) rather than only checksummed.</param>
        /// <returns>Whether the token is a Wrap token from the expected side that decrypts or verifies.</returns>
        internal static bool TryUnwrap(KerberosEncryptionType encryptionType, ReadOnlySpan<byte> key, bool fromAcceptor, bool acceptorSubkey, ReadOnlySpan<byte> token, out byte[]? plaintext, out bool confidential)
        {
            plaintext = null;
            confidential = false;
            if (token.Length < HeaderLength || token[0] != 0x05 || token[1] != 0x04 || token[3] != 0xFF)
            {
                return false;
            }

            byte flags = token[2];
            confidential = (flags & FlagSealed) != 0;
            if ((flags & ~FlagSealed) != Flags(fromAcceptor, acceptorSubkey, isSealed: false))
            {
                return false;
            }

            int extraCount = BinaryPrimitives.ReadUInt16BigEndian(token.Slice(4, 2));
            int rotation = BinaryPrimitives.ReadUInt16BigEndian(token.Slice(6, 2));
            byte[] data = token.Slice(HeaderLength).ToArray();
            if (data.Length == 0)
            {
                return false;
            }

            // Section 4.2.5: the data after the header was rotated right by RRC octets; rotate it back.
            int shift = rotation % data.Length;
            if (shift != 0)
            {
                byte[] unrotated = new byte[data.Length];
                Array.Copy(data, shift, unrotated, 0, data.Length - shift);
                Array.Copy(data, 0, unrotated, data.Length - shift, shift);
                data = unrotated;
            }

            if (confidential)
            {
                if (!KerberosCryptography.TryDecrypt(encryptionType, key, fromAcceptor ? KeyUsageAcceptorSeal : KeyUsageInitiatorSeal, data, out byte[]? decrypted) || decrypted is null)
                {
                    return false;
                }

                // {plaintext | filler (EC octets) | header copy}; the copy must match the header except RRC (Section
                // 4.2.4: RRC is zero in the encrypted copy whatever rotation the sender applied).
                int plainLength = decrypted.Length - HeaderLength - extraCount;
                if (plainLength < 0)
                {
                    CryptographicOperations.ZeroMemory(decrypted);
                    return false;
                }

                ReadOnlySpan<byte> copy = decrypted.AsSpan(decrypted.Length - HeaderLength);
                if (!copy.Slice(0, 6).SequenceEqual(token.Slice(0, 6)) || !copy.Slice(8, 8).SequenceEqual(token.Slice(8, 8)))
                {
                    CryptographicOperations.ZeroMemory(decrypted);
                    return false;
                }

                plaintext = decrypted.AsSpan(0, plainLength).ToArray();
                CryptographicOperations.ZeroMemory(decrypted);
                return true;
            }

            // Section 4.2.4: without confidentiality EC is the checksum length, and the checksum covers the plaintext
            // followed by the header with EC and RRC set to zero.
            if (extraCount > data.Length)
            {
                return false;
            }

            int dataLength = data.Length - extraCount;
            byte[] zeroedHeader = token.Slice(0, HeaderLength).ToArray();
            zeroedHeader.AsSpan(4, 4).Clear();
            byte[] input = Concat(data.AsSpan(0, dataLength), zeroedHeader);
            if (!KerberosCryptography.VerifyChecksum(encryptionType, key, fromAcceptor ? KeyUsageAcceptorSeal : KeyUsageInitiatorSeal, input, data.AsSpan(dataLength)))
            {
                return false;
            }

            plaintext = data.AsSpan(0, dataLength).ToArray();
            return true;
        }

        private static byte Flags(bool sentByAcceptor, bool acceptorSubkey, bool isSealed)
        {
            byte flags = 0;
            if (sentByAcceptor)
            {
                flags |= FlagSentByAcceptor;
            }

            if (isSealed)
            {
                flags |= FlagSealed;
            }

            if (acceptorSubkey)
            {
                flags |= FlagAcceptorSubkey;
            }

            return flags;
        }

        private static byte[] Concat(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
        {
            byte[] result = new byte[first.Length + second.Length];
            first.CopyTo(result);
            second.CopyTo(result.AsSpan(first.Length));
            return result;
        }
    }
}
