namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// An <see cref="IRpcSecGssMechanism"/> that wants to know which connection (and, when the client named one first,
    /// which export) a context-creation token arrived on, so it can choose credentials per connection or per export.
    /// </summary>
    /// <remarks>
    /// The RPCSEC_GSS server calls <see cref="AcceptSecurityContextAsync(RpcSecGssAcceptRequest, CancellationToken)"/> in
    /// place of <see cref="IRpcSecGssMechanism.AcceptSecurityContextAsync"/> for INIT and CONTINUE_INIT (RFC 2203 Section
    /// 5.2.2) when the registered mechanism implements this interface. Implementations must be thread safe.
    /// </remarks>
    public interface IRpcSecGssConnectionAwareMechanism : IRpcSecGssMechanism
    {
        /// <summary>
        /// Begins or continues GSS-API context establishment with a token that arrived on a known connection.
        /// </summary>
        /// <param name="request">The token, the context handle and the connection. Never null.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>The acceptance result.</returns>
        ValueTask<RpcSecGssAcceptResult> AcceptSecurityContextAsync(RpcSecGssAcceptRequest request, CancellationToken cancellationToken);
    }
}
