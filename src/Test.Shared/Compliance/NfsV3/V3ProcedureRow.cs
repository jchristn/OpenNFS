namespace Test.Shared.Compliance
{
    using System;

    /// <summary>
    /// One NFSv3 procedure in <see cref="V3ProcedureTable"/>: its catalog name, number and argument builder.
    /// </summary>
    internal sealed class V3ProcedureRow
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="V3ProcedureRow"/> class.
        /// </summary>
        /// <param name="name">Catalog entry name.</param>
        /// <param name="procedure">Procedure number.</param>
        /// <param name="build">Builds the arguments from a file handle and a directory handle.</param>
        internal V3ProcedureRow(string name, uint procedure, Func<byte[], byte[], byte[]> build)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Procedure = procedure;
            Build = build ?? throw new ArgumentNullException(nameof(build));
        }

        /// <summary>Gets the catalog entry name.</summary>
        internal string Name { get; }

        /// <summary>Gets the procedure number.</summary>
        internal uint Procedure { get; }

        /// <summary>Gets the argument builder.</summary>
        internal Func<byte[], byte[], byte[]> Build { get; }
    }
}
