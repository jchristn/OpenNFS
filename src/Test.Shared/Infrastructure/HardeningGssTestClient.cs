namespace Test.Shared.Infrastructure
{
    using System;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// An RPCSEC_GSS version 1 client written from RFC 2203 for the hardening tests, independent of the server code it
    /// tests: it encodes the credential, the header checksum and the integrity and privacy bodies itself, and checks every
    /// reply verifier and body. One instance holds one connection and at most one context.
    /// </summary>
    internal sealed class HardeningGssTestClient : IAsyncDisposable
    {
        internal const uint GssProcData = 0U;
        internal const uint GssProcInit = 1U;
        internal const uint GssProcContinueInit = 2U;
        internal const uint GssProcDestroy = 3U;
        internal const uint ServiceNone = 1U;
        internal const uint ServiceIntegrity = 2U;
        internal const uint ServicePrivacy = 3U;
        internal const uint GssComplete = 0U;
        internal const uint GssContinueNeeded = 1U;

        private static int _XidSeed = 0x47530000;

        private readonly HardeningRawSocket _Socket;
        private HardeningGssTestClient? _SequenceOwner;
        private uint _NextSequence = 1U;

        private HardeningGssTestClient(HardeningRawSocket socket, uint program, uint version)
        {
            _Socket = socket;
            Program = program;
            Version = version;
        }

        internal static TimeSpan ReplyTimeout { get; } = TimeSpan.FromSeconds(10);

        internal static TimeSpan SilenceTimeout { get; } = TimeSpan.FromMilliseconds(1500);

        internal uint Program { get; }

        internal uint Version { get; }

        internal byte[] Handle { get; private set; } = Array.Empty<byte>();

        internal byte[] Key { get; private set; } = Array.Empty<byte>();

        internal uint Window { get; private set; }

        /// <summary>
        /// Gets or sets the next sequence number; clients sharing a context share it, because the server keeps one window
        /// per context.
        /// </summary>
        internal uint NextSequence
        {
            get
            {
                return _SequenceOwner is null ? _NextSequence : _SequenceOwner.NextSequence;
            }

            set
            {
                if (_SequenceOwner is null)
                {
                    _NextSequence = value;
                }
                else
                {
                    _SequenceOwner.NextSequence = value;
                }
            }
        }

        internal static async Task<HardeningGssTestClient> ConnectAsync(int port, uint program, uint version, CancellationToken cancellationToken)
        {
            HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            return new HardeningGssTestClient(socket, program, version);
        }

        internal static uint NewXid()
        {
            return (uint)Interlocked.Increment(ref _XidSeed);
        }

        /// <summary>
        /// Creates a context (RFC 2203 Section 5.2) and checks every reply: CONTINUE_NEEDED carries a handle and the NULL
        /// verifier, COMPLETE carries the same handle and the checksum of seq_window.
        /// </summary>
        internal async Task EstablishAsync(string principal, bool twoStep, CancellationToken cancellationToken)
        {
            string initToken = (twoStep ? HardeningGssTestMechanism.TwoStepPrefix : HardeningGssTestMechanism.OneStepPrefix) + principal;
            HardeningGssInitReply first = await InitAsync(GssProcInit, Array.Empty<byte>(), Encoding.UTF8.GetBytes(initToken), cancellationToken).ConfigureAwait(false);
            HardeningGssInitReply final = first;
            if (twoStep)
            {
                if (first.Major != GssContinueNeeded || first.Handle.Length == 0 || first.VerifierFlavor != auth_flavor.AUTH_NONE)
                {
                    throw new InvalidOperationException("RFC 2203 Section 5.2.3.1: the first reply of a two-step creation must be GSS_S_CONTINUE_NEEDED with a handle and the NULL verifier; got " + first.Describe());
                }

                final = await InitAsync(GssProcContinueInit, first.Handle, Encoding.UTF8.GetBytes(HardeningGssTestMechanism.ContinueToken), cancellationToken).ConfigureAwait(false);
                if (!final.Handle.AsSpan().SequenceEqual(first.Handle))
                {
                    throw new InvalidOperationException("RFC 2203 Section 5.2.2: the handle must not change across CONTINUE_INIT; got " + final.Describe());
                }
            }

            if (final.Major != GssComplete || final.Handle.Length == 0 || final.VerifierFlavor != auth_flavor.RPCSEC_GSS)
            {
                throw new InvalidOperationException("RFC 2203 Section 5.2.3.1: the completing reply must be GSS_S_COMPLETE with a handle and an RPCSEC_GSS verifier; got " + final.Describe());
            }

            byte[] key = HardeningGssTestCrypto.DeriveKey(principal, final.Handle);
            if (!HardeningGssTestCrypto.VerifyMic(key, UInt32(final.Window), final.VerifierBody))
            {
                throw new InvalidOperationException("RFC 2203 Section 5.2.3.1: the completing reply's verifier must be the checksum of seq_window " + final.Window + "; got " + final.Describe());
            }

            Handle = final.Handle;
            Key = key;
            Window = final.Window;
        }

        /// <summary>
        /// Uses the context another client created: RPCSEC_GSS contexts are not bound to a connection or program.
        /// </summary>
        internal void AdoptContext(HardeningGssTestClient other)
        {
            Handle = other.Handle;
            Key = other.Key;
            Window = other.Window;
            _SequenceOwner = other;
        }

        /// <summary>
        /// Uses a handle the server never issued, with an arbitrary key.
        /// </summary>
        internal void UseForeignContext(byte[] handle)
        {
            Handle = handle;
            Key = HardeningGssTestCrypto.DeriveKey("nobody", handle);
            _SequenceOwner = null;
        }

        /// <summary>
        /// Sends a call with an AUTH_NONE credential and verifier on this client's connection.
        /// </summary>
        internal async Task<HardeningReadResult> CallAuthNoneAsync(uint xid, uint procedure, byte[] arguments, CancellationToken cancellationToken)
        {
            byte[] message = HardeningRpcWire.Call(xid, Program, Version, procedure, arguments: arguments);
            return await SendAsync(message, ReplyTimeout, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends a call with an AUTH_SYS credential (uid and gid 0) and an AUTH_NONE verifier on this client's connection.
        /// MOUNT MNT needs it: RFC 1813 5.2.1 requires AUTH_UNIX or better.
        /// </summary>
        internal async Task<HardeningReadResult> CallAuthSysAsync(uint xid, uint procedure, byte[] arguments, CancellationToken cancellationToken)
        {
            byte[] message = HardeningRpcWire.Call(
                xid,
                Program,
                Version,
                procedure,
                credentialFlavor: HardeningRpcWire.AuthSys,
                credentialBody: HardeningRpcWire.AuthSysBody("hardening-gss", 0U, 0U, Array.Empty<uint>()),
                arguments: arguments);
            return await SendAsync(message, ReplyTimeout, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends one creation request on NULLPROC with the NULL verifier and decodes rpc_gss_init_res.
        /// </summary>
        internal async Task<HardeningGssInitReply> InitAsync(uint gssProc, byte[] handle, byte[] token, CancellationToken cancellationToken)
        {
            XdrWriter arguments = new XdrWriter();
            arguments.WriteVariableOpaque(token);
            uint xid = NewXid();
            byte[] message = EncodeCall(xid, 0U, EncodeCredential(gssProc, 0U, ServiceNone, handle), null, arguments.ToArray());
            HardeningReadResult read = await SendAsync(message, ReplyTimeout, cancellationToken).ConfigureAwait(false);
            return HardeningGssInitReply.From(read, xid);
        }

        /// <summary>
        /// Sends a DATA request with the next sequence number and checks the reply.
        /// </summary>
        internal Task<HardeningGssReply> CallAsync(uint procedure, byte[] arguments, uint service, CancellationToken cancellationToken)
        {
            uint sequence = NextSequence;
            NextSequence++;
            return CallWithSequenceAsync(procedure, arguments, service, sequence, NewXid(), ReplyTimeout, cancellationToken);
        }

        /// <summary>
        /// Sends a DATA request with the given sequence number and transaction identifier and checks the reply.
        /// </summary>
        internal async Task<HardeningGssReply> CallWithSequenceAsync(uint procedure, byte[] arguments, uint service, uint sequence, uint xid, TimeSpan timeout, CancellationToken cancellationToken)
        {
            byte[] message = BuildDataCall(xid, procedure, arguments, service, sequence, GssProcData, tamperHeaderChecksum: false, bodySequence: sequence);
            HardeningReadResult read = await SendAsync(message, timeout, cancellationToken).ConfigureAwait(false);
            return CheckReply(read, xid, sequence, service);
        }

        /// <summary>
        /// Sends RPCSEC_GSS_DESTROY on NULLPROC (RFC 2203 Section 5.4) with the next sequence number.
        /// </summary>
        internal async Task<HardeningGssReply> DestroyAsync(uint procedure, CancellationToken cancellationToken)
        {
            uint sequence = NextSequence;
            NextSequence++;
            uint xid = NewXid();
            byte[] message = BuildDataCall(xid, procedure, Array.Empty<byte>(), ServiceNone, sequence, GssProcDestroy, tamperHeaderChecksum: false, bodySequence: sequence);
            HardeningReadResult read = await SendAsync(message, ReplyTimeout, cancellationToken).ConfigureAwait(false);
            return CheckReply(read, xid, sequence, ServiceNone);
        }

        /// <summary>
        /// Encodes a complete RPCSEC_GSS call with this client's context.
        /// </summary>
        internal byte[] BuildDataCall(uint xid, uint procedure, byte[] arguments, uint service, uint sequence, uint gssProc, bool tamperHeaderChecksum, uint bodySequence)
        {
            byte[] credential = EncodeCredential(gssProc, sequence, service, Handle);
            byte[] checksumInput = EncodeHeaderChecksumInput(xid, procedure, credential);
            byte[] checksum = HardeningGssTestCrypto.Mic(Key, checksumInput);
            if (tamperHeaderChecksum)
            {
                checksum[0] ^= 0xFF;
            }

            return EncodeCall(xid, procedure, credential, checksum, EncodeBody(arguments, service, bodySequence));
        }

        /// <summary>
        /// Encodes procedure arguments as the service requires (RFC 2203 Section 5.3.2).
        /// </summary>
        internal byte[] EncodeBody(byte[] arguments, uint service, uint sequence)
        {
            if (service == ServiceNone)
            {
                return arguments;
            }

            byte[] dataBody = Concat(UInt32(sequence), arguments);
            XdrWriter writer = new XdrWriter();
            if (service == ServiceIntegrity)
            {
                writer.WriteVariableOpaque(dataBody);
                writer.WriteVariableOpaque(HardeningGssTestCrypto.Mic(Key, dataBody));
            }
            else
            {
                writer.WriteVariableOpaque(HardeningGssTestCrypto.Wrap(Key, dataBody));
            }

            return writer.ToArray();
        }

        /// <summary>
        /// Sends raw bytes as one record and reads the reply or its absence.
        /// </summary>
        internal async Task<HardeningReadResult> SendAsync(byte[] message, TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (!await _Socket.TryWriteAsync(HardeningRawSocket.Frame(message), cancellationToken).ConfigureAwait(false))
            {
                return new HardeningReadResult(null, HardeningReadOutcome.Closed);
            }

            return await _Socket.ReadReplyAsync(timeout, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Checks a reply to a DATA or DESTROY request: the verifier of an accepted reply must be the checksum of the request's
        /// sequence number, and a SUCCESS body must verify or unwrap and carry that sequence number (RFC 2203 Section 5.3.3.2).
        /// </summary>
        internal HardeningGssReply CheckReply(HardeningReadResult read, uint xid, uint sequence, uint service)
        {
            RpcMessageEnvelope? reply = read.Reply;
            if (read.Outcome != HardeningReadOutcome.Reply || reply is null)
            {
                return new HardeningGssReply(read.Outcome, null, false, false, Array.Empty<byte>(), null);
            }

            if (reply.Header.xid != xid)
            {
                return new HardeningGssReply(read.Outcome, reply, false, false, Array.Empty<byte>(), "xid " + reply.Header.xid + " answers another call than " + xid);
            }

            accepted_reply? accepted = reply.Header.body?.rbody?.stat == reply_stat.MSG_ACCEPTED ? reply.Header.body.rbody.areply : null;
            if (accepted is null)
            {
                return new HardeningGssReply(read.Outcome, reply, false, false, Array.Empty<byte>(), null);
            }

            bool verifierValid = accepted.verf?.flavor == auth_flavor.RPCSEC_GSS
                && HardeningGssTestCrypto.VerifyMic(Key, UInt32(sequence), accepted.verf.body ?? Array.Empty<byte>());
            if (accepted.reply_data?.stat != accept_stat.SUCCESS || service == ServiceNone)
            {
                return new HardeningGssReply(read.Outcome, reply, verifierValid, true, reply.ProcedurePayload.ToArray(), null);
            }

            byte[] dataBody;
            try
            {
                XdrReader reader = new XdrReader(reply.ProcedurePayload);
                if (service == ServiceIntegrity)
                {
                    dataBody = reader.ReadVariableOpaque();
                    byte[] checksum = reader.ReadVariableOpaque();
                    reader.EnsureFullyConsumed();
                    if (!HardeningGssTestCrypto.VerifyMic(Key, dataBody, checksum))
                    {
                        return new HardeningGssReply(read.Outcome, reply, verifierValid, false, Array.Empty<byte>(), "the rpc_gss_integ_data checksum does not verify");
                    }
                }
                else
                {
                    byte[] wrapped = reader.ReadVariableOpaque();
                    reader.EnsureFullyConsumed();
                    dataBody = HardeningGssTestCrypto.Unwrap(Key, wrapped);
                }
            }
            catch (Exception exception) when (exception is XdrDataException || exception is System.Security.Cryptography.CryptographicException)
            {
                return new HardeningGssReply(read.Outcome, reply, verifierValid, false, Array.Empty<byte>(), "the reply body does not decode: " + exception.Message);
            }

            if (dataBody.Length < 4 || ReadUInt32(dataBody) != sequence)
            {
                return new HardeningGssReply(read.Outcome, reply, verifierValid, false, Array.Empty<byte>(), "the reply body does not carry sequence number " + sequence);
            }

            return new HardeningGssReply(read.Outcome, reply, verifierValid, true, dataBody.AsSpan(4).ToArray(), null);
        }

        internal byte[] EncodeHeaderChecksumInput(uint xid, uint procedure, byte[] credential)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(xid);
            writer.WriteUInt32(0U);
            writer.WriteUInt32(2U);
            writer.WriteUInt32(Program);
            writer.WriteUInt32(Version);
            writer.WriteUInt32(procedure);
            writer.WriteUInt32(6U);
            writer.WriteVariableOpaque(credential);
            return writer.ToArray();
        }

        internal static byte[] EncodeCredential(uint gssProc, uint sequence, uint service, byte[] handle)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(1U);
            writer.WriteUInt32(gssProc);
            writer.WriteUInt32(sequence);
            writer.WriteUInt32(service);
            writer.WriteVariableOpaque(handle);
            return writer.ToArray();
        }

        internal byte[] EncodeCall(uint xid, uint procedure, byte[] credential, byte[]? verifierChecksum, byte[] payload)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(xid);
            writer.WriteUInt32(0U);
            writer.WriteUInt32(2U);
            writer.WriteUInt32(Program);
            writer.WriteUInt32(Version);
            writer.WriteUInt32(procedure);
            writer.WriteUInt32(6U);
            writer.WriteVariableOpaque(credential);
            writer.WriteUInt32(verifierChecksum is null ? 0U : 6U);
            writer.WriteVariableOpaque(verifierChecksum ?? Array.Empty<byte>());
            writer.WriteFixedOpaque(payload);
            return writer.ToArray();
        }

        internal static byte[] UInt32(uint value)
        {
            return new byte[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
        }

        internal static uint ReadUInt32(byte[] value)
        {
            return ((uint)value[0] << 24) | ((uint)value[1] << 16) | ((uint)value[2] << 8) | value[3];
        }

        internal static byte[] Concat(byte[] first, byte[] second)
        {
            byte[] result = new byte[first.Length + second.Length];
            first.CopyTo(result, 0);
            second.CopyTo(result, first.Length);
            return result;
        }

        public ValueTask DisposeAsync()
        {
            return _Socket.DisposeAsync();
        }
    }
}
