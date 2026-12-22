namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for MOUNT version 3 (RFC 1813 Appendix I, program 100005 version 3). Every procedure is
    /// REQUIRED. MNT lists the mountstat3 errors of RFC 1813 5.2.1; the other procedures have no MOUNT errors, only RPC
    /// errors, so they list GARBAGE_ARGS (RFC 5531 Section 9) where they take arguments and AUTH_TOOWEAK where the
    /// procedure requires AUTH_UNIX or better.
    /// </summary>
    internal static class MountV3ComplianceCatalog
    {
        /// <summary>
        /// Creates the entries, in procedure order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            return new List<ComplianceEntry>
            {
                Procedure("NULL", 0, "RFC 1813 5.2.0", null, new[] { "MountV3Suites.MountExportUnmountRoundTrip" }),
                Procedure(
                    "MNT",
                    1,
                    "RFC 1813 5.2.1",
                    new[] { "MNT3ERR_NOENT", "MNT3ERR_IO", "MNT3ERR_ACCES", "MNT3ERR_NOTDIR", "MNT3ERR_NAMETOOLONG", "GARBAGE_ARGS", "AUTH_TOOWEAK" },
                    new[]
                    {
                        "MountV3Suites.MountExportUnmountRoundTrip",
                        "MountV3Suites.ExportListsConfiguredRootsAndMissingMountReturnsNoEnt",
                        "MountV3Suites.MountAuthorizationFiltersVisibleExportsAndDeniesMounts",
                        "InteropSuites.LinuxKernelClientMountsOpenNfsServer",
                    }),
                Procedure("DUMP", 2, "RFC 1813 5.2.2", null, new[] { "MountV3Suites.MountExportUnmountRoundTrip" }),
                Procedure("UMNT", 3, "RFC 1813 5.2.3", new[] { "GARBAGE_ARGS", "AUTH_TOOWEAK" }, new[] { "MountV3Suites.MountExportUnmountRoundTrip" }),
                Procedure("UMNTALL", 4, "RFC 1813 5.2.4", new[] { "AUTH_TOOWEAK" }, new[] { "MountV3Suites.MountExportUnmountRoundTrip" }),
                Procedure(
                    "EXPORT",
                    5,
                    "RFC 1813 5.2.5",
                    null,
                    new[] { "MountV3Suites.ExportListsConfiguredRootsAndMissingMountReturnsNoEnt", "MountV3Suites.MountAuthorizationFiltersVisibleExportsAndDeniesMounts" }),
            };
        }

        private static ComplianceEntry Procedure(
            string name,
            uint number,
            string specification,
            IReadOnlyList<string>? errors,
            IReadOnlyList<string> existingCases)
        {
            return new ComplianceEntry(
                ComplianceProtocol.MountV3,
                ComplianceEntryKind.Procedure,
                name,
                number,
                ComplianceRequirement.Required,
                specification,
                errors,
                ComplianceImplementation.Implemented,
                ComplianceImplementation.Implemented,
                existingCases: existingCases);
        }
    }
}
