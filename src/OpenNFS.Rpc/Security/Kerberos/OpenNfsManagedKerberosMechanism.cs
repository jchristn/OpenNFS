namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// A Kerberos V5 RPCSEC_GSS mechanism implemented in managed code: it accepts AP-REQ tokens (RFC 4120 Section 3.2,
    /// RFC 4121 Section 4.1) with service keys a host supplies through <see cref="IOpenNfsKerberosAcceptor"/>, and runs
    /// the RFC 4121 MIC and Wrap tokens for <c>krb5</c>, <c>krb5i</c> and <c>krb5p</c>. Unlike
    /// <see cref="OpenNfsKerberosMechanism"/>, it needs no system GSSAPI and no process-wide keytab, so one server can
    /// accept principals of several realms, each with its own keys, chosen per ticket realm and service principal, per
    /// connection or per export.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Encryption types: aes128-cts-hmac-sha1-96 and aes256-cts-hmac-sha1-96 (RFC 3962), aes128-cts-hmac-sha256-128 and
    /// aes256-cts-hmac-sha384-192 (RFC 8009). The context key is the initiator's subkey when the authenticator carries
    /// one, otherwise the ticket session key; no acceptor subkey is sent (RFC 4121 Section 2). The AP-REP is sent when
    /// the client asks for mutual authentication.
    /// </para>
    /// <para>
    /// A refused context creation reports the GSS-API major status RFC 2743 Section 2.2.2 names for the reason, with the
    /// MIT krb5 error code (<c>ERROR_TABLE_BASE_krb5</c> plus the RFC 4120 Section 7.5.9 error number) as the minor
    /// status: a token that does not decode is <c>GSS_S_DEFECTIVE_TOKEN</c>, another mechanism <c>GSS_S_BAD_MECH</c>, no
    /// key <c>GSS_S_NO_CRED</c>, a ticket or authenticator that does not decrypt <c>GSS_S_BAD_SIG</c>, a ticket not yet
    /// valid or naming another client <c>GSS_S_DEFECTIVE_CREDENTIAL</c>, an expired ticket
    /// <c>GSS_S_CREDENTIALS_EXPIRED</c>, a replayed authenticator <c>GSS_S_FAILURE | GSS_S_DUPLICATE_TOKEN</c>, and a clock
    /// skew, a refused principal or any other failure <c>GSS_S_FAILURE</c>.
    /// </para>
    /// <para>All members are thread safe.</para>
    /// </remarks>
    public sealed class OpenNfsManagedKerberosMechanism : IRpcSecGssConnectionAwareMechanism
    {
        private const int KeyUsageTicket = 2;
        private const int KeyUsageAuthenticator = 11;
        private const int KeyUsageApReply = 12;
        private const uint TicketFlagInvalid = 0x01000000;
        private const int HandleLength = 16;
        private const int MitKrb5ErrorTableBase = -1765328384;

        private readonly IOpenNfsKerberosAcceptor _Acceptor;
        private readonly IOpenNfsKerberosReplayCache _ReplayCache;
        private readonly TimeSpan _MaximumClockSkew;
        private readonly TimeSpan _IdleContextLifetime;
        private readonly int _MaximumContexts;
        private readonly KerberosEncryptionType[] _EncryptionTypes;
        private readonly Action<string>? _DiagnosticLogger;
        private readonly ConcurrentDictionary<string, KerberosAcceptedContext> _Contexts = new ConcurrentDictionary<string, KerberosAcceptedContext>(StringComparer.Ordinal);
        private readonly object _SweepLock = new object();

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsManagedKerberosMechanism"/> class.
        /// </summary>
        /// <param name="options">The options; read once.</param>
        /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
        public OpenNfsManagedKerberosMechanism(OpenNfsManagedKerberosMechanismOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            _Acceptor = options.Acceptor;
            _ReplayCache = options.ReplayCache;
            _MaximumClockSkew = options.MaximumClockSkew;
            _IdleContextLifetime = options.IdleContextLifetime;
            _MaximumContexts = options.MaximumContexts;
            _EncryptionTypes = new List<KerberosEncryptionType>(options.EncryptionTypes).ToArray();
            _DiagnosticLogger = options.DiagnosticLogger;
        }

        /// <inheritdoc />
        public RpcSecGssMechanismName MechanismName => RpcSecGssMechanismName.KerberosV5;

        /// <summary>
        /// Gets the number of established contexts the mechanism holds.
        /// </summary>
        public int ContextCount => _Contexts.Count;

        /// <summary>
        /// Returns the MIT krb5 minor status for an RFC 4120 Section 7.5.9 error number, as this mechanism reports it in
        /// <c>rpc_gss_init_res.gss_minor</c>: <c>ERROR_TABLE_BASE_krb5</c> (-1765328384) plus the error number.
        /// </summary>
        /// <param name="kerberosErrorNumber">The Kerberos error number, for example 37 for KRB_AP_ERR_SKEW.</param>
        /// <returns>The minor status.</returns>
        public static uint GetMinorStatus(int kerberosErrorNumber)
        {
            return unchecked((uint)(MitKrb5ErrorTableBase + kerberosErrorNumber));
        }

        /// <inheritdoc />
        public ValueTask<RpcSecGssAcceptResult> AcceptSecurityContextAsync(
            ReadOnlyMemory<byte> contextHandle,
            ReadOnlyMemory<byte> inboundToken,
            CancellationToken cancellationToken)
        {
            return AcceptSecurityContextAsync(new RpcSecGssAcceptRequest(contextHandle, inboundToken, null, null), cancellationToken);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        public async ValueTask<RpcSecGssAcceptResult> AcceptSecurityContextAsync(RpcSecGssAcceptRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            // Kerberos V5 completes in one round (RFC 4121 Section 4.1); a CONTINUE_INIT has no context to continue.
            if (!request.ContextHandle.IsEmpty)
            {
                return Fail(RpcSecGssMajorStatus.NoContext, 0, "CONTINUE_INIT for a Kerberos V5 context, which completes in one round.");
            }

            string mechanismOid;
            ushort tokenId;
            ReadOnlyMemory<byte> message;
            try
            {
                KerberosGssToken.Unwrap(request.InboundToken, out mechanismOid, out tokenId, out message);
            }
            catch (KerberosEncodingException exception)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveToken, 0, "The token is not a GSS-API initial context token: " + exception.Message);
            }

            if (!string.Equals(mechanismOid, KerberosGssToken.KerberosV5Oid, StringComparison.Ordinal))
            {
                return Fail(RpcSecGssMajorStatus.BadMechanism, 0, "The token names mechanism " + mechanismOid + ", not Kerberos V5 (" + KerberosGssToken.KerberosV5Oid + ").");
            }

            if (tokenId != KerberosGssToken.TokenIdApRequest)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveToken, GetMinorStatus((int)KerberosErrorCode.MessageType), "The token has TOK_ID " + tokenId.ToString("X4", CultureInfo.InvariantCulture) + ", not KRB_AP_REQ (0100).");
            }

            KerberosApRequest apRequest;
            try
            {
                apRequest = KerberosMessageCodec.DecodeApRequest(message);
            }
            catch (KerberosEncodingException exception)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveToken, GetMinorStatus((int)KerberosErrorCode.Generic), "The KRB_AP_REQ does not decode: " + exception.Message);
            }

            return await AcceptApRequestAsync(apRequest, request.Connection, request.ExportHint, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public ValueTask<bool> VerifyMicAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> message, ReadOnlyMemory<byte> checksum, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            KerberosAcceptedContext? context = Find(contextHandle);
            if (context is null)
            {
                return new ValueTask<bool>(false);
            }

            bool verified = KerberosPerMessageToken.VerifyMic(context.EncryptionType, context.Key, fromAcceptor: false, acceptorSubkey: false, message.Span, checksum.Span);
            return new ValueTask<bool>(verified);
        }

        /// <inheritdoc />
        /// <exception cref="InvalidOperationException">The context is unknown or has expired.</exception>
        public ValueTask<byte[]> ComputeMicAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            KerberosAcceptedContext context = Require(contextHandle);
            byte[] token = KerberosPerMessageToken.GetMic(context.EncryptionType, context.Key, sentByAcceptor: true, acceptorSubkey: false, context.TakeSequenceNumber(), message.Span);
            return new ValueTask<byte[]>(token);
        }

        /// <inheritdoc />
        /// <exception cref="InvalidOperationException">The context is unknown or has expired.</exception>
        /// <exception cref="CryptographicException">The token is not a sealed Wrap token from the initiator that
        /// decrypts with the context key.</exception>
        public ValueTask<byte[]> UnwrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> wrappedPayload, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            KerberosAcceptedContext context = Require(contextHandle);

            // RFC 2203 Section 5.3.2.3: the privacy service needs confidentiality, so an unsealed Wrap token is refused.
            if (!KerberosPerMessageToken.TryUnwrap(context.EncryptionType, context.Key, fromAcceptor: false, acceptorSubkey: false, wrappedPayload.Span, out byte[]? plaintext, out bool confidential)
                || plaintext is null
                || !confidential)
            {
                throw new CryptographicException("The RPCSEC_GSS privacy body is not a sealed RFC 4121 Wrap token from the initiator that decrypts with the context key.");
            }

            return new ValueTask<byte[]>(plaintext);
        }

        /// <inheritdoc />
        /// <exception cref="InvalidOperationException">The context is unknown or has expired.</exception>
        public ValueTask<byte[]> WrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            KerberosAcceptedContext context = Require(contextHandle);
            byte[] token = KerberosPerMessageToken.Wrap(context.EncryptionType, context.Key, sentByAcceptor: true, acceptorSubkey: false, context.TakeSequenceNumber(), plaintext.Span);
            return new ValueTask<byte[]>(token);
        }

        /// <inheritdoc />
        public ValueTask DeleteSecurityContextAsync(ReadOnlyMemory<byte> contextHandle, CancellationToken cancellationToken)
        {
            if (_Contexts.TryRemove(Convert.ToHexString(contextHandle.Span), out KerberosAcceptedContext? removed))
            {
                removed.Clear();
            }

            return ValueTask.CompletedTask;
        }

        private async ValueTask<RpcSecGssAcceptResult> AcceptApRequestAsync(KerberosApRequest request, RpcConnectionInfo? connection, string? exportHint, CancellationToken cancellationToken)
        {
            KerberosTicket ticket = request.Ticket;
            KerberosPrincipalName serviceName = ticket.ServerName!;
            string service = serviceName + "@" + ticket.Realm;

            if ((request.Options & KerberosApRequest.OptionUseSessionKey) != 0)
            {
                return Fail(RpcSecGssMajorStatus.Failure, GetMinorStatus((int)KerberosErrorCode.Method), "The AP-REQ for " + service + " asks for user-to-user authentication (use-session-key), which is not supported.");
            }

            KerberosEncryptionType ticketType = (KerberosEncryptionType)ticket.EncryptedPart.EncryptionType;
            if (!IsEnabled(ticketType))
            {
                return Fail(RpcSecGssMajorStatus.NoCredentials, GetMinorStatus((int)KerberosErrorCode.EncryptionTypeNotSupported), "The ticket for " + service + " is encrypted with encryption type " + (int)ticketType + ", which is not enabled.");
            }

            IReadOnlyList<KerberosKey> keys;
            try
            {
                keys = await _Acceptor.GetServiceKeysAsync(
                    new OpenNfsKerberosKeyRequest(ticket.Realm, serviceName, ticketType, ticket.EncryptedPart.KeyVersionNumber, connection, exportHint),
                    cancellationToken).ConfigureAwait(false) ?? Array.Empty<KerberosKey>();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return Fail(RpcSecGssMajorStatus.Failure, GetMinorStatus((int)KerberosErrorCode.Generic), "The Kerberos acceptor failed to return keys for " + service + ": " + exception.GetType().Name + ": " + exception.Message);
            }

            List<KerberosKey> candidates = new List<KerberosKey>();
            bool sawType = false;
            foreach (KerberosKey key in keys)
            {
                if (key is null || key.EncryptionType != ticketType)
                {
                    continue;
                }

                sawType = true;
                if (key.KeyVersionNumber.HasValue && ticket.EncryptedPart.KeyVersionNumber.HasValue && key.KeyVersionNumber.Value != ticket.EncryptedPart.KeyVersionNumber.Value)
                {
                    continue;
                }

                candidates.Add(key);
            }

            if (candidates.Count == 0)
            {
                return sawType
                    ? Fail(RpcSecGssMajorStatus.NoCredentials, GetMinorStatus((int)KerberosErrorCode.BadKeyVersion), "No " + ticketType + " key of version " + ticket.EncryptedPart.KeyVersionNumber + " is available for " + service + ".")
                    : Fail(RpcSecGssMajorStatus.NoCredentials, GetMinorStatus((int)KerberosErrorCode.NoKey), "No " + ticketType + " key is available for " + service + ".");
            }

            byte[]? ticketPlaintext = null;
            foreach (KerberosKey candidate in candidates)
            {
                if (KerberosCryptography.TryDecrypt(ticketType, candidate.KeyValue, KeyUsageTicket, ticket.EncryptedPart.Cipher, out ticketPlaintext) && ticketPlaintext is not null)
                {
                    break;
                }

                ticketPlaintext = null;
            }

            if (ticketPlaintext is null)
            {
                return Fail(RpcSecGssMajorStatus.BadSignature, GetMinorStatus((int)KerberosErrorCode.Modified), "The ticket for " + service + " does not decrypt with any " + ticketType + " key the acceptor returned (KRB_AP_ERR_MODIFIED).");
            }

            KerberosEncTicketPart ticketPart;
            try
            {
                ticketPart = KerberosMessageCodec.DecodeEncTicketPart(ticketPlaintext);
            }
            catch (KerberosEncodingException exception)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveCredential, GetMinorStatus((int)KerberosErrorCode.Generic), "The decrypted ticket for " + service + " is not an EncTicketPart: " + exception.Message);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(ticketPlaintext);
            }

            KerberosKey sessionKey = ticketPart.SessionKey!;
            if (!IsEnabled(sessionKey.EncryptionType))
            {
                return Fail(RpcSecGssMajorStatus.Failure, GetMinorStatus((int)KerberosErrorCode.EncryptionTypeNotSupported), "The ticket session key for " + service + " has encryption type " + (int)sessionKey.EncryptionType + ", which is not enabled.");
            }

            if (request.Authenticator.EncryptionType != (int)sessionKey.EncryptionType
                || !KerberosCryptography.TryDecrypt(sessionKey.EncryptionType, sessionKey.KeyValue, KeyUsageAuthenticator, request.Authenticator.Cipher, out byte[]? authenticatorPlaintext)
                || authenticatorPlaintext is null)
            {
                return Fail(RpcSecGssMajorStatus.BadSignature, GetMinorStatus((int)KerberosErrorCode.Modified), "The authenticator for " + service + " does not decrypt with the ticket session key (KRB_AP_ERR_MODIFIED).");
            }

            KerberosAuthenticator authenticator;
            try
            {
                authenticator = KerberosMessageCodec.DecodeAuthenticator(authenticatorPlaintext);
            }
            catch (KerberosEncodingException exception)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveToken, GetMinorStatus((int)KerberosErrorCode.Generic), "The decrypted authenticator for " + service + " is not an Authenticator: " + exception.Message);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(authenticatorPlaintext);
            }

            string client = ticketPart.ClientName + "@" + ticketPart.ClientRealm;

            // RFC 4120 Section 3.2.3: the authenticator's client must be the ticket's client.
            if (!string.Equals(authenticator.ClientRealm, ticketPart.ClientRealm, StringComparison.Ordinal) || !ticketPart.ClientName!.ComponentsEqual(authenticator.ClientName))
            {
                return Fail(RpcSecGssMajorStatus.DefectiveCredential, GetMinorStatus((int)KerberosErrorCode.BadMatch), "The authenticator names " + authenticator.ClientName + "@" + authenticator.ClientRealm + " but the ticket was issued to " + client + " (KRB_AP_ERR_BADMATCH).");
            }

            if ((ticketPart.Flags & TicketFlagInvalid) != 0)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveCredential, GetMinorStatus((int)KerberosErrorCode.TicketNotYetValid), "The ticket of " + client + " for " + service + " has the INVALID flag (KRB_AP_ERR_TKT_NYV).");
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset clientTime = authenticator.ClientTime.AddTicks(authenticator.Microseconds * 10L);
            if (clientTime > now + _MaximumClockSkew || clientTime < now - _MaximumClockSkew)
            {
                return Fail(RpcSecGssMajorStatus.Failure, GetMinorStatus((int)KerberosErrorCode.Skew), "The authenticator of " + client + " carries time " + clientTime.ToString("u", CultureInfo.InvariantCulture) + ", more than " + _MaximumClockSkew + " from the server time " + now.ToString("u", CultureInfo.InvariantCulture) + " (KRB_AP_ERR_SKEW).");
            }

            DateTimeOffset startTime = ticketPart.StartTime ?? ticketPart.AuthTime;
            if (startTime - _MaximumClockSkew > now)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveCredential, GetMinorStatus((int)KerberosErrorCode.TicketNotYetValid), "The ticket of " + client + " for " + service + " starts at " + startTime.ToString("u", CultureInfo.InvariantCulture) + " (KRB_AP_ERR_TKT_NYV).");
            }

            if (now - _MaximumClockSkew > ticketPart.EndTime)
            {
                return Fail(RpcSecGssMajorStatus.CredentialsExpired, GetMinorStatus((int)KerberosErrorCode.TicketExpired), "The ticket of " + client + " for " + service + " expired at " + ticketPart.EndTime.ToString("u", CultureInfo.InvariantCulture) + " (KRB_AP_ERR_TKT_EXPIRED).");
            }

            // RFC 4121 Section 4.1.1: the Kerberos V5 GSS-API mechanism carries its flags in an authenticator checksum of
            // type 0x8003, which "MUST" be present.
            if (authenticator.ChecksumType != KerberosGssChecksum.ChecksumType || authenticator.Checksum is null)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveToken, GetMinorStatus((int)KerberosErrorCode.InappropriateChecksum), "The authenticator of " + client + " carries checksum type " + (authenticator.ChecksumType?.ToString(CultureInfo.InvariantCulture) ?? "none") + ", not the GSS-API checksum 0x8003 (KRB_AP_ERR_INAPP_CKSUM).");
            }

            uint contextFlags;
            try
            {
                contextFlags = KerberosGssChecksum.Decode(authenticator.Checksum).Flags;
            }
            catch (KerberosEncodingException exception)
            {
                return Fail(RpcSecGssMajorStatus.DefectiveToken, GetMinorStatus((int)KerberosErrorCode.InappropriateChecksum), "The GSS-API checksum of " + client + " is malformed: " + exception.Message);
            }

            KerberosKey contextKey = authenticator.Subkey ?? sessionKey;
            if (!IsEnabled(contextKey.EncryptionType))
            {
                return Fail(RpcSecGssMajorStatus.Failure, GetMinorStatus((int)KerberosErrorCode.EncryptionTypeNotSupported), "The initiator subkey of " + client + " has encryption type " + (int)contextKey.EncryptionType + ", which is not enabled.");
            }

            // RFC 4120 Section 3.2.3: an authenticator already seen within the skew window is a replay.
            bool fresh;
            try
            {
                fresh = await _ReplayCache.TryAddAsync(ComputeReplayKey(service, client, authenticator, request.Authenticator.Cipher), clientTime + _MaximumClockSkew, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return Fail(RpcSecGssMajorStatus.Failure, GetMinorStatus((int)KerberosErrorCode.Generic), "The Kerberos replay cache failed: " + exception.GetType().Name + ": " + exception.Message);
            }

            if (!fresh)
            {
                return Fail(RpcSecGssMajorStatus.Failure | RpcSecGssMajorStatus.DuplicateToken, GetMinorStatus((int)KerberosErrorCode.Replay), "The authenticator of " + client + " for " + service + " was already used (KRB_AP_ERR_REPEAT).");
            }

            OpenNfsKerberosPrincipalContext principal = new OpenNfsKerberosPrincipalContext(
                ticketPart.ClientRealm,
                ticketPart.ClientName,
                ticket.Realm,
                serviceName,
                ticketPart.AuthTime,
                ticketPart.EndTime,
                ticketPart.Flags,
                connection,
                exportHint);
            bool authorized;
            try
            {
                authorized = await _Acceptor.AuthorizePrincipalAsync(principal, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return Fail(RpcSecGssMajorStatus.Failure, 0, "The Kerberos acceptor failed to authorize " + client + ": " + exception.GetType().Name + ": " + exception.Message);
            }

            if (!authorized)
            {
                return Fail(RpcSecGssMajorStatus.Failure, 0, "The Kerberos acceptor refused the principal " + client + " for " + service + ".");
            }

            // RFC 4121 Section 4.1: with mutual authentication the acceptor answers with a KRB_AP_REP whose sequence number
            // starts its own tokens; without it, the acceptor's tokens continue from the initiator's sequence number.
            bool mutual = (request.Options & KerberosApRequest.OptionMutualRequired) != 0 || (contextFlags & KerberosGssChecksum.FlagMutual) != 0;
            uint acceptorSequence = authenticator.SequenceNumber ?? 0U;
            byte[] outboundToken = Array.Empty<byte>();
            if (mutual)
            {
                acceptorSequence = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue) & 0x3FFFFFFFU;
                KerberosEncApRepPart replyPart = new KerberosEncApRepPart
                {
                    ClientTime = authenticator.ClientTime,
                    Microseconds = authenticator.Microseconds,
                    SequenceNumber = acceptorSequence,
                };
                byte[] replyPlaintext = KerberosMessageCodec.EncodeEncApRepPart(replyPart);
                KerberosApReply reply = new KerberosApReply
                {
                    EncryptedPart = new KerberosEncryptedData
                    {
                        EncryptionType = (int)sessionKey.EncryptionType,
                        Cipher = KerberosCryptography.Encrypt(sessionKey.EncryptionType, sessionKey.KeyValue, KeyUsageApReply, replyPlaintext),
                    },
                };
                outboundToken = KerberosGssToken.Wrap(KerberosGssToken.TokenIdApReply, KerberosMessageCodec.EncodeApReply(reply));
            }

            byte[] handle = RandomNumberGenerator.GetBytes(HandleLength);
            byte[] keyBytes = contextKey.CopyKeyValue();
            KerberosAcceptedContext accepted;
            try
            {
                accepted = new KerberosAcceptedContext(contextKey.EncryptionType, keyBytes, acceptorSequence, client, ticketPart.ClientRealm, service, ticketPart.EndTime);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(keyBytes);
            }

            Register(Convert.ToHexString(handle), accepted);
            return new RpcSecGssAcceptResult(handle, RpcSecGssMajorStatus.Complete, 0U, outboundToken, isContextEstablished: true, client)
            {
                InitiatorRealm = ticketPart.ClientRealm,
                ServicePrincipal = service,
            };
        }

        private void Register(string key, KerberosAcceptedContext context)
        {
            _Contexts[key] = context;
            if (_Contexts.Count <= _MaximumContexts)
            {
                return;
            }

            lock (_SweepLock)
            {
                DateTime now = DateTime.UtcNow;
                DateTimeOffset nowOffset = DateTimeOffset.UtcNow;
                string? oldestKey = null;
                DateTime oldest = DateTime.MaxValue;
                foreach (KeyValuePair<string, KerberosAcceptedContext> entry in _Contexts)
                {
                    if (now - entry.Value.LastUsedUtc > _IdleContextLifetime || nowOffset - _MaximumClockSkew > entry.Value.ExpiresAt)
                    {
                        Remove(entry.Key);
                    }
                    else if (!string.Equals(entry.Key, key, StringComparison.Ordinal) && entry.Value.LastUsedUtc < oldest)
                    {
                        oldest = entry.Value.LastUsedUtc;
                        oldestKey = entry.Key;
                    }
                }

                if (_Contexts.Count > _MaximumContexts && oldestKey is not null)
                {
                    Remove(oldestKey);
                }
            }
        }

        private KerberosAcceptedContext? Find(ReadOnlyMemory<byte> contextHandle)
        {
            if (contextHandle.Length != HandleLength)
            {
                return null;
            }

            string key = Convert.ToHexString(contextHandle.Span);
            if (!_Contexts.TryGetValue(key, out KerberosAcceptedContext? context))
            {
                return null;
            }

            // The context ends with its ticket (RFC 4121 Section 4.1, RFC 2743 Section 1.2.6) and when it has gone unused
            // too long; the client then gets RPCSEC_GSS_CREDPROBLEM and creates a new context.
            if (DateTimeOffset.UtcNow - _MaximumClockSkew > context.ExpiresAt || DateTime.UtcNow - context.LastUsedUtc > _IdleContextLifetime)
            {
                Remove(key);
                return null;
            }

            context.Touch();
            return context;
        }

        private KerberosAcceptedContext Require(ReadOnlyMemory<byte> contextHandle)
        {
            return Find(contextHandle) ?? throw new InvalidOperationException("No established Kerberos V5 context has this handle; it was never created, was destroyed, or has expired.");
        }

        private void Remove(string key)
        {
            if (_Contexts.TryRemove(key, out KerberosAcceptedContext? removed))
            {
                removed.Clear();
            }
        }

        private bool IsEnabled(KerberosEncryptionType encryptionType)
        {
            return KerberosCryptography.IsSupported(encryptionType) && Array.IndexOf(_EncryptionTypes, encryptionType) >= 0;
        }

        private RpcSecGssAcceptResult Fail(RpcSecGssMajorStatus major, uint minor, string diagnostic)
        {
            _DiagnosticLogger?.Invoke("RPCSEC_GSS Kerberos context refused (gss_major 0x" + ((uint)major).ToString("X8", CultureInfo.InvariantCulture) + ", gss_minor 0x" + minor.ToString("X8", CultureInfo.InvariantCulture) + "): " + diagnostic);
            return new RpcSecGssAcceptResult(ReadOnlyMemory<byte>.Empty, major, minor, ReadOnlyMemory<byte>.Empty, isContextEstablished: false, initiatorPrincipal: null);
        }

        private static string ComputeReplayKey(string service, string client, KerberosAuthenticator authenticator, byte[] authenticatorCipher)
        {
            byte[] prefix = Encoding.UTF8.GetBytes(service + "\n" + client + "\n" + authenticator.ClientTime.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + "." + authenticator.Microseconds.ToString(CultureInfo.InvariantCulture) + "\n");
            byte[] input = new byte[prefix.Length + authenticatorCipher.Length];
            prefix.CopyTo(input, 0);
            authenticatorCipher.CopyTo(input, prefix.Length);
            return Convert.ToHexString(SHA256.HashData(input));
        }
    }
}
