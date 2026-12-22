namespace OpenNFS.Server.Abstractions
{
    /// <summary>
    /// Supplies the write verifier the server returns from WRITE and COMMIT in NFSv3 (RFC 1813 Section 3.3.7 and
    /// Section 3.3.21), NFSv4.0 (RFC 7530 Section 16.36 and Section 16.3), and NFSv4.1 and later (RFC 8881 Section 18.32
    /// and Section 18.3).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A client keeps the data it wrote UNSTABLE until a COMMIT returns the same verifier that the WRITE returned; a changed
    /// verifier tells it to send the data again. The verifier must therefore change whenever data that the server
    /// acknowledged as UNSTABLE may have been lost (RFC 8881 Section 18.32.3; RFC 1813 Section 3.3.7 describes it as
    /// changing with each server restart), and must stay the same as long as no such data can have been lost.
    /// </para>
    /// <para>
    /// A host that keeps uncommitted data outside the process (for example a shared cache that survives a node restart)
    /// can return a value tied to that store's lifetime. A host whose nodes share a backend may return a cluster-wide value,
    /// but must change it when any node may have lost acknowledged but uncommitted data that clients could reach through
    /// another node.
    /// </para>
    /// <para>
    /// The same value is used for NFSv3, NFSv4.0, and NFSv4.1 and later. Implementations are called on every WRITE and
    /// COMMIT and must be thread safe and inexpensive.
    /// </para>
    /// </remarks>
    public interface INfsWriteVerifierProvider
    {
        /// <summary>
        /// Gets the current write verifier.
        /// </summary>
        /// <returns>
        /// Exactly <c>8</c> bytes (<c>NFS3_WRITEVERFSIZE</c> and <c>NFS4_VERIFIER_SIZE</c>). The server copies the value.
        /// A value of any other length fails the WRITE or COMMIT with an <see cref="System.InvalidOperationException"/>.
        /// </returns>
        byte[] GetWriteVerifier();
    }
}
