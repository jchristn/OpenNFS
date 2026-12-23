namespace Test.Shared.Compliance
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// An export provider whose every call fails, to drive the MOUNT listener into RPC SYSTEM_ERR (RFC 5531 Section 9).
    /// </summary>
    internal sealed class RpcComplianceThrowingExportProvider : INfsExportProvider
    {
        /// <inheritdoc />
        public Task<NfsGetExportsResponse> GetExportsAsync(NfsGetExportsRequest request)
        {
            throw new InvalidOperationException("The compliance export provider fails every call by design.");
        }
    }
}
