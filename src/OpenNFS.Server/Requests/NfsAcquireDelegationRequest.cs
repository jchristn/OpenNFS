#pragma warning disable CS1591
namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Describes a host-facing request to consider granting an NFSv4 delegation for an open file.
    /// </summary>
    public sealed class NfsAcquireDelegationRequest : INfsCallerBearingRequest
    {
        public NfsAcquireDelegationRequest(
            string exportPath,
            string sourcePath,
            NfsPathKind pathKind,
            ulong clientId,
            uint shareAccess,
            uint shareDeny,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exportPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

            ExportPath = exportPath;
            SourcePath = sourcePath;
            PathKind = pathKind;
            ClientId = clientId;
            ShareAccess = shareAccess;
            ShareDeny = shareDeny;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsAcquireDelegationRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="exportPath">Client-visible export path of the file.</param>
        /// <param name="sourcePath">Host source identifier of the file.</param>
        /// <param name="pathKind">Kind of the opened object.</param>
        /// <param name="clientId">NFSv4 client ID that holds or requests the delegation.</param>
        /// <param name="shareAccess">OPEN share-access bits requested by the client.</param>
        /// <param name="shareDeny">OPEN share-deny bits requested by the client.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="exportPath"/> or <paramref name="sourcePath"/> is null, empty, or whitespace.</exception>
        public NfsAcquireDelegationRequest(
            string exportPath,
            string sourcePath,
            NfsPathKind pathKind,
            ulong clientId,
            uint shareAccess,
            uint shareDeny,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(exportPath, sourcePath, pathKind, clientId, shareAccess, shareDeny, cancellationToken)
        {
            Caller = caller;
        }

        public CancellationToken CancellationToken { get; }

        public ulong ClientId { get; }

        public string ExportPath { get; }

        public NfsPathKind PathKind { get; }

        public uint ShareAccess { get; }

        public uint ShareDeny { get; }

        public string SourcePath { get; }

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
