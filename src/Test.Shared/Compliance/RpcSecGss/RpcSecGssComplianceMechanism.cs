namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Concurrent;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.RpcSecGss;

    /// <summary>
    /// A deterministic GSS-API stand-in for RPCSEC_GSS compliance cases (RFC 2203): tokens script the context
    /// establishment, and the MIC and wrap of a context are keyed by its handle so a test client can compute them.
    /// </summary>
    /// <remarks>
    /// Token <c>single</c> completes in one round; <c>first</c> asks for another token, which <c>second</c> answers
    /// on CONTINUE_INIT; anything else fails with GSS_S_DEFECTIVE_TOKEN. MIC = HMAC-SHA256(SHA-256(handle), message)
    /// truncated to 16 bytes; wrap = message XOR 0x5A followed by the MIC of the message.
    /// </remarks>
    internal sealed class RpcSecGssComplianceMechanism : IRpcSecGssMechanism
    {
        internal const string Principal = "alice@COMPLIANCE.TEST";

        private readonly ConcurrentDictionary<string, bool> _Contexts = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        private int _NextHandle;
        private int _Deleted;

        /// <inheritdoc />
        public RpcSecGssMechanismName MechanismName => RpcSecGssMechanismName.KerberosV5;

        internal int DeletedContexts => Volatile.Read(ref _Deleted);

        internal static byte[] Mic(ReadOnlySpan<byte> handle, ReadOnlySpan<byte> message)
        {
            byte[] key = SHA256.HashData(handle);
            return HMACSHA256.HashData(key, message).AsSpan(0, 16).ToArray();
        }

        internal static byte[] Wrap(ReadOnlySpan<byte> handle, ReadOnlySpan<byte> message)
        {
            byte[] wrapped = new byte[message.Length + 16];
            for (int index = 0; index < message.Length; index++)
            {
                wrapped[index] = (byte)(message[index] ^ 0x5A);
            }

            Mic(handle, message).CopyTo(wrapped, message.Length);
            return wrapped;
        }

        internal static byte[] Unwrap(ReadOnlySpan<byte> handle, ReadOnlySpan<byte> wrapped)
        {
            if (wrapped.Length < 16)
            {
                throw new CryptographicException("The wrapped token is shorter than its MIC.");
            }

            byte[] message = new byte[wrapped.Length - 16];
            for (int index = 0; index < message.Length; index++)
            {
                message[index] = (byte)(wrapped[index] ^ 0x5A);
            }

            if (!Mic(handle, message).AsSpan().SequenceEqual(wrapped.Slice(message.Length)))
            {
                throw new CryptographicException("The wrapped token failed its integrity check.");
            }

            return message;
        }

        /// <inheritdoc />
        public ValueTask<RpcSecGssAcceptResult> AcceptSecurityContextAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> inboundToken, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string token = Encoding.ASCII.GetString(inboundToken.Span);
            if (contextHandle.IsEmpty && (token == "single" || token == "first"))
            {
                byte[] handle = Encoding.ASCII.GetBytes("ctx-" + Interlocked.Increment(ref _NextHandle));
                bool complete = token == "single";
                _Contexts[Key(handle)] = complete;
                return ValueTask.FromResult(new RpcSecGssAcceptResult(
                    handle,
                    complete ? RpcSecGssMajorStatus.Complete : RpcSecGssMajorStatus.ContinueNeeded,
                    0,
                    Encoding.ASCII.GetBytes(complete ? "done" : "more"),
                    complete,
                    complete ? Principal : null));
            }

            if (!contextHandle.IsEmpty && token == "second" && _Contexts.TryGetValue(Key(contextHandle.Span), out bool established) && !established)
            {
                _Contexts[Key(contextHandle.Span)] = true;
                return ValueTask.FromResult(new RpcSecGssAcceptResult(contextHandle, RpcSecGssMajorStatus.Complete, 0, Encoding.ASCII.GetBytes("done"), true, Principal));
            }

            return ValueTask.FromResult(new RpcSecGssAcceptResult(contextHandle, RpcSecGssMajorStatus.DefectiveToken, 7, ReadOnlyMemory<byte>.Empty, false, null));
        }

        /// <inheritdoc />
        public ValueTask<bool> VerifyMicAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> message, ReadOnlyMemory<byte> checksum, CancellationToken cancellationToken)
        {
            RequireEstablished(contextHandle);
            return ValueTask.FromResult(Mic(contextHandle.Span, message.Span).AsSpan().SequenceEqual(checksum.Span));
        }

        /// <inheritdoc />
        public ValueTask<byte[]> ComputeMicAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
        {
            RequireEstablished(contextHandle);
            return ValueTask.FromResult(Mic(contextHandle.Span, message.Span));
        }

        /// <inheritdoc />
        public ValueTask<byte[]> UnwrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> wrappedPayload, CancellationToken cancellationToken)
        {
            RequireEstablished(contextHandle);
            return ValueTask.FromResult(Unwrap(contextHandle.Span, wrappedPayload.Span));
        }

        /// <inheritdoc />
        public ValueTask<byte[]> WrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
        {
            RequireEstablished(contextHandle);
            return ValueTask.FromResult(Wrap(contextHandle.Span, plaintext.Span));
        }

        /// <inheritdoc />
        public ValueTask DeleteSecurityContextAsync(ReadOnlyMemory<byte> contextHandle, CancellationToken cancellationToken)
        {
            if (_Contexts.TryRemove(Key(contextHandle.Span), out _))
            {
                Interlocked.Increment(ref _Deleted);
            }

            return ValueTask.CompletedTask;
        }

        private static string Key(ReadOnlySpan<byte> handle)
        {
            return Convert.ToHexString(handle);
        }

        private void RequireEstablished(ReadOnlyMemory<byte> contextHandle)
        {
            if (!_Contexts.TryGetValue(Key(contextHandle.Span), out bool established) || !established)
            {
                throw new CryptographicException("No established context has handle " + Key(contextHandle.Span) + ".");
            }
        }
    }
}
