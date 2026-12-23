namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The machine-readable compliance inventory: every procedure, operation, callback and protocol rule of every
    /// protocol version OpenNFS serves, with its requirement level, its spec-listed errors and how the server and
    /// client handle it. docs/compliance-matrix.md is rendered from it (<see cref="ComplianceMatrixRenderer"/>).
    /// </summary>
    internal static class ComplianceCatalog
    {
        private static readonly Lazy<IReadOnlyList<ComplianceEntry>> _All = new Lazy<IReadOnlyList<ComplianceEntry>>(Build);

        /// <summary>Gets every entry, grouped by protocol in <see cref="ComplianceProtocols.All"/> order.</summary>
        internal static IReadOnlyList<ComplianceEntry> All => _All.Value;

        /// <summary>
        /// Gets the entries of one protocol.
        /// </summary>
        /// <param name="protocol">Protocol.</param>
        /// <returns>The entries, in specification order.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The value is not defined.</exception>
        internal static IReadOnlyList<ComplianceEntry> GetEntries(ComplianceProtocol protocol)
        {
            switch (protocol)
            {
                case ComplianceProtocol.OncRpc: return OncRpcComplianceCatalog.Create();
                case ComplianceProtocol.RpcSecGss: return RpcSecGssComplianceCatalog.Create();
                case ComplianceProtocol.PortmapV2: return PortmapV2ComplianceCatalog.Create();
                case ComplianceProtocol.RpcBindV3: return RpcBindV3ComplianceCatalog.Create();
                case ComplianceProtocol.RpcBindV4: return RpcBindV4ComplianceCatalog.Create();
                case ComplianceProtocol.RpcTls: return RpcTlsComplianceCatalog.Create();
                case ComplianceProtocol.MountV3: return MountV3ComplianceCatalog.Create();
                case ComplianceProtocol.NfsV3: return NfsV3ComplianceCatalog.Create();
                case ComplianceProtocol.NlmV4: return NlmV4ComplianceCatalog.Create();
                case ComplianceProtocol.NsmV1: return NsmV1ComplianceCatalog.Create();
                case ComplianceProtocol.NfsV40: return NfsV40ComplianceCatalog.Create();
                case ComplianceProtocol.NfsV41: return NfsV41ComplianceCatalog.Create();
                case ComplianceProtocol.NfsV42: return NfsV42ComplianceCatalog.Create();
                default: throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Unknown compliance protocol.");
            }
        }

        /// <summary>
        /// Finds an entry by id (<c>prefix:name</c>).
        /// </summary>
        /// <param name="id">Entry id.</param>
        /// <returns>The entry, or null when no entry has the id.</returns>
        internal static ComplianceEntry? Find(string id)
        {
            ArgumentNullException.ThrowIfNull(id);
            IReadOnlyList<ComplianceEntry> all = All;
            for (int index = 0; index < all.Count; index++)
            {
                if (string.Equals(all[index].Id, id, StringComparison.Ordinal))
                {
                    return all[index];
                }
            }

            return null;
        }

        private static IReadOnlyList<ComplianceEntry> Build()
        {
            List<ComplianceEntry> entries = new List<ComplianceEntry>();
            for (int index = 0; index < ComplianceProtocols.All.Count; index++)
            {
                entries.AddRange(GetEntries(ComplianceProtocols.All[index]));
            }

            return entries;
        }
    }
}
