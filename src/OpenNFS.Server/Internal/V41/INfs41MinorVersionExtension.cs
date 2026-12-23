namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Threading.Tasks;

    /// <summary>
    /// The operations a later NFSv4 minor version adds to NFSv4.1. RFC 7862 Sections 1.2 and 13 define NFSv4.2 as NFSv4.1 plus
    /// OPTIONAL operations, so the NFSv4.1 executor runs a minor version 2 COMPOUND itself (sessions, state, every NFSv4.1
    /// operation, the session reply limits) and hands only the operations this extension defines to it.
    /// Implementations are shared by every COMPOUND and must be thread safe.
    /// </summary>
    internal interface INfs41MinorVersionExtension
    {
        /// <summary>Gets the minor version this extension serves, for example 2.</summary>
        uint MinorVersion { get; }

        /// <summary>
        /// Returns true for an operation number the minor version adds (for NFSv4.2, OP_ALLOCATE 59 to OP_CLONE 71).
        /// </summary>
        /// <param name="operationNumber">The operation number from the wire.</param>
        /// <returns>True when the extension decodes and executes the operation.</returns>
        bool DefinesOperation(uint operationNumber);

        /// <summary>
        /// Decodes one operation, starting at its operation number.
        /// </summary>
        /// <param name="operation">The bytes from the operation number to the end of the request.</param>
        /// <param name="consumed">The number of bytes the operation occupied.</param>
        /// <returns>The decoded arguments, passed back to <see cref="ExecuteAsync"/>.</returns>
        /// <exception cref="OpenNFS.Rpc.Xdr.XdrDataException">Thrown when the arguments cannot be decoded.</exception>
        object DecodeArguments(ReadOnlyMemory<byte> operation, out int consumed);

        /// <summary>
        /// Executes one operation against the COMPOUND's environment (filehandles, stateids, session and client).
        /// </summary>
        /// <param name="operationNumber">The operation number.</param>
        /// <param name="arguments">The arguments <see cref="DecodeArguments"/> returned.</param>
        /// <param name="environment">The COMPOUND's environment.</param>
        /// <returns>The encoded nfs_resop4 and its status.</returns>
        Task<Nfs41OperationOutcome> ExecuteAsync(uint operationNumber, object arguments, Nfs41CompoundEnvironment environment);
    }
}
