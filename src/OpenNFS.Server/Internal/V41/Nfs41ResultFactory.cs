namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Builds status-only operation results and reads the status of any NFSv4.1 operation result.
    /// </summary>
    internal static class Nfs41ResultFactory
    {
        internal static nfs_resop4 CreateStatus(nfs_opnum4 operation, nfsstat4 status)
        {
            nfs_resop4 result = new nfs_resop4 { resop = operation };
            switch (operation)
            {
                case nfs_opnum4.OP_ACCESS:
                    result.opaccess = new ACCESS4res { status = status };
                    break;
                case nfs_opnum4.OP_CLOSE:
                    result.opclose = new CLOSE4res { status = status };
                    break;
                case nfs_opnum4.OP_COMMIT:
                    result.opcommit = new COMMIT4res { status = status };
                    break;
                case nfs_opnum4.OP_CREATE:
                    result.opcreate = new CREATE4res { status = status };
                    break;
                case nfs_opnum4.OP_DELEGPURGE:
                    result.opdelegpurge = new DELEGPURGE4res { status = status };
                    break;
                case nfs_opnum4.OP_DELEGRETURN:
                    result.opdelegreturn = new DELEGRETURN4res { status = status };
                    break;
                case nfs_opnum4.OP_GETATTR:
                    result.opgetattr = new GETATTR4res { status = status };
                    break;
                case nfs_opnum4.OP_GETFH:
                    result.opgetfh = new GETFH4res { status = status };
                    break;
                case nfs_opnum4.OP_LINK:
                    result.oplink = new LINK4res { status = status };
                    break;
                case nfs_opnum4.OP_LOCK:
                    result.oplock = new LOCK4res { status = status };
                    break;
                case nfs_opnum4.OP_LOCKT:
                    result.oplockt = new LOCKT4res { status = status };
                    break;
                case nfs_opnum4.OP_LOCKU:
                    result.oplocku = new LOCKU4res { status = status };
                    break;
                case nfs_opnum4.OP_LOOKUP:
                    result.oplookup = new LOOKUP4res { status = status };
                    break;
                case nfs_opnum4.OP_LOOKUPP:
                    result.oplookupp = new LOOKUPP4res { status = status };
                    break;
                case nfs_opnum4.OP_NVERIFY:
                    result.opnverify = new NVERIFY4res { status = status };
                    break;
                case nfs_opnum4.OP_OPEN:
                    result.opopen = new OPEN4res { status = status };
                    break;
                case nfs_opnum4.OP_OPENATTR:
                    result.opopenattr = new OPENATTR4res { status = status };
                    break;
                case nfs_opnum4.OP_OPEN_CONFIRM:
                    result.opopen_confirm = new OPEN_CONFIRM4res { status = status };
                    break;
                case nfs_opnum4.OP_OPEN_DOWNGRADE:
                    result.opopen_downgrade = new OPEN_DOWNGRADE4res { status = status };
                    break;
                case nfs_opnum4.OP_PUTFH:
                    result.opputfh = new PUTFH4res { status = status };
                    break;
                case nfs_opnum4.OP_PUTPUBFH:
                    result.opputpubfh = new PUTPUBFH4res { status = status };
                    break;
                case nfs_opnum4.OP_PUTROOTFH:
                    result.opputrootfh = new PUTROOTFH4res { status = status };
                    break;
                case nfs_opnum4.OP_READ:
                    result.opread = new READ4res { status = status };
                    break;
                case nfs_opnum4.OP_READDIR:
                    result.opreaddir = new READDIR4res { status = status };
                    break;
                case nfs_opnum4.OP_READLINK:
                    result.opreadlink = new READLINK4res { status = status };
                    break;
                case nfs_opnum4.OP_REMOVE:
                    result.opremove = new REMOVE4res { status = status };
                    break;
                case nfs_opnum4.OP_RENAME:
                    result.oprename = new RENAME4res { status = status };
                    break;
                case nfs_opnum4.OP_RENEW:
                    result.oprenew = new RENEW4res { status = status };
                    break;
                case nfs_opnum4.OP_RESTOREFH:
                    result.oprestorefh = new RESTOREFH4res { status = status };
                    break;
                case nfs_opnum4.OP_SAVEFH:
                    result.opsavefh = new SAVEFH4res { status = status };
                    break;
                case nfs_opnum4.OP_SECINFO:
                    result.opsecinfo = new SECINFO4res { status = status };
                    break;
                case nfs_opnum4.OP_SETATTR:
                    // RFC 8881 18.30.2: SETATTR4res is a struct, so attrsset is encoded with every status (empty on failure).
                    result.opsetattr = new SETATTR4res { status = status, attrsset = new bitmap4 { Value = Array.Empty<uint>() } };
                    break;
                case nfs_opnum4.OP_SETCLIENTID:
                    result.opsetclientid = new SETCLIENTID4res { status = status };
                    break;
                case nfs_opnum4.OP_SETCLIENTID_CONFIRM:
                    result.opsetclientid_confirm = new SETCLIENTID_CONFIRM4res { status = status };
                    break;
                case nfs_opnum4.OP_VERIFY:
                    result.opverify = new VERIFY4res { status = status };
                    break;
                case nfs_opnum4.OP_WRITE:
                    result.opwrite = new WRITE4res { status = status };
                    break;
                case nfs_opnum4.OP_RELEASE_LOCKOWNER:
                    result.oprelease_lockowner = new RELEASE_LOCKOWNER4res { status = status };
                    break;
                case nfs_opnum4.OP_BACKCHANNEL_CTL:
                    result.opbackchannel_ctl = new BACKCHANNEL_CTL4res { bcr_status = status };
                    break;
                case nfs_opnum4.OP_BIND_CONN_TO_SESSION:
                    result.opbind_conn_to_session = new BIND_CONN_TO_SESSION4res { bctsr_status = status };
                    break;
                case nfs_opnum4.OP_EXCHANGE_ID:
                    result.opexchange_id = new EXCHANGE_ID4res { eir_status = status };
                    break;
                case nfs_opnum4.OP_CREATE_SESSION:
                    result.opcreate_session = new CREATE_SESSION4res { csr_status = status };
                    break;
                case nfs_opnum4.OP_DESTROY_SESSION:
                    result.opdestroy_session = new DESTROY_SESSION4res { dsr_status = status };
                    break;
                case nfs_opnum4.OP_FREE_STATEID:
                    result.opfree_stateid = new FREE_STATEID4res { fsr_status = status };
                    break;
                case nfs_opnum4.OP_GET_DIR_DELEGATION:
                    result.opget_dir_delegation = new GET_DIR_DELEGATION4res { gddr_status = status };
                    break;
                case nfs_opnum4.OP_GETDEVICEINFO:
                    result.opgetdeviceinfo = new GETDEVICEINFO4res { gdir_status = status };
                    break;
                case nfs_opnum4.OP_GETDEVICELIST:
                    result.opgetdevicelist = new GETDEVICELIST4res { gdlr_status = status };
                    break;
                case nfs_opnum4.OP_LAYOUTCOMMIT:
                    result.oplayoutcommit = new LAYOUTCOMMIT4res { locr_status = status };
                    break;
                case nfs_opnum4.OP_LAYOUTGET:
                    result.oplayoutget = new LAYOUTGET4res { logr_status = status };
                    break;
                case nfs_opnum4.OP_LAYOUTRETURN:
                    result.oplayoutreturn = new LAYOUTRETURN4res { lorr_status = status };
                    break;
                case nfs_opnum4.OP_SECINFO_NO_NAME:
                    result.opsecinfo_no_name = new SECINFO_NO_NAME4res { Value = new SECINFO4res { status = status } };
                    break;
                case nfs_opnum4.OP_SEQUENCE:
                    result.opsequence = new SEQUENCE4res { sr_status = status };
                    break;
                case nfs_opnum4.OP_SET_SSV:
                    result.opset_ssv = new SET_SSV4res { ssr_status = status };
                    break;
                case nfs_opnum4.OP_TEST_STATEID:
                    result.optest_stateid = new TEST_STATEID4res { tsr_status = status };
                    break;
                case nfs_opnum4.OP_WANT_DELEGATION:
                    result.opwant_delegation = new WANT_DELEGATION4res { wdr_status = status };
                    break;
                case nfs_opnum4.OP_DESTROY_CLIENTID:
                    result.opdestroy_clientid = new DESTROY_CLIENTID4res { dcr_status = status };
                    break;
                case nfs_opnum4.OP_RECLAIM_COMPLETE:
                    result.opreclaim_complete = new RECLAIM_COMPLETE4res { rcr_status = status };
                    break;
                case nfs_opnum4.OP_ILLEGAL:
                    result.opillegal = new ILLEGAL4res { status = status };
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation), operation, "The operation number is not an NFSv4.1 operation.");
            }

            return result;
        }

        internal static nfs_resop4 CreateIllegal()
        {
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_ILLEGAL,
                opillegal = new ILLEGAL4res { status = nfsstat4.NFS4ERR_OP_ILLEGAL },
            };
        }

        internal static nfsstat4 GetStatus(nfs_resop4 result)
        {
            ArgumentNullException.ThrowIfNull(result);
            nfsstat4? status = result.resop switch
            {
                nfs_opnum4.OP_ACCESS => result.opaccess?.status,
                nfs_opnum4.OP_CLOSE => result.opclose?.status,
                nfs_opnum4.OP_COMMIT => result.opcommit?.status,
                nfs_opnum4.OP_CREATE => result.opcreate?.status,
                nfs_opnum4.OP_DELEGPURGE => result.opdelegpurge?.status,
                nfs_opnum4.OP_DELEGRETURN => result.opdelegreturn?.status,
                nfs_opnum4.OP_GETATTR => result.opgetattr?.status,
                nfs_opnum4.OP_GETFH => result.opgetfh?.status,
                nfs_opnum4.OP_LINK => result.oplink?.status,
                nfs_opnum4.OP_LOCK => result.oplock?.status,
                nfs_opnum4.OP_LOCKT => result.oplockt?.status,
                nfs_opnum4.OP_LOCKU => result.oplocku?.status,
                nfs_opnum4.OP_LOOKUP => result.oplookup?.status,
                nfs_opnum4.OP_LOOKUPP => result.oplookupp?.status,
                nfs_opnum4.OP_NVERIFY => result.opnverify?.status,
                nfs_opnum4.OP_OPEN => result.opopen?.status,
                nfs_opnum4.OP_OPENATTR => result.opopenattr?.status,
                nfs_opnum4.OP_OPEN_CONFIRM => result.opopen_confirm?.status,
                nfs_opnum4.OP_OPEN_DOWNGRADE => result.opopen_downgrade?.status,
                nfs_opnum4.OP_PUTFH => result.opputfh?.status,
                nfs_opnum4.OP_PUTPUBFH => result.opputpubfh?.status,
                nfs_opnum4.OP_PUTROOTFH => result.opputrootfh?.status,
                nfs_opnum4.OP_READ => result.opread?.status,
                nfs_opnum4.OP_READDIR => result.opreaddir?.status,
                nfs_opnum4.OP_READLINK => result.opreadlink?.status,
                nfs_opnum4.OP_REMOVE => result.opremove?.status,
                nfs_opnum4.OP_RENAME => result.oprename?.status,
                nfs_opnum4.OP_RENEW => result.oprenew?.status,
                nfs_opnum4.OP_RESTOREFH => result.oprestorefh?.status,
                nfs_opnum4.OP_SAVEFH => result.opsavefh?.status,
                nfs_opnum4.OP_SECINFO => result.opsecinfo?.status,
                nfs_opnum4.OP_SETATTR => result.opsetattr?.status,
                nfs_opnum4.OP_SETCLIENTID => result.opsetclientid?.status,
                nfs_opnum4.OP_SETCLIENTID_CONFIRM => result.opsetclientid_confirm?.status,
                nfs_opnum4.OP_VERIFY => result.opverify?.status,
                nfs_opnum4.OP_WRITE => result.opwrite?.status,
                nfs_opnum4.OP_RELEASE_LOCKOWNER => result.oprelease_lockowner?.status,
                nfs_opnum4.OP_BACKCHANNEL_CTL => result.opbackchannel_ctl?.bcr_status,
                nfs_opnum4.OP_BIND_CONN_TO_SESSION => result.opbind_conn_to_session?.bctsr_status,
                nfs_opnum4.OP_EXCHANGE_ID => result.opexchange_id?.eir_status,
                nfs_opnum4.OP_CREATE_SESSION => result.opcreate_session?.csr_status,
                nfs_opnum4.OP_DESTROY_SESSION => result.opdestroy_session?.dsr_status,
                nfs_opnum4.OP_FREE_STATEID => result.opfree_stateid?.fsr_status,
                nfs_opnum4.OP_GET_DIR_DELEGATION => result.opget_dir_delegation?.gddr_status,
                nfs_opnum4.OP_GETDEVICEINFO => result.opgetdeviceinfo?.gdir_status,
                nfs_opnum4.OP_GETDEVICELIST => result.opgetdevicelist?.gdlr_status,
                nfs_opnum4.OP_LAYOUTCOMMIT => result.oplayoutcommit?.locr_status,
                nfs_opnum4.OP_LAYOUTGET => result.oplayoutget?.logr_status,
                nfs_opnum4.OP_LAYOUTRETURN => result.oplayoutreturn?.lorr_status,
                nfs_opnum4.OP_SECINFO_NO_NAME => result.opsecinfo_no_name?.Value?.status,
                nfs_opnum4.OP_SEQUENCE => result.opsequence?.sr_status,
                nfs_opnum4.OP_SET_SSV => result.opset_ssv?.ssr_status,
                nfs_opnum4.OP_TEST_STATEID => result.optest_stateid?.tsr_status,
                nfs_opnum4.OP_WANT_DELEGATION => result.opwant_delegation?.wdr_status,
                nfs_opnum4.OP_DESTROY_CLIENTID => result.opdestroy_clientid?.dcr_status,
                nfs_opnum4.OP_RECLAIM_COMPLETE => result.opreclaim_complete?.rcr_status,
                nfs_opnum4.OP_ILLEGAL => result.opillegal?.status,
                _ => null,
            };

            return status ?? nfsstat4.NFS4ERR_SERVERFAULT;
        }
    }
}
