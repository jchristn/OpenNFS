namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// One operation sent after SEQUENCE (and the filehandle operations it needs) with the statuses the specification
    /// allows for that request. Used for the operations the NFSv4.2 listener is missing or declines.
    /// </summary>
    internal sealed class Nfs42ComplianceProbe
    {
        /// <summary>Initializes a probe.</summary>
        /// <param name="name">Catalog entry name, for example <c>OPEN</c>.</param>
        /// <param name="operation">The operation under test; its result is the last one.</param>
        /// <param name="specification">The section that defines the expected status.</param>
        /// <param name="build">Builds the encoded operations to send after SEQUENCE, the operation under test last.</param>
        /// <param name="expected">Statuses the specification allows for the request.</param>
        internal Nfs42ComplianceProbe(string name, nfs_opnum4 operation, string specification, Func<Nfs42ComplianceProbeContext, IReadOnlyList<byte[]>> build, params nfsstat4[] expected)
        {
            Name = name;
            Operation = operation;
            Specification = specification;
            Build = build;
            Expected = expected;
        }

        /// <summary>Gets the operation under test.</summary>
        internal nfs_opnum4 Operation { get; }

        /// <summary>Gets the name used in catalog entries .</summary>
        internal string Name { get; }

        /// <summary>Gets the section that defines the expected status.</summary>
        internal string Specification { get; }

        /// <summary>Gets the builder of the operations sent after SEQUENCE.</summary>
        internal Func<Nfs42ComplianceProbeContext, IReadOnlyList<byte[]>> Build { get; }

        /// <summary>Gets the allowed statuses.</summary>
        internal IReadOnlyList<nfsstat4> Expected { get; }
    }
}
