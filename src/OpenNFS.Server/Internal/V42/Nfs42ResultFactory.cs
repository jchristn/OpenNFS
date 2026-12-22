namespace OpenNFS.Server.Internal.V42
{
    using System;
    using OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// Builds status-only NFSv4.2 operation results. RFC 8881 Section 15.2 and Section 16.2.3: the result of every
    /// operation carries that operation's number, so an operation the server answers with an error (for example
    /// NFS4ERR_NOTSUPP or NFS4ERR_OP_NOT_IN_SESSION) gets its own result arm; only an undefined operation number gets
    /// the OP_ILLEGAL arm.
    /// </summary>
    internal static class Nfs42ResultFactory
    {
        /// <summary>
        /// Creates the result of <paramref name="operation"/> holding only <paramref name="status"/>.
        /// </summary>
        /// <param name="operation">Operation number; an undefined value gets the OP_ILLEGAL arm.</param>
        /// <param name="status">Error status.</param>
        /// <returns>The result.</returns>
        internal static nfs_resop4 CreateStatus(nfs_opnum4 operation, nfsstat4 status)
        {
            switch (operation)
            {
                case nfs_opnum4.OP_ACCESS:
                    return new nfs_resop4 { resop = operation, opaccess = new ACCESS4res { status = status } };
                case nfs_opnum4.OP_CLOSE:
                    return new nfs_resop4 { resop = operation, opclose = new CLOSE4res { status = status } };
                case nfs_opnum4.OP_COMMIT:
                    return new nfs_resop4 { resop = operation, opcommit = new COMMIT4res { status = status } };
                case nfs_opnum4.OP_CREATE:
                    return new nfs_resop4 { resop = operation, opcreate = new CREATE4res { status = status } };
                case nfs_opnum4.OP_DELEGPURGE:
                    return new nfs_resop4 { resop = operation, opdelegpurge = new DELEGPURGE4res { status = status } };
                case nfs_opnum4.OP_DELEGRETURN:
                    return new nfs_resop4 { resop = operation, opdelegreturn = new DELEGRETURN4res { status = status } };
                case nfs_opnum4.OP_GETATTR:
                    return new nfs_resop4 { resop = operation, opgetattr = new GETATTR4res { status = status } };
                case nfs_opnum4.OP_GETFH:
                    return new nfs_resop4 { resop = operation, opgetfh = new GETFH4res { status = status } };
                case nfs_opnum4.OP_LINK:
                    return new nfs_resop4 { resop = operation, oplink = new LINK4res { status = status } };
                case nfs_opnum4.OP_LOCK:
                    return new nfs_resop4 { resop = operation, oplock = new LOCK4res { status = status } };
                case nfs_opnum4.OP_LOCKT:
                    return new nfs_resop4 { resop = operation, oplockt = new LOCKT4res { status = status } };
                case nfs_opnum4.OP_LOCKU:
                    return new nfs_resop4 { resop = operation, oplocku = new LOCKU4res { status = status } };
                case nfs_opnum4.OP_LOOKUP:
                    return new nfs_resop4 { resop = operation, oplookup = new LOOKUP4res { status = status } };
                case nfs_opnum4.OP_LOOKUPP:
                    return new nfs_resop4 { resop = operation, oplookupp = new LOOKUPP4res { status = status } };
                case nfs_opnum4.OP_NVERIFY:
                    return new nfs_resop4 { resop = operation, opnverify = new NVERIFY4res { status = status } };
                case nfs_opnum4.OP_OPEN:
                    return new nfs_resop4 { resop = operation, opopen = new OPEN4res { status = status } };
                case nfs_opnum4.OP_OPENATTR:
                    return new nfs_resop4 { resop = operation, opopenattr = new OPENATTR4res { status = status } };
                case nfs_opnum4.OP_OPEN_CONFIRM:
                    return new nfs_resop4 { resop = operation, opopen_confirm = new OPEN_CONFIRM4res { status = status } };
                case nfs_opnum4.OP_OPEN_DOWNGRADE:
                    return new nfs_resop4 { resop = operation, opopen_downgrade = new OPEN_DOWNGRADE4res { status = status } };
                case nfs_opnum4.OP_PUTFH:
                    return new nfs_resop4 { resop = operation, opputfh = new PUTFH4res { status = status } };
                case nfs_opnum4.OP_PUTPUBFH:
                    return new nfs_resop4 { resop = operation, opputpubfh = new PUTPUBFH4res { status = status } };
                case nfs_opnum4.OP_PUTROOTFH:
                    return new nfs_resop4 { resop = operation, opputrootfh = new PUTROOTFH4res { status = status } };
                case nfs_opnum4.OP_READ:
                    return new nfs_resop4 { resop = operation, opread = new READ4res { status = status } };
                case nfs_opnum4.OP_READDIR:
                    return new nfs_resop4 { resop = operation, opreaddir = new READDIR4res { status = status } };
                case nfs_opnum4.OP_READLINK:
                    return new nfs_resop4 { resop = operation, opreadlink = new READLINK4res { status = status } };
                case nfs_opnum4.OP_REMOVE:
                    return new nfs_resop4 { resop = operation, opremove = new REMOVE4res { status = status } };
                case nfs_opnum4.OP_RENAME:
                    return new nfs_resop4 { resop = operation, oprename = new RENAME4res { status = status } };
                case nfs_opnum4.OP_RENEW:
                    return new nfs_resop4 { resop = operation, oprenew = new RENEW4res { status = status } };
                case nfs_opnum4.OP_RESTOREFH:
                    return new nfs_resop4 { resop = operation, oprestorefh = new RESTOREFH4res { status = status } };
                case nfs_opnum4.OP_SAVEFH:
                    return new nfs_resop4 { resop = operation, opsavefh = new SAVEFH4res { status = status } };
                case nfs_opnum4.OP_SECINFO:
                    return new nfs_resop4 { resop = operation, opsecinfo = new SECINFO4res { status = status } };
                case nfs_opnum4.OP_SETATTR:
                    return new nfs_resop4 { resop = operation, opsetattr = new SETATTR4res { status = status } };
                case nfs_opnum4.OP_SETCLIENTID:
                    return new nfs_resop4 { resop = operation, opsetclientid = new SETCLIENTID4res { status = status } };
                case nfs_opnum4.OP_SETCLIENTID_CONFIRM:
                    return new nfs_resop4 { resop = operation, opsetclientid_confirm = new SETCLIENTID_CONFIRM4res { status = status } };
                case nfs_opnum4.OP_VERIFY:
                    return new nfs_resop4 { resop = operation, opverify = new VERIFY4res { status = status } };
                case nfs_opnum4.OP_WRITE:
                    return new nfs_resop4 { resop = operation, opwrite = new WRITE4res { status = status } };
                case nfs_opnum4.OP_RELEASE_LOCKOWNER:
                    return new nfs_resop4 { resop = operation, oprelease_lockowner = new RELEASE_LOCKOWNER4res { status = status } };
                case nfs_opnum4.OP_BACKCHANNEL_CTL:
                    return new nfs_resop4 { resop = operation, opbackchannel_ctl = new BACKCHANNEL_CTL4res { bcr_status = status } };
                case nfs_opnum4.OP_BIND_CONN_TO_SESSION:
                    return new nfs_resop4 { resop = operation, opbind_conn_to_session = new BIND_CONN_TO_SESSION4res { bctsr_status = status } };
                case nfs_opnum4.OP_EXCHANGE_ID:
                    return new nfs_resop4 { resop = operation, opexchange_id = new EXCHANGE_ID4res { eir_status = status } };
                case nfs_opnum4.OP_CREATE_SESSION:
                    return new nfs_resop4 { resop = operation, opcreate_session = new CREATE_SESSION4res { csr_status = status } };
                case nfs_opnum4.OP_DESTROY_SESSION:
                    return new nfs_resop4 { resop = operation, opdestroy_session = new DESTROY_SESSION4res { dsr_status = status } };
                case nfs_opnum4.OP_FREE_STATEID:
                    return new nfs_resop4 { resop = operation, opfree_stateid = new FREE_STATEID4res { fsr_status = status } };
                case nfs_opnum4.OP_GET_DIR_DELEGATION:
                    return new nfs_resop4 { resop = operation, opget_dir_delegation = new GET_DIR_DELEGATION4res { gddr_status = status } };
                case nfs_opnum4.OP_GETDEVICEINFO:
                    return new nfs_resop4 { resop = operation, opgetdeviceinfo = new GETDEVICEINFO4res { gdir_status = status } };
                case nfs_opnum4.OP_GETDEVICELIST:
                    return new nfs_resop4 { resop = operation, opgetdevicelist = new GETDEVICELIST4res { gdlr_status = status } };
                case nfs_opnum4.OP_LAYOUTCOMMIT:
                    return new nfs_resop4 { resop = operation, oplayoutcommit = new LAYOUTCOMMIT4res { locr_status = status } };
                case nfs_opnum4.OP_LAYOUTGET:
                    return new nfs_resop4 { resop = operation, oplayoutget = new LAYOUTGET4res { logr_status = status } };
                case nfs_opnum4.OP_LAYOUTRETURN:
                    return new nfs_resop4 { resop = operation, oplayoutreturn = new LAYOUTRETURN4res { lorr_status = status } };
                case nfs_opnum4.OP_SEQUENCE:
                    return new nfs_resop4 { resop = operation, opsequence = new SEQUENCE4res { sr_status = status } };
                case nfs_opnum4.OP_SET_SSV:
                    return new nfs_resop4 { resop = operation, opset_ssv = new SET_SSV4res { ssr_status = status } };
                case nfs_opnum4.OP_TEST_STATEID:
                    return new nfs_resop4 { resop = operation, optest_stateid = new TEST_STATEID4res { tsr_status = status } };
                case nfs_opnum4.OP_WANT_DELEGATION:
                    return new nfs_resop4 { resop = operation, opwant_delegation = new WANT_DELEGATION4res { wdr_status = status } };
                case nfs_opnum4.OP_DESTROY_CLIENTID:
                    return new nfs_resop4 { resop = operation, opdestroy_clientid = new DESTROY_CLIENTID4res { dcr_status = status } };
                case nfs_opnum4.OP_RECLAIM_COMPLETE:
                    return new nfs_resop4 { resop = operation, opreclaim_complete = new RECLAIM_COMPLETE4res { rcr_status = status } };
                case nfs_opnum4.OP_ALLOCATE:
                    return new nfs_resop4 { resop = operation, opallocate = new ALLOCATE4res { ar_status = status } };
                case nfs_opnum4.OP_COPY:
                    return new nfs_resop4 { resop = operation, opcopy = new COPY4res { cr_status = status } };
                case nfs_opnum4.OP_COPY_NOTIFY:
                    return new nfs_resop4 { resop = operation, opcopy_notify = new COPY_NOTIFY4res { cnr_status = status } };
                case nfs_opnum4.OP_DEALLOCATE:
                    return new nfs_resop4 { resop = operation, opdeallocate = new DEALLOCATE4res { dr_status = status } };
                case nfs_opnum4.OP_IO_ADVISE:
                    return new nfs_resop4 { resop = operation, opio_advise = new IO_ADVISE4res { ior_status = status } };
                case nfs_opnum4.OP_LAYOUTERROR:
                    return new nfs_resop4 { resop = operation, oplayouterror = new LAYOUTERROR4res { ler_status = status } };
                case nfs_opnum4.OP_LAYOUTSTATS:
                    return new nfs_resop4 { resop = operation, oplayoutstats = new LAYOUTSTATS4res { lsr_status = status } };
                case nfs_opnum4.OP_OFFLOAD_CANCEL:
                    return new nfs_resop4 { resop = operation, opoffload_cancel = new OFFLOAD_CANCEL4res { ocr_status = status } };
                case nfs_opnum4.OP_OFFLOAD_STATUS:
                    return new nfs_resop4 { resop = operation, opoffload_status = new OFFLOAD_STATUS4res { osr_status = status } };
                case nfs_opnum4.OP_READ_PLUS:
                    return new nfs_resop4 { resop = operation, opread_plus = new READ_PLUS4res { rp_status = status } };
                case nfs_opnum4.OP_SEEK:
                    return new nfs_resop4 { resop = operation, opseek = new SEEK4res { sa_status = status } };
                case nfs_opnum4.OP_WRITE_SAME:
                    return new nfs_resop4 { resop = operation, opwrite_same = new WRITE_SAME4res { wsr_status = status } };
                case nfs_opnum4.OP_CLONE:
                    return new nfs_resop4 { resop = operation, opclone = new CLONE4res { cl_status = status } };
                case nfs_opnum4.OP_ILLEGAL:
                    return new nfs_resop4 { resop = operation, opillegal = new ILLEGAL4res { status = status } };
                case nfs_opnum4.OP_SECINFO_NO_NAME:
                    return new nfs_resop4 { resop = operation, opsecinfo_no_name = new SECINFO_NO_NAME4res { Value = new SECINFO4res { status = status } } };
                default:
                    return new nfs_resop4 { resop = nfs_opnum4.OP_ILLEGAL, opillegal = new ILLEGAL4res { status = status } };
            }
        }

        /// <summary>
        /// Returns the status-only result of <paramref name="result"/>'s operation (its <c>resop</c>) holding
        /// <paramref name="status"/>, in that operation's own arm.
        /// </summary>
        /// <param name="result">A result whose <c>resop</c> names the operation.</param>
        /// <param name="status">The status.</param>
        /// <returns>The result.</returns>
        internal static nfs_resop4 WithStatus(this nfs_resop4 result, nfsstat4 status)
        {
            ArgumentNullException.ThrowIfNull(result);
            return CreateStatus(result.resop ?? nfs_opnum4.OP_ILLEGAL, status);
        }

        /// <summary>
        /// Gets a value indicating whether an operation is MUST NOT implement for minor version 2 (RFC 7862 Section 13,
        /// Table 5): OPEN_CONFIRM, RELEASE_LOCKOWNER, RENEW, SETCLIENTID, SETCLIENTID_CONFIRM and GETDEVICELIST.
        /// </summary>
        /// <param name="operation">Operation number.</param>
        /// <returns>True for an MNI operation.</returns>
        internal static bool IsMustNotImplement(nfs_opnum4 operation)
        {
            return operation == nfs_opnum4.OP_OPEN_CONFIRM
                || operation == nfs_opnum4.OP_RELEASE_LOCKOWNER
                || operation == nfs_opnum4.OP_RENEW
                || operation == nfs_opnum4.OP_SETCLIENTID
                || operation == nfs_opnum4.OP_SETCLIENTID_CONFIRM
                || operation == nfs_opnum4.OP_GETDEVICELIST;
        }

        /// <summary>
        /// Reads the status of any operation result.
        /// </summary>
        /// <param name="result">Operation result.</param>
        /// <returns>The status, or null when the result arm is not set.</returns>
        internal static nfsstat4? GetStatus(nfs_resop4 result)
        {
            switch (result.resop)
            {
                case nfs_opnum4.OP_ACCESS:
                    return result.opaccess?.status;
                case nfs_opnum4.OP_CLOSE:
                    return result.opclose?.status;
                case nfs_opnum4.OP_COMMIT:
                    return result.opcommit?.status;
                case nfs_opnum4.OP_CREATE:
                    return result.opcreate?.status;
                case nfs_opnum4.OP_DELEGPURGE:
                    return result.opdelegpurge?.status;
                case nfs_opnum4.OP_DELEGRETURN:
                    return result.opdelegreturn?.status;
                case nfs_opnum4.OP_GETATTR:
                    return result.opgetattr?.status;
                case nfs_opnum4.OP_GETFH:
                    return result.opgetfh?.status;
                case nfs_opnum4.OP_LINK:
                    return result.oplink?.status;
                case nfs_opnum4.OP_LOCK:
                    return result.oplock?.status;
                case nfs_opnum4.OP_LOCKT:
                    return result.oplockt?.status;
                case nfs_opnum4.OP_LOCKU:
                    return result.oplocku?.status;
                case nfs_opnum4.OP_LOOKUP:
                    return result.oplookup?.status;
                case nfs_opnum4.OP_LOOKUPP:
                    return result.oplookupp?.status;
                case nfs_opnum4.OP_NVERIFY:
                    return result.opnverify?.status;
                case nfs_opnum4.OP_OPEN:
                    return result.opopen?.status;
                case nfs_opnum4.OP_OPENATTR:
                    return result.opopenattr?.status;
                case nfs_opnum4.OP_OPEN_CONFIRM:
                    return result.opopen_confirm?.status;
                case nfs_opnum4.OP_OPEN_DOWNGRADE:
                    return result.opopen_downgrade?.status;
                case nfs_opnum4.OP_PUTFH:
                    return result.opputfh?.status;
                case nfs_opnum4.OP_PUTPUBFH:
                    return result.opputpubfh?.status;
                case nfs_opnum4.OP_PUTROOTFH:
                    return result.opputrootfh?.status;
                case nfs_opnum4.OP_READ:
                    return result.opread?.status;
                case nfs_opnum4.OP_READDIR:
                    return result.opreaddir?.status;
                case nfs_opnum4.OP_READLINK:
                    return result.opreadlink?.status;
                case nfs_opnum4.OP_REMOVE:
                    return result.opremove?.status;
                case nfs_opnum4.OP_RENAME:
                    return result.oprename?.status;
                case nfs_opnum4.OP_RENEW:
                    return result.oprenew?.status;
                case nfs_opnum4.OP_RESTOREFH:
                    return result.oprestorefh?.status;
                case nfs_opnum4.OP_SAVEFH:
                    return result.opsavefh?.status;
                case nfs_opnum4.OP_SECINFO:
                    return result.opsecinfo?.status;
                case nfs_opnum4.OP_SETATTR:
                    return result.opsetattr?.status;
                case nfs_opnum4.OP_SETCLIENTID:
                    return result.opsetclientid?.status;
                case nfs_opnum4.OP_SETCLIENTID_CONFIRM:
                    return result.opsetclientid_confirm?.status;
                case nfs_opnum4.OP_VERIFY:
                    return result.opverify?.status;
                case nfs_opnum4.OP_WRITE:
                    return result.opwrite?.status;
                case nfs_opnum4.OP_RELEASE_LOCKOWNER:
                    return result.oprelease_lockowner?.status;
                case nfs_opnum4.OP_BACKCHANNEL_CTL:
                    return result.opbackchannel_ctl?.bcr_status;
                case nfs_opnum4.OP_BIND_CONN_TO_SESSION:
                    return result.opbind_conn_to_session?.bctsr_status;
                case nfs_opnum4.OP_EXCHANGE_ID:
                    return result.opexchange_id?.eir_status;
                case nfs_opnum4.OP_CREATE_SESSION:
                    return result.opcreate_session?.csr_status;
                case nfs_opnum4.OP_DESTROY_SESSION:
                    return result.opdestroy_session?.dsr_status;
                case nfs_opnum4.OP_FREE_STATEID:
                    return result.opfree_stateid?.fsr_status;
                case nfs_opnum4.OP_GET_DIR_DELEGATION:
                    return result.opget_dir_delegation?.gddr_status;
                case nfs_opnum4.OP_GETDEVICEINFO:
                    return result.opgetdeviceinfo?.gdir_status;
                case nfs_opnum4.OP_GETDEVICELIST:
                    return result.opgetdevicelist?.gdlr_status;
                case nfs_opnum4.OP_LAYOUTCOMMIT:
                    return result.oplayoutcommit?.locr_status;
                case nfs_opnum4.OP_LAYOUTGET:
                    return result.oplayoutget?.logr_status;
                case nfs_opnum4.OP_LAYOUTRETURN:
                    return result.oplayoutreturn?.lorr_status;
                case nfs_opnum4.OP_SEQUENCE:
                    return result.opsequence?.sr_status;
                case nfs_opnum4.OP_SET_SSV:
                    return result.opset_ssv?.ssr_status;
                case nfs_opnum4.OP_TEST_STATEID:
                    return result.optest_stateid?.tsr_status;
                case nfs_opnum4.OP_WANT_DELEGATION:
                    return result.opwant_delegation?.wdr_status;
                case nfs_opnum4.OP_DESTROY_CLIENTID:
                    return result.opdestroy_clientid?.dcr_status;
                case nfs_opnum4.OP_RECLAIM_COMPLETE:
                    return result.opreclaim_complete?.rcr_status;
                case nfs_opnum4.OP_ALLOCATE:
                    return result.opallocate?.ar_status;
                case nfs_opnum4.OP_COPY:
                    return result.opcopy?.cr_status;
                case nfs_opnum4.OP_COPY_NOTIFY:
                    return result.opcopy_notify?.cnr_status;
                case nfs_opnum4.OP_DEALLOCATE:
                    return result.opdeallocate?.dr_status;
                case nfs_opnum4.OP_IO_ADVISE:
                    return result.opio_advise?.ior_status;
                case nfs_opnum4.OP_LAYOUTERROR:
                    return result.oplayouterror?.ler_status;
                case nfs_opnum4.OP_LAYOUTSTATS:
                    return result.oplayoutstats?.lsr_status;
                case nfs_opnum4.OP_OFFLOAD_CANCEL:
                    return result.opoffload_cancel?.ocr_status;
                case nfs_opnum4.OP_OFFLOAD_STATUS:
                    return result.opoffload_status?.osr_status;
                case nfs_opnum4.OP_READ_PLUS:
                    return result.opread_plus?.rp_status;
                case nfs_opnum4.OP_SEEK:
                    return result.opseek?.sa_status;
                case nfs_opnum4.OP_WRITE_SAME:
                    return result.opwrite_same?.wsr_status;
                case nfs_opnum4.OP_CLONE:
                    return result.opclone?.cl_status;
                case nfs_opnum4.OP_ILLEGAL:
                    return result.opillegal?.status;
                case nfs_opnum4.OP_SECINFO_NO_NAME:
                    return result.opsecinfo_no_name?.Value?.status;
                default:
                    return null;
            }
        }
    }
}
