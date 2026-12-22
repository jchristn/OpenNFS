namespace OpenNFS.Server.Internal.State
{
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Open and lock state kept in this process under path-based file keys (NFSv4.0, NFSv4.1, and byte-range locks).
    /// The removed-file coordinator asks it whether a file is still held and moves it when the server renames the object
    /// or keeps a removed file at a retained path.
    /// </summary>
    internal interface INfsFileStateParticipant
    {
        /// <summary>
        /// Returns true when an open (or, for lock tracking, a byte-range lock) refers to the file at
        /// <paramref name="sourcePath"/> in any export.
        /// </summary>
        bool HoldsStateForSourcePath(string sourcePath);

        /// <summary>
        /// Moves the state of <paramref name="fromSourcePath"/>, and of every path below it, to
        /// <paramref name="toSourcePath"/>.
        /// </summary>
        Task MoveSourcePathStateAsync(string fromSourcePath, string toSourcePath, CancellationToken cancellationToken);
    }
}
