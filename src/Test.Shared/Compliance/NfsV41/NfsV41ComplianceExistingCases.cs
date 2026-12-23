namespace Test.Shared.Compliance
{
    using System.Collections.Generic;

    /// <summary>
    /// The existing NFSv4.1 wire cases (outside the compliance suites) that exercise each catalog entry.
    /// </summary>
    internal static class NfsV41ComplianceExistingCases
    {
        /// <summary>
        /// Gets the test ids of the existing cases for an entry.
        /// </summary>
        /// <param name="name">Entry name.</param>
        /// <returns>The test ids, or null when no existing case exercises the entry.</returns>
        internal static IReadOnlyList<string>? Get(string name)
        {
            switch (name)
            {
                case "COMPOUND":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerMinorVersionMismatch", "NfsV41ServerSuites.Nfs41ServerEmptyCompoundIsOk", "NfsV41ServerSuites.Nfs41ServerOperationOutsideSessionIsOpNotInSession", "NfsV41ServerSuites.Nfs41ServerSessionlessOperationMustBeOnlyOp" };
                case "ILLEGAL":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerIllegalOpcodeIsOpIllegal" };
                case "EXCHANGE_ID":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerExchangeIdFlags", "NfsV41ServerSuites.Nfs41ServerExchangeIdUndefinedFlagIsInval", "NfsV41ServerSuites.Nfs41ServerExchangeIdUpdateUnknownOwnerIsNoent", "NfsV41ServerSuites.Nfs41ServerExchangeIdNewVerifierReplacesClient", "NfsV41ServerSuites.Nfs41ServerUnconfirmedClientExpires" };
                case "CREATE_SESSION":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerCreateSessionStaleClientId", "NfsV41ServerSuites.Nfs41ServerCreateSessionReplayReturnsSameSession", "NfsV41ServerSuites.Nfs41ServerCreateSessionMisorderedSequence" };
                case "SEQUENCE":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerSequenceBadSession", "NfsV41ServerSuites.Nfs41ServerSequenceBadSlot", "NfsV41ServerSuites.Nfs41ServerSequenceMisordered", "NfsV41ServerSuites.Nfs41ServerSequenceReplayReturnsCachedBytes", "NfsV41ServerSuites.Nfs41ServerSequenceReplayUncached", "NfsV41ServerSuites.Nfs41ServerSequenceNotFirstIsSequencePos", "NfsV41ServerSuites.Nfs41ServerTooManyOperations", "NfsV41ServerSuites.Nfs41ServerSequenceStatusFlagsClear", "NfsV41ServerSuites.Nfs41ServerSequenceRenewsLease", "NfsV41ServerSuites.Nfs41ServerLeaseExpiryRemovesClient" };
                case "DESTROY_SESSION":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerDestroySessionMustBeLast", "NfsV41ServerSuites.Nfs41ServerDestroySessionThenBadSession" };
                case "DESTROY_CLIENTID":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerDestroyClientIdBusyThenStale" };
                case "BIND_CONN_TO_SESSION":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerBindConnectionToSession" };
                case "SECINFO_NO_NAME":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerSecinfoNoName" };
                case "SETCLIENTID":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported" };
                case "SETCLIENTID_CONFIRM":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported" };
                case "OPEN_CONFIRM":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported" };
                case "RENEW":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported" };
                case "RELEASE_LOCKOWNER":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported" };
                case "DELEGPURGE":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerOptionalOperationsNotSupported" };
                case "OPENATTR":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerOptionalOperationsNotSupported" };
                case "WANT_DELEGATION":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerOptionalOperationsNotSupported" };
                case "RECLAIM_COMPLETE":
                    return new string[] { "NfsV41ServerSuites.Nfs41ServerOpenBeforeReclaimCompleteIsGrace", "NfsV41ServerSuites.Nfs41ServerReclaimCompleteTwiceIsCompleteAlready", "NfsV41ServerSuites.Nfs41ServerReclaimAfterRestart" };
                case "OPEN":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateOpenWriteReadClose", "NfsV41ServerSuites.Nfs41StateOpenGuardedExisting", "NfsV41ServerSuites.Nfs41StateOpenExclusive41Verifier", "NfsV41ServerSuites.Nfs41StateOpenNoCreateMissing", "NfsV41ServerSuites.Nfs41StateOpenWrongType", "NfsV41ServerSuites.Nfs41StateOpenShareConflict", "NfsV41ServerSuites.Nfs41StateOpenNoDelegation", "NfsV41ServerSuites.Nfs41FileReadOnlyExport" };
                case "CLOSE":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateOpenWriteReadClose", "NfsV41ServerSuites.Nfs41StateCloseWithLocksHeld", "NfsV41ServerSuites.Nfs41StateCurrentStateId" };
                case "OPEN_DOWNGRADE":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateOpenDowngrade" };
                case "WRITE":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateOpenWriteReadClose", "NfsV41ServerSuites.Nfs41StateWriteWithReadOnlyOpen", "NfsV41ServerSuites.Nfs41StateAnonymousAndBypassStateIds", "NfsV41ServerSuites.Nfs41FileIoWrongType", "NfsV41ServerSuites.Nfs41StateStateIdSequenceRules" };
                case "READ":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateOpenWriteReadClose", "NfsV41ServerSuites.Nfs41StateAnonymousAndBypassStateIds", "NfsV41ServerSuites.Nfs41FileIoWrongType" };
                case "LOCK":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateLocks" };
                case "LOCKT":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateLocks" };
                case "LOCKU":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateLocks" };
                case "FREE_STATEID":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateFreeStateId" };
                case "TEST_STATEID":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateTestStateId" };
                case "DELEGRETURN":
                    return new string[] { "NfsV41ServerSuites.Nfs41StateDelegReturnIsBadStateId" };
                case "PUTFH":
                    return new string[] { "NfsV41ServerSuites.Nfs41FilePutFhBadHandle" };
                case "GETFH":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileNoFileHandle" };
                case "SAVEFH":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileSaveRestore" };
                case "RESTOREFH":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileSaveRestore", "NfsV41ServerSuites.Nfs41FileNoFileHandle" };
                case "LOOKUP":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileLookupErrors" };
                case "LOOKUPP":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileLookupParent" };
                case "CREATE":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileCreate" };
                case "REMOVE":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileRemove", "NfsV41ServerSuites.Nfs41SeamUnlinkedOpenFileReadableUntilClose" };
                case "RENAME":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileRename", "NfsV41ServerSuites.Nfs41SeamOpenStateSurvivesRenameOfFileAndParent" };
                case "LINK":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileLink" };
                case "READDIR":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileReadDirectory", "NfsV41ServerSuites.Nfs41SeamPagedReadDirectoryLargeDirectory", "NfsV41ServerSuites.Nfs41SeamReadDirectoryCookieRules" };
                case "GETATTR":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileGetAttrBitmap" };
                case "SETATTR":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileSetAttr" };
                case "ACCESS":
                    return new string[] { "NfsV41ServerSuites.Nfs41FileAccess" };
                default:
                    return null;
            }
        }
    }
}
