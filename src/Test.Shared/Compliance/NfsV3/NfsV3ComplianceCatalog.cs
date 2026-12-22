namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// Compliance catalog entries for NFS version 3 (RFC 1813): the 22 procedures of program 100003 version 3 with the
    /// errors each procedure's ERRORS section lists, plus GARBAGE_ARGS (RFC 5531 Section 9) for every procedure that
    /// takes arguments. Every procedure is REQUIRED; RFC 1813 has no requirement levels.
    /// </summary>
    internal static class NfsV3ComplianceCatalog
    {
        /// <summary>
        /// Creates the entries, in procedure order.
        /// </summary>
        /// <returns>The entries.</returns>
        internal static IReadOnlyList<ComplianceEntry> Create()
        {
            return new List<ComplianceEntry>
            {
                Procedure("NULL", 0, "RFC 1813 3.3.0", null, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherProvidesStandardsCompliantNullAndRejectionPaths" }, null),
                Procedure("GETATTR", 1, "RFC 1813 3.3.1", new[] { "NFS3ERR_IO", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface", "NfsV3FoundationSuites.MetadataHandlersMapStaleHandlesUnsupportedKindsAndGarbageArgs" }, null),
                Procedure("SETATTR", 2, "RFC 1813 3.3.2", new[] { "NFS3ERR_PERM", "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_INVAL", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_DQUOT", "NFS3ERR_NOT_SYNC", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.SetAttrUsesStandardsCompliantNotSuppPath" }, null),
                Procedure("LOOKUP", 3, "RFC 1813 3.3.3", new[] { "NFS3ERR_IO", "NFS3ERR_NOENT", "NFS3ERR_ACCES", "NFS3ERR_NOTDIR", "NFS3ERR_NAMETOOLONG", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesLookupAndReadProceduresFromServerSurface", "NfsV3FoundationSuites.LookupAndReadHandlersMapNotDirNoEntAndIsDirStatuses" }, null),
                Procedure("ACCESS", 4, "RFC 1813 3.3.4", new[] { "NFS3ERR_IO", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface" }, null),
                Procedure("READLINK", 5, "RFC 1813 3.3.5", new[] { "NFS3ERR_IO", "NFS3ERR_INVAL", "NFS3ERR_ACCES", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesReadLinkAndSymLinkProceduresFromServerSurface", "NfsV3FoundationSuites.ReadLinkAndSymLinkHandlersMapInvalExistAndNotDirStatuses" }, null),
                Procedure("READ", 6, "RFC 1813 3.3.6", new[] { "NFS3ERR_IO", "NFS3ERR_NXIO", "NFS3ERR_ACCES", "NFS3ERR_INVAL", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesLookupAndReadProceduresFromServerSurface", "NfsV3FoundationSuites.LookupAndReadHandlersMapNotDirNoEntAndIsDirStatuses", "InteropSuites.LinuxKernelClientMountsOpenNfsServer" }, null),
                Procedure("WRITE", 7, "RFC 1813 3.3.7", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_FBIG", "NFS3ERR_DQUOT", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_INVAL", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesWriteAndCommitProceduresFromServerSurface", "NfsV3FoundationSuites.WriteAndCommitHandlersMapInvalidDirectoryAndStaleStatuses", "ReplaySuites.V3DuplicateWriteIsIdempotentPositive" }, null),
                Procedure("CREATE", 8, "RFC 1813 3.3.8", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_EXIST", "NFS3ERR_NOTDIR", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_NAMETOOLONG", "NFS3ERR_DQUOT", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface", "NfsV3FoundationSuites.CreateRemoveAndRmDirHandlersMapExistNotDirIsDirAndNotEmptyStatuses" }, null),
                Procedure("MKDIR", 9, "RFC 1813 3.3.9", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_EXIST", "NFS3ERR_NOTDIR", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_NAMETOOLONG", "NFS3ERR_DQUOT", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface" }, null),
                Procedure("SYMLINK", 10, "RFC 1813 3.3.10", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_EXIST", "NFS3ERR_NOTDIR", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_NAMETOOLONG", "NFS3ERR_DQUOT", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesReadLinkAndSymLinkProceduresFromServerSurface", "NfsV3FoundationSuites.ReadLinkAndSymLinkHandlersMapInvalExistAndNotDirStatuses" }, null),
                Procedure("MKNOD", 11, "RFC 1813 3.3.11", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_EXIST", "NFS3ERR_NOTDIR", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_NAMETOOLONG", "NFS3ERR_DQUOT", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "NFS3ERR_BADTYPE", "GARBAGE_ARGS" }, ComplianceImplementation.NotApplicable, new[] { "NfsV3FoundationSuites.LinkAndMknodHandlersMapExistIsDirNotDirXdevBadTypeAndNotSuppStatuses" }, "MKNOD of NF3REG, NF3DIR and NF3LNK is NFS3ERR_BADTYPE; character and block devices, sockets and FIFOs are NFS3ERR_NOTSUPP because the host file system interface cannot create special files (RFC 1813 3.3.11 lists both errors). No typed client API; reachable through OpenNfsClient.ExecuteV3ProcedureAsync."),
                Procedure("REMOVE", 12, "RFC 1813 3.3.12", new[] { "NFS3ERR_NOENT", "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_NOTDIR", "NFS3ERR_NAMETOOLONG", "NFS3ERR_ROFS", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface", "NfsV3FoundationSuites.CreateRemoveAndRmDirHandlersMapExistNotDirIsDirAndNotEmptyStatuses" }, null),
                Procedure("RMDIR", 13, "RFC 1813 3.3.13", new[] { "NFS3ERR_NOENT", "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_INVAL", "NFS3ERR_EXIST", "NFS3ERR_NOTDIR", "NFS3ERR_NAMETOOLONG", "NFS3ERR_ROFS", "NFS3ERR_NOTEMPTY", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface", "NfsV3FoundationSuites.CreateRemoveAndRmDirHandlersMapExistNotDirIsDirAndNotEmptyStatuses" }, null),
                Procedure("RENAME", 14, "RFC 1813 3.3.14", new[] { "NFS3ERR_NOENT", "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_EXIST", "NFS3ERR_XDEV", "NFS3ERR_NOTDIR", "NFS3ERR_ISDIR", "NFS3ERR_INVAL", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_MLINK", "NFS3ERR_NAMETOOLONG", "NFS3ERR_NOTEMPTY", "NFS3ERR_DQUOT", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesRenameProcedureFromServerSurface", "NfsV3FoundationSuites.RenameHandlerMapsXdevNoEntIsDirNotDirAndNotEmptyStatuses" }, null),
                Procedure("LINK", 15, "RFC 1813 3.3.15", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_EXIST", "NFS3ERR_XDEV", "NFS3ERR_NOTDIR", "NFS3ERR_INVAL", "NFS3ERR_NOSPC", "NFS3ERR_ROFS", "NFS3ERR_MLINK", "NFS3ERR_NAMETOOLONG", "NFS3ERR_DQUOT", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesLinkProcedureFromServerSurface", "NfsV3FoundationSuites.LinkAndMknodHandlersMapExistIsDirNotDirXdevBadTypeAndNotSuppStatuses" }, null),
                Procedure("READDIR", 16, "RFC 1813 3.3.16", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_NOTDIR", "NFS3ERR_BAD_COOKIE", "NFS3ERR_TOOSMALL", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesReadDirAndReadDirPlusProceduresFromServerSurface", "NfsV3FoundationSuites.ReadDirHandlersMapBadCookieTooSmallAndNotDirStatuses", "NfsSeamSuites.PagedReadDirectoryV3LargeDirectory" }, null),
                Procedure("READDIRPLUS", 17, "RFC 1813 3.3.17", new[] { "NFS3ERR_IO", "NFS3ERR_ACCES", "NFS3ERR_NOTDIR", "NFS3ERR_BAD_COOKIE", "NFS3ERR_TOOSMALL", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_NOTSUPP", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesReadDirAndReadDirPlusProceduresFromServerSurface", "NfsV3FoundationSuites.ReadDirHandlersMapBadCookieTooSmallAndNotDirStatuses" }, null),
                Procedure("FSSTAT", 18, "RFC 1813 3.3.18", new[] { "NFS3ERR_IO", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface" }, null),
                Procedure("FSINFO", 19, "RFC 1813 3.3.19", new[] { "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface" }, null),
                Procedure("PATHCONF", 20, "RFC 1813 3.3.20", new[] { "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface" }, null),
                Procedure("COMMIT", 21, "RFC 1813 3.3.21", new[] { "NFS3ERR_IO", "NFS3ERR_STALE", "NFS3ERR_BADHANDLE", "NFS3ERR_SERVERFAULT", "GARBAGE_ARGS" }, ComplianceImplementation.Implemented, new[] { "NfsV3FoundationSuites.DispatcherServesWriteAndCommitProceduresFromServerSurface" }, null)
            };
        }

        private static ComplianceEntry Procedure(
            string name,
            uint number,
            string specification,
            IReadOnlyList<string>? errors,
            ComplianceImplementation client,
            IReadOnlyList<string> existingCases,
            string? notes)
        {
            return new ComplianceEntry(
                ComplianceProtocol.NfsV3,
                ComplianceEntryKind.Procedure,
                name,
                number,
                ComplianceRequirement.Required,
                specification,
                errors,
                ComplianceImplementation.Implemented,
                client,
                declinedError: null,
                existingCases: existingCases,
                notes: notes);
        }
    }
}
