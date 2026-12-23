namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// Builds status-only NFSv4.0 operation results, for operations whose arguments could not be decoded.
    /// </summary>
    internal static class Nfs40ResultFactory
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
                default:
                    result.resop = nfs_opnum4.OP_ILLEGAL;
                    result.opillegal = new ILLEGAL4res { status = status };
                    break;
            }

            return result;
        }
    }
}
