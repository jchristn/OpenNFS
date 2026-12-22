#pragma warning disable CS1591
namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Describes a host-facing notification that a previously granted delegation was returned.
    /// </summary>
    public sealed class NfsReturnDelegationRequest : INfsCallerBearingRequest
    {
        public NfsReturnDelegationRequest(
            string exportPath,
            string sourcePath,
            ulong clientId,
            NfsDelegationKind delegationKind,
            ReadOnlyMemory<byte> stateIdOther,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exportPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

            ExportPath = exportPath;
            SourcePath = sourcePath;
            ClientId = clientId;
            DelegationKind = delegationKind;
            StateIdOther = stateIdOther.Length == 0
                ? ReadOnlyMemory<byte>.Empty
                : new ReadOnlyMemory<byte>(stateIdOther.ToArray());
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsReturnDelegationRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="exportPath">Client-visible export path of the file.</param>
        /// <param name="sourcePath">Host source identifier of the file.</param>
        /// <param name="clientId">NFSv4 client ID that holds or requests the delegation.</param>
        /// <param name="delegationKind">Kind of the delegation.</param>
        /// <param name="stateIdOther">The <c>other</c> field of the delegation stateid.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="exportPath"/> or <paramref name="sourcePath"/> is null, empty, or whitespace.</exception>
        public NfsReturnDelegationRequest(
            string exportPath,
            string sourcePath,
            ulong clientId,
            NfsDelegationKind delegationKind,
            ReadOnlyMemory<byte> stateIdOther,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(exportPath, sourcePath, clientId, delegationKind, stateIdOther, cancellationToken)
        {
            Caller = caller;
        }

        public CancellationToken CancellationToken { get; }

        public ulong ClientId { get; }

        public NfsDelegationKind DelegationKind { get; }

        public string ExportPath { get; }

        public string SourcePath { get; }

        public ReadOnlyMemory<byte> StateIdOther { get; }

        /// <summary>
        /// Gets the identity and transport context of the protocol caller that caused this request.
        /// The value is <c>null</c> when the request does not originate from a protocol call, or when the protocol
        /// path that issued it does not supply caller information.
        /// </summary>
        public NfsCallerContext? Caller { get; private set; }

        void INfsCallerBearingRequest.AttachCaller(NfsCallerContext caller)
        {
            Caller ??= caller;
        }
    }
}
