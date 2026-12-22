namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.RpcSecGss;

    /// <summary>
    /// A deterministic RPCSEC_GSS mechanism for in-process end-to-end tests. Context creation takes one round
    /// (<c>one-step:principal</c>) or two (<c>two-step:principal</c>, answered with GSS_S_CONTINUE_NEEDED, then the token
    /// <c>response</c>); any other token is GSS_S_DEFECTIVE_TOKEN. MIC and wrap use <see cref="HardeningGssTestCrypto"/>
    /// with the key the test client derives the same way. Faults can be switched on to exercise RFC 2203 Section 5.3.3.4.
    /// Thread safe.
    /// </summary>
    internal sealed class HardeningGssTestMechanism : IRpcSecGssMechanism
    {
        internal const string OneStepPrefix = "one-step:";
        internal const string TwoStepPrefix = "two-step:";
        internal const string ContinueToken = "response";

        private readonly ConcurrentDictionary<string, Entry> _Contexts = new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);
        private readonly ConcurrentQueue<string> _Deleted = new ConcurrentQueue<string>();
        private int _NextHandle;

        public RpcSecGssMechanismName MechanismName => RpcSecGssMechanismName.KerberosV5;

        /// <summary>
        /// Gets or sets a value indicating whether GSS_GetMIC fails for four-octet messages (the reply verifier's sequence
        /// number or window).
        /// </summary>
        internal bool FailVerifierMic { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether GSS_GetMIC fails for messages longer than four octets (integrity bodies).
        /// </summary>
        internal bool FailBodyMic { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether GSS_Wrap fails.
        /// </summary>
        internal bool FailWrap { get; set; }

        /// <summary>
        /// Gets the hexadecimal handles of the contexts the server asked the mechanism to delete, in order.
        /// </summary>
        internal IReadOnlyCollection<string> DeletedHandles => _Deleted.ToArray();

        /// <summary>
        /// Gets the number of contexts the mechanism holds.
        /// </summary>
        internal int ContextCount => _Contexts.Count;

        public ValueTask<RpcSecGssAcceptResult> AcceptSecurityContextAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> inboundToken, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string token = Encoding.UTF8.GetString(inboundToken.Span);
            if (contextHandle.IsEmpty)
            {
                bool oneStep = token.StartsWith(OneStepPrefix, StringComparison.Ordinal);
                bool twoStep = token.StartsWith(TwoStepPrefix, StringComparison.Ordinal);
                if (!oneStep && !twoStep)
                {
                    return ValueTask.FromResult(Failure(RpcSecGssMajorStatus.DefectiveToken));
                }

                string principal = token.Substring(oneStep ? OneStepPrefix.Length : TwoStepPrefix.Length);
                byte[] handle = Encoding.ASCII.GetBytes("GSST" + Interlocked.Increment(ref _NextHandle).ToString("D8", System.Globalization.CultureInfo.InvariantCulture));
                Entry entry = new Entry(principal, HardeningGssTestCrypto.DeriveKey(principal, handle), established: oneStep);
                _Contexts[Convert.ToHexString(handle)] = entry;
                return ValueTask.FromResult(new RpcSecGssAcceptResult(
                    handle,
                    oneStep ? RpcSecGssMajorStatus.Complete : RpcSecGssMajorStatus.ContinueNeeded,
                    0U,
                    Encoding.UTF8.GetBytes(oneStep ? "done" : "challenge"),
                    oneStep,
                    oneStep ? principal : null));
            }

            if (!_Contexts.TryGetValue(Convert.ToHexString(contextHandle.Span), out Entry? pending) || pending.Established || token != ContinueToken)
            {
                return ValueTask.FromResult(Failure(RpcSecGssMajorStatus.DefectiveToken));
            }

            pending.Established = true;
            return ValueTask.FromResult(new RpcSecGssAcceptResult(contextHandle, RpcSecGssMajorStatus.Complete, 0U, Encoding.UTF8.GetBytes("done"), true, pending.Principal));
        }

        public ValueTask<bool> VerifyMicAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> message, ReadOnlyMemory<byte> checksum, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(HardeningGssTestCrypto.VerifyMic(Resolve(contextHandle).Key, message.Span, checksum.Span));
        }

        public ValueTask<byte[]> ComputeMicAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((message.Length == 4 && FailVerifierMic) || (message.Length > 4 && FailBodyMic))
            {
                throw new CryptographicException("Injected GSS_GetMIC failure.");
            }

            return ValueTask.FromResult(HardeningGssTestCrypto.Mic(Resolve(contextHandle).Key, message.Span));
        }

        public ValueTask<byte[]> UnwrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> wrappedPayload, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(HardeningGssTestCrypto.Unwrap(Resolve(contextHandle).Key, wrappedPayload.Span));
        }

        public ValueTask<byte[]> WrapAsync(ReadOnlyMemory<byte> contextHandle, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FailWrap)
            {
                throw new CryptographicException("Injected GSS_Wrap failure.");
            }

            return ValueTask.FromResult(HardeningGssTestCrypto.Wrap(Resolve(contextHandle).Key, plaintext.Span));
        }

        public ValueTask DeleteSecurityContextAsync(ReadOnlyMemory<byte> contextHandle, CancellationToken cancellationToken)
        {
            string key = Convert.ToHexString(contextHandle.Span);
            _Contexts.TryRemove(key, out _);
            _Deleted.Enqueue(key);
            return ValueTask.CompletedTask;
        }

        private static RpcSecGssAcceptResult Failure(RpcSecGssMajorStatus major)
        {
            return new RpcSecGssAcceptResult(ReadOnlyMemory<byte>.Empty, major, 7U, ReadOnlyMemory<byte>.Empty, false, null);
        }

        private Entry Resolve(ReadOnlyMemory<byte> contextHandle)
        {
            if (!_Contexts.TryGetValue(Convert.ToHexString(contextHandle.Span), out Entry? entry) || !entry.Established)
            {
                throw new InvalidOperationException("No established test context for the handle.");
            }

            return entry;
        }

        private sealed class Entry
        {
            internal Entry(string principal, byte[] key, bool established)
            {
                Principal = principal;
                Key = key;
                Established = established;
            }

            internal string Principal { get; }

            internal byte[] Key { get; }

            internal bool Established { get; set; }
        }
    }
}
