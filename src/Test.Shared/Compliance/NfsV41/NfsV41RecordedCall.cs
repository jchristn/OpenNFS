namespace Test.Shared.Compliance
{
    using System;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// One NFSv4 call seen by <see cref="NfsV41RecordingProxy"/>: the connection it arrived on, the procedure and, for
    /// COMPOUND, the decoded arguments. Immutable.
    /// </summary>
    internal sealed class NfsV41RecordedCall
    {
        /// <summary>Initializes a new instance of the <see cref="NfsV41RecordedCall"/> class.</summary>
        /// <param name="connection">Connection index, 0 for the first.</param>
        /// <param name="procedure">RPC procedure.</param>
        /// <param name="arguments">COMPOUND arguments, or null.</param>
        internal NfsV41RecordedCall(int connection, uint procedure, COMPOUND4args? arguments)
        {
            Connection = connection;
            Procedure = procedure;
            Arguments = arguments;
        }

        /// <summary>Gets the connection index.</summary>
        internal int Connection { get; }

        /// <summary>Gets the RPC procedure.</summary>
        internal uint Procedure { get; }

        /// <summary>Gets the COMPOUND arguments, or null for other procedures.</summary>
        internal COMPOUND4args? Arguments { get; }

        /// <summary>Gets the operations of the COMPOUND.</summary>
        internal nfs_argop4[] Operations => Arguments?.argarray ?? Array.Empty<nfs_argop4>();

        /// <summary>Gets whether the COMPOUND carries the given operation.</summary>
        /// <param name="operation">Operation.</param>
        /// <returns>True when present.</returns>
        internal bool Has(nfs_opnum4 operation)
        {
            return Array.Exists(Operations, op => op.argop == operation);
        }
    }
}
