namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Decode hardening: deterministic, seeded fuzzing of every procedure argument above the RPC call header (NFSv3, MOUNT,
    /// NLM, NSM, portmapper, rpcbind, and the NFSv4.0, v4.1, and v4.2 COMPOUND), plus targeted cases for the replies the
    /// specifications mandate for malformed input. Iterations: <c>OPENNFS_FUZZ_ITERATIONS</c> (default 300); seed:
    /// <c>OPENNFS_FUZZ_SEED</c>.
    /// </summary>
    internal static class HardeningDecodeSuites
    {
        private const string SuiteId = "HardeningDecodeSuites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: malformed and hostile procedure arguments",
                cases: new List<TestCaseDescriptor>
                {
                    Case("FuzzNfsV3Arguments", "Fuzzed NFSv3 arguments for every procedure get GARBAGE_ARGS exactly when they are not valid XDR, and well-formed replies otherwise (RFC 1813, RFC 5531 Section 9)", HardeningDecodeProgramCases.FuzzNfsV3Async),
                    Case("FuzzMountV3Arguments", "Fuzzed MOUNT v3 arguments get GARBAGE_ARGS exactly when they are not valid XDR (RFC 1813 Appendix I)", HardeningDecodeProgramCases.FuzzMountV3Async),
                    Case("FuzzNlmV4Arguments", "Fuzzed NLM v4 arguments get GARBAGE_ARGS exactly when they are not valid XDR", HardeningDecodeProgramCases.FuzzNlmV4Async),
                    Case("FuzzNsmArguments", "Fuzzed NSM arguments get GARBAGE_ARGS exactly when they are not valid XDR", HardeningDecodeProgramCases.FuzzNsmAsync),
                    Case("FuzzPortmapV2Arguments", "Fuzzed portmapper v2 arguments get GARBAGE_ARGS exactly when they are not valid XDR (RFC 1833 Section 3)", HardeningDecodeProgramCases.FuzzPortmapV2Async),
                    Case("FuzzRpcbindV3V4Arguments", "Fuzzed rpcbind v3 and v4 arguments get GARBAGE_ARGS exactly when they are not valid XDR (RFC 1833 Section 2)", HardeningDecodeProgramCases.FuzzRpcbindAsync),
                    Case("FuzzNfsV40Compound", "Fuzzed NFSv4.0 COMPOUNDs: NFS4ERR_BADXDR at the first undecodable operation after the earlier results, OP_ILLEGAL for unknown operations (RFC 7530 Section 15.2.4)", HardeningDecodeCompoundCases.FuzzV40Async),
                    Case("FuzzNfsV41Compound", "Fuzzed NFSv4.1 COMPOUNDs on a live session: NFS4ERR_BADXDR at the first undecodable operation after the earlier results (RFC 8881 Sections 15.1.1.1 and 16.2.3)", HardeningDecodeCompoundCases.FuzzV41Async),
                    Case("FuzzNfsV42Compound", "Fuzzed NFSv4.2 COMPOUNDs on a live session: NFS4ERR_BADXDR at the first undecodable operation after the earlier results (RFC 7862 Section 15)", HardeningDecodeCompoundCases.FuzzV42Async),
                    Case("FuzzNfsV3ArgumentsOnLocalFileSystem", "Fuzzed NFSv3 arguments against a LocalNfsFileSystem export in a scratch directory: host file-system errors never escape as SYSTEM_ERR", HardeningDecodeProgramCases.FuzzNfsV3OnLocalFileSystemAsync),
                    Case("FuzzNfsV40CompoundOnLocalFileSystem", "Fuzzed NFSv4.0 COMPOUNDs against a LocalNfsFileSystem export in a scratch directory", HardeningDecodeCompoundCases.FuzzV40OnLocalFileSystemAsync),
                    Case("FuzzNfsV41CompoundOnLocalFileSystem", "Fuzzed NFSv4.1 COMPOUNDs on a live session against a LocalNfsFileSystem export in a scratch directory", HardeningDecodeCompoundCases.FuzzV41OnLocalFileSystemAsync),
                    Case("V3OversizedFileHandleIsGarbageArgs", "An NFSv3 handle longer than NFS3_FHSIZE (64) is GARBAGE_ARGS; a bogus handle within it is NFS3ERR_BADHANDLE or NFS3ERR_STALE (RFC 1813 Section 2.6)", HardeningDecodeProgramCases.V3OversizedFileHandleIsGarbageArgsAsync),
                    Case("V3MalformedArgumentsAreGarbageArgs", "NFSv3 arguments with an undeclared enum value, a bad boolean, a hostile length, truncation, or trailing bytes are GARBAGE_ARGS (RFC 4506 Sections 4.3 and 4.15, RFC 5531 Section 9)", HardeningDecodeProgramCases.V3MalformedArgumentsAreGarbageArgsAsync),
                    Case("V4BadXdrKeepsEarlierResults", "An NFSv4.x operation that cannot be decoded gets NFS4ERR_BADXDR after the results of the operations before it (RFC 7530 Section 15.2.4, RFC 8881 Section 15.1.1.1)", HardeningDecodeCompoundCases.BadXdrKeepsEarlierResultsAsync),
                    Case("V4UnknownOperationIsOpIllegal", "An NFSv4.x operation number outside the minor version gets OP_ILLEGAL with NFS4ERR_OP_ILLEGAL (RFC 7530 Section 15.2.4, RFC 8881 Section 15.1.3.4)", HardeningDecodeCompoundCases.UnknownOperationIsOpIllegalAsync),
                    Case("V4HugeOperationCount", "numops 0xFFFFFFFF allocates nothing up front: v4.0 runs what is present then NFS4ERR_BADXDR, v4.1 and v4.2 SEQUENCE answer NFS4ERR_TOO_MANY_OPS; v4.0 past 1024 operations is NFS4ERR_RESOURCE (RFC 8881 Section 18.46.3)", HardeningDecodeCompoundCases.HugeOperationCountAsync),
                    Case("V4OversizedFileHandleIsBadHandle", "PUTFH of a handle longer than NFS4_FHSIZE (128) is NFS4ERR_BADHANDLE; its length word without data is NFS4ERR_BADXDR (RFC 7530 Section 13.1.2.1, RFC 8881 Section 15.1.2.1)", HardeningDecodeCompoundCases.OversizedFileHandleIsBadHandleAsync),
                    Case("V4NonUtf8ComponentIsRejected", "LOOKUP, REMOVE, CREATE, and RENAME of a component name that is not UTF-8 are NFS4ERR_INVAL or NFS4ERR_BADCHAR (RFC 7530 Section 12.7, RFC 8881 Section 14.5)", HardeningDecodeCompoundCases.NonUtf8ComponentIsRejectedAsync),
                    Case("V4UndeclaredEnumValueIsBadXdr", "NFSv4.x arguments with an undeclared enum value are NFS4ERR_BADXDR (RFC 7530 Section 13.1.1.1, RFC 8881 Section 15.1.1.1)", HardeningDecodeCompoundCases.UndeclaredEnumValueIsBadXdrAsync),
                    Case("HugeReadCountDoesNotSizeAllocation", "A READ count of 0xFFFFFFFF on a 100-byte file allocates nothing near that size on NFSv3, NFSv4.0, or in LocalNfsFileSystem (RFC 1813 Section 3.3.6, RFC 7530 Section 16.23.4)", HardeningDecodeAllocationCases.HugeReadCountDoesNotSizeAllocationAsync),
                    Case("GssCredentialFramingIsBadCred", "RPCSEC_GSS credentials that are truncated, have trailing bytes, an unknown version, gss_proc, or service, or a hostile handle length are AUTH_BADCRED; unknown handles are RPCSEC_GSS_CTXPROBLEM (RFC 2203 Section 5.3.3.3)", HardeningDecodeGssCases.CredentialFramingIsBadCredAsync),
                    Case("GssIntegrityAndPrivacyBodies", "RPCSEC_GSS integrity and privacy bodies dispatch their arguments without the sequence number; bodies that do not decode, verify, or unwrap, or carry another sequence number, are GARBAGE_ARGS (RFC 2203 Sections 5.3.2 and 5.3.3.4)", HardeningDecodeGssCases.IntegrityAndPrivacyBodiesAsync),
                    Case("GssInitArgumentsAreValidated", "RPCSEC_GSS_INIT arguments that are not one rpc_gss_init_arg token are GARBAGE_ARGS (RFC 2203 Section 5.2.2, RFC 5531 Section 9)", HardeningDecodeGssCases.InitArgumentsAreValidatedAsync),
                    Case("FuzzGssCredentials", "Fuzzed RPCSEC_GSS credentials and bodies, against the call processor and the NFSv3 dispatcher, get only the replies RFC 2203 Section 5.3.3 allows and never SYSTEM_ERR", HardeningDecodeGssCases.FuzzCredentialsAsync),
                    Case("HostileArgumentsOverTcp", "Over a real TCP connection (single NFS port 46610), hostile NFSv3 and NFSv4.0 arguments get GARBAGE_ARGS, NFS4ERR_BADXDR, and OP_ILLEGAL, and the connection keeps answering", HardeningDecodeTcpCases.HostileArgumentsOverTcpAsync),
                    Case("MalformedIntrinsicHandlesNameNothing", "A client-written intrinsic handle with an empty source path, a relative export path, or half a stable identity is NFS3ERR_STALE / NFS4ERR_STALE or BADHANDLE, never an exception (RFC 1813 Section 2.6, RFC 8881 Section 15.1.2.1)", HardeningDecodeHandleCases.MalformedIntrinsicHandlesNameNothingAsync),
                    Case("NamesTheHostCannotHoldAreBadName", "NFSv4.0 CREATE, REMOVE, OPEN, and LOOKUP of a name with a NUL or only whitespace on a local export are NFS4ERR_BADNAME (or INVAL / NOENT), never SYSTEM_ERR (RFC 7530 Section 12.7)", HardeningDecodeHostErrorCases.NamesTheHostCannotHoldAreBadNameAsync),
                    Case("ReadDirAttributesItCannotEncodeAreAStatus", "NFSv4.0 READDIR asking for attributes an entry cannot encode is NFS4ERR_ATTRNOTSUPP, NFS4ERR_INVAL (write-only attributes) or success, never SYSTEM_ERR (RFC 7530 Sections 5.5, 16.24.4)", HardeningDecodeHostErrorCases.ReadDirAttributesItCannotEncodeAreAStatusAsync),
                    new TestCaseDescriptor(
                        suiteId: SuiteId,
                        caseId: "HostPermissionErrorsAreAcces",
                        displayName: "NFSv3 READ of an unreadable file and RMDIR / READDIRPLUS of an unlistable directory on a local export are NFS3ERR_ACCES, never SYSTEM_ERR (RFC 1813 Section 3.3.6, 3.3.13, 3.3.17)",
                        tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                        skipReason: HardeningDecodeHostErrorCases.PermissionSkipReason,
                        executeAsync: HardeningDecodeHostErrorCases.HostPermissionErrorsAreAccesAsync),
                    Case("V4TrailingBytesAndBadHeaderAreGarbageArgs", "Bytes after the last declared operation, and a COMPOUND header that cannot be decoded, are GARBAGE_ARGS (RFC 5531 Section 9)", HardeningDecodeCompoundCases.TrailingBytesAndBadHeaderAreGarbageArgsAsync),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: execute);
        }
    }
}
