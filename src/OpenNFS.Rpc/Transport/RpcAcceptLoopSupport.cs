namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Shared behavior of the TCP listeners' accept loops.
    /// </summary>
    internal static class RpcAcceptLoopSupport
    {
        private static readonly TimeSpan _FailureDelay = TimeSpan.FromMilliseconds(100);

        /// <summary>
        /// Waits briefly after a failed accept (for example EMFILE or ENFILE when the process is out of descriptors, or a
        /// connection reset before the accept completed) so the loop keeps listening instead of ending, without spinning.
        /// Returns false when the loop is being cancelled.
        /// </summary>
        internal static async Task<bool> DelayAfterAcceptFailureAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(_FailureDelay, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }
}
