namespace Test.Shared
{
    using System;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.RpcSecGss;

    /// <summary>
    /// A deterministic stand-in for a GSS-API mechanism: the MIC is an HMAC-SHA256 under a fixed key, and wrap is the
    /// plaintext followed by its MIC, so the decode-hardening cases can build valid and forged integrity and privacy bodies.
    /// </summary>
    internal sealed class HardeningDecodeGssMechanism : IRpcSecGssMechanism
    {
        internal const int MicLength = 32;

        internal static readonly byte[] ContextHandle = new byte[] { 0x63, 0x74, 0x78, 0x31 };

        private static readonly byte[] Key = new byte[] { 0x48, 0x44, 0x47, 0x53, 0x53, 0x2D, 0x6B, 0x65, 0x79 };

        public RpcSecGssMechanismName MechanismName => RpcSecGssMechanismName.KerberosV5;

        internal static byte[] Mic(ReadOnlySpan<byte> message)
        {
            return HMACSHA256.HashData(Key, message);
        }

        internal static byte[] Wrap(ReadOnlySpan<byte> plaintext)
        {
            byte[] wrapped = new byte[plaintext.Length + MicLength];
            plaintext.CopyTo(wrapped);
            Mic(plaintext).CopyTo(wrapped, plaintext.Length);
            return wrapped;
        }

        public ValueTask<RpcSecGssAcceptResult> AcceptSecurityContextAsync(
            ReadOnlyMemory<byte> contextHandle,
            ReadOnlyMemory<byte> inboundToken,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(new RpcSecGssAcceptResult(
                ContextHandle,
                RpcSecGssMajorStatus.Complete,
                0U,
                ReadOnlyMemory<byte>.Empty,
                isContextEstablished: true,
                initiatorPrincipal: "hardening@EXAMPLE"));
        }

        public ValueTask<bool> VerifyMicAsync(
            ReadOnlyMemory<byte> contextHandle,
            ReadOnlyMemory<byte> message,
            ReadOnlyMemory<byte> checksum,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireContext(contextHandle);
            byte[] expected = Mic(message.Span);
            return ValueTask.FromResult(CryptographicOperations.FixedTimeEquals(expected, checksum.Span));
        }

        public ValueTask<byte[]> ComputeMicAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireContext(contextHandle);
            return ValueTask.FromResult(Mic(message.Span));
        }

        public ValueTask<byte[]> UnwrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> wrappedPayload, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireContext(contextHandle);
            if (wrappedPayload.Length < MicLength)
            {
                throw new CryptographicException("The wrapped token is shorter than its MIC.");
            }

            ReadOnlySpan<byte> plaintext = wrappedPayload.Span.Slice(0, wrappedPayload.Length - MicLength);
            if (!CryptographicOperations.FixedTimeEquals(Mic(plaintext), wrappedPayload.Span.Slice(plaintext.Length)))
            {
                throw new CryptographicException("The wrapped token's MIC does not verify.");
            }

            return ValueTask.FromResult(plaintext.ToArray());
        }

        public ValueTask<byte[]> WrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireContext(contextHandle);
            return ValueTask.FromResult(Wrap(plaintext.Span));
        }

        public ValueTask DeleteSecurityContextAsync(ReadOnlyMemory<byte> contextHandle, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        private static void RequireContext(ReadOnlyMemory<byte> contextHandle)
        {
            if (!contextHandle.Span.SequenceEqual(ContextHandle))
            {
                throw new CryptographicException("The context handle does not name an established context.");
            }
        }
    }
}
