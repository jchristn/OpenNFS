namespace Test.Shared.Infrastructure
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Runs an action before each lock request it passes on.
    /// </summary>
    internal sealed class ObservingNfsLocking : INfsLocking
    {
        private readonly INfsLocking _Inner;
        private readonly Action _Observe;

        internal ObservingNfsLocking(INfsLocking inner, Action observe)
        {
            _Inner = inner;
            _Observe = observe;
        }

        /// <inheritdoc />
        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            _Observe();
            return _Inner.ProcessLockAsync(request);
        }
    }
}
