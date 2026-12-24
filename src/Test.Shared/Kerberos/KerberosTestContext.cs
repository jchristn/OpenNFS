namespace Test.Shared.Kerberos
{
    using System;
    using System.Security.Cryptography;
    using OpenNFS.Rpc.Security.Kerberos;

    /// <summary>
    /// The initiator side of a Kerberos V5 GSS-API context (RFC 4121), as a client such as MIT krb5 builds it: the
    /// AP-REQ token, the context key (the initiator subkey) and the per-message tokens in the initiator direction.
    /// </summary>
    internal sealed class KerberosTestContext
    {
        private const int KeyUsageAuthenticator = 11;
        private const int KeyUsageApReply = 12;

        private ulong _NextSequence;

        private KerberosTestContext(byte[] token, KerberosTestTicket ticket, KerberosKey contextKey, KerberosAuthenticator authenticator)
        {
            Token = token;
            Ticket = ticket;
            ContextKey = contextKey;
            Authenticator = authenticator;
            _NextSequence = authenticator.SequenceNumber ?? 0U;
        }

        /// <summary>
        /// Gets the GSS-API initial context token (RFC 2743 Section 3.1) holding the AP-REQ.
        /// </summary>
        internal byte[] Token { get; }

        internal KerberosTestTicket Ticket { get; }

        internal KerberosKey ContextKey { get; }

        internal KerberosAuthenticator Authenticator { get; }

        /// <summary>
        /// Gets the acceptor's first sequence number from the AP-REP, once <see cref="CompleteMutual"/> ran.
        /// </summary>
        internal uint? AcceptorSequence { get; private set; }

        /// <summary>
        /// Builds the AP-REQ for a ticket.
        /// </summary>
        /// <param name="ticket">The ticket.</param>
        /// <param name="mutual">Whether to ask for mutual authentication (the AP option and the GSS flag).</param>
        /// <param name="clockOffset">Offset added to the authenticator time, to simulate a skewed client clock.</param>
        /// <param name="includeChecksum">Whether to include the RFC 4121 0x8003 checksum.</param>
        /// <param name="clientNameOverride">A client name for the authenticator other than the ticket's.</param>
        /// <param name="authenticatorKeyOverride">A key to encrypt the authenticator with other than the session key.</param>
        /// <param name="mechanismOid">The mechanism OID of the framing.</param>
        /// <param name="useSubkey">Whether to send an initiator subkey (MIT always does).</param>
        internal static KerberosTestContext Create(
            KerberosTestTicket ticket,
            bool mutual = true,
            TimeSpan? clockOffset = null,
            bool includeChecksum = true,
            string? clientNameOverride = null,
            KerberosKey? authenticatorKeyOverride = null,
            string mechanismOid = KerberosGssToken.KerberosV5Oid,
            bool useSubkey = true)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow + (clockOffset ?? TimeSpan.Zero);
            KerberosEncryptionType type = ticket.SessionKey.EncryptionType;
            KerberosKey? subkey = useSubkey ? new KerberosKey(type, KerberosCryptography.GenerateRandomKey(type)) : null;
            KerberosAuthenticator authenticator = new KerberosAuthenticator
            {
                ClientRealm = ticket.ClientRealm,
                ClientName = clientNameOverride is null ? ticket.ClientName : new KerberosPrincipalName(KerberosPrincipalName.NamePrincipal, clientNameOverride.Split('/')),
                ClientTime = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds()),
                Microseconds = RandomNumberGenerator.GetInt32(0, 1000000),
                Subkey = subkey,
                SequenceNumber = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue) & 0x3FFFFFFFU,
            };
            if (includeChecksum)
            {
                KerberosGssChecksum checksum = new KerberosGssChecksum
                {
                    Flags = KerberosGssChecksum.FlagIntegrity | KerberosGssChecksum.FlagConfidentiality | (mutual ? KerberosGssChecksum.FlagMutual : 0U),
                };
                authenticator.ChecksumType = KerberosGssChecksum.ChecksumType;
                authenticator.Checksum = checksum.Encode();
            }

            KerberosKey authenticatorKey = authenticatorKeyOverride ?? ticket.SessionKey;
            KerberosApRequest request = new KerberosApRequest
            {
                Options = mutual ? KerberosApRequest.OptionMutualRequired : 0U,
                Ticket = ticket.Ticket,
                Authenticator = new KerberosEncryptedData
                {
                    EncryptionType = (int)authenticatorKey.EncryptionType,
                    Cipher = KerberosCryptography.Encrypt(authenticatorKey.EncryptionType, authenticatorKey.KeyValue.ToArray(), KeyUsageAuthenticator, KerberosMessageCodec.EncodeAuthenticator(authenticator)),
                },
            };
            byte[] token = KerberosGssToken.Wrap(KerberosGssToken.TokenIdApRequest, KerberosMessageCodec.EncodeApRequest(request), mechanismOid);
            return new KerberosTestContext(token, ticket, subkey ?? ticket.SessionKey, authenticator);
        }

        /// <summary>
        /// Checks the acceptor's AP-REP token (RFC 4120 Section 3.2.4 and 5.5.2): it decrypts with the session key and
        /// echoes the authenticator's ctime and cusec.
        /// </summary>
        internal void CompleteMutual(ReadOnlySpan<byte> outboundToken)
        {
            KerberosGssToken.Unwrap(outboundToken.ToArray(), out string oid, out ushort tokenId, out ReadOnlyMemory<byte> message);
            if (oid != KerberosGssToken.KerberosV5Oid || tokenId != KerberosGssToken.TokenIdApReply)
            {
                throw new InvalidOperationException("The acceptor token is not a Kerberos V5 KRB_AP_REP (OID " + oid + ", TOK_ID " + tokenId.ToString("X4") + ").");
            }

            KerberosApReply reply = KerberosMessageCodec.DecodeApReply(message);
            KerberosKey session = Ticket.SessionKey;
            if (!KerberosCryptography.TryDecrypt(session.EncryptionType, session.KeyValue, KeyUsageApReply, reply.EncryptedPart.Cipher, out byte[]? plaintext) || plaintext is null)
            {
                throw new InvalidOperationException("The KRB_AP_REP does not decrypt with the ticket session key (key usage 12).");
            }

            KerberosEncApRepPart part = KerberosMessageCodec.DecodeEncApRepPart(plaintext);
            if (part.ClientTime != Authenticator.ClientTime || part.Microseconds != Authenticator.Microseconds)
            {
                throw new InvalidOperationException("The KRB_AP_REP does not echo the authenticator's ctime and cusec.");
            }

            if (part.Subkey is not null)
            {
                throw new InvalidOperationException("The KRB_AP_REP carries an acceptor subkey; OpenNFS keeps the initiator subkey.");
            }

            AcceptorSequence = part.SequenceNumber;
        }

        internal byte[] GetMic(ReadOnlySpan<byte> message)
        {
            return KerberosPerMessageToken.GetMic(ContextKey.EncryptionType, ContextKey.KeyValue, sentByAcceptor: false, acceptorSubkey: false, _NextSequence++, message);
        }

        internal byte[] Wrap(ReadOnlySpan<byte> plaintext)
        {
            return KerberosPerMessageToken.Wrap(ContextKey.EncryptionType, ContextKey.KeyValue, sentByAcceptor: false, acceptorSubkey: false, _NextSequence++, plaintext);
        }

        internal bool VerifyAcceptorMic(ReadOnlySpan<byte> message, ReadOnlySpan<byte> token)
        {
            return KerberosPerMessageToken.VerifyMic(ContextKey.EncryptionType, ContextKey.KeyValue, fromAcceptor: true, acceptorSubkey: false, message, token);
        }

        internal byte[] UnwrapAcceptor(ReadOnlySpan<byte> token)
        {
            if (!KerberosPerMessageToken.TryUnwrap(ContextKey.EncryptionType, ContextKey.KeyValue, fromAcceptor: true, acceptorSubkey: false, token, out byte[]? plaintext, out bool confidential) || plaintext is null || !confidential)
            {
                throw new InvalidOperationException("The acceptor's Wrap token does not unwrap as a sealed token with the context key.");
            }

            return plaintext;
        }
    }
}
