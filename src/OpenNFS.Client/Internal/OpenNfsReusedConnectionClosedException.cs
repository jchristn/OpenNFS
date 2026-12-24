namespace OpenNFS.Client.Internal
{
    using System;
    using System.IO;

    /// <summary>
    /// A connection taken from the pool was closed or reset by the server before any reply to the call arrived. A server
    /// closes a connection on its own schedule (an idle timeout, or one call per connection), and a call sent just after its
    /// last reply crosses that close: the server never read it, or reset the connection with it unread. The transport
    /// pipeline sends an idempotent call once more, with the same xid, on a new connection.
    /// </summary>
    internal sealed class OpenNfsReusedConnectionClosedException : IOException
    {
        internal OpenNfsReusedConnectionClosedException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
