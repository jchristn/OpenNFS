namespace Test.Shared.Compliance
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An in-memory byte-range lock host for the NFSv3-family compliance servers (NLM needs <see cref="INfsLocking"/>;
    /// <c>LocalNfsFileSystem</c> does not provide it). Thread-safe through <see cref="InMemoryNfsLockManager"/>.
    /// </summary>
    internal sealed class V3ComplianceLocking : INfsLocking
    {
        private readonly InMemoryNfsLockManager _Manager = new InMemoryNfsLockManager();

        /// <inheritdoc />
        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return _Manager.ProcessAsync(request);
        }
    }
}
