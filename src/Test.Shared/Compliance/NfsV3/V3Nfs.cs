namespace Test.Shared.Compliance
{
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;

    /// <summary>
    /// Typed NFSv3 procedure calls (RFC 1813 Section 3.3) over a <see cref="V3ComplianceConnection"/>. Each method sends one
    /// call and returns the decoded result; the RPC reply must be accepted with SUCCESS.
    /// </summary>
    internal static class V3Nfs
    {
        /// <summary>NFSPROC3_NULL.</summary>
        internal const uint Null = 0;

        /// <summary>NFSPROC3_GETATTR.</summary>
        internal const uint GetAttr = 1;

        /// <summary>NFSPROC3_SETATTR.</summary>
        internal const uint SetAttr = 2;

        /// <summary>NFSPROC3_LOOKUP.</summary>
        internal const uint Lookup = 3;

        /// <summary>NFSPROC3_ACCESS.</summary>
        internal const uint Access = 4;

        /// <summary>NFSPROC3_READLINK.</summary>
        internal const uint ReadLink = 5;

        /// <summary>NFSPROC3_READ.</summary>
        internal const uint Read = 6;

        /// <summary>NFSPROC3_WRITE.</summary>
        internal const uint Write = 7;

        /// <summary>NFSPROC3_CREATE.</summary>
        internal const uint Create = 8;

        /// <summary>NFSPROC3_MKDIR.</summary>
        internal const uint MkDir = 9;

        /// <summary>NFSPROC3_SYMLINK.</summary>
        internal const uint SymLink = 10;

        /// <summary>NFSPROC3_MKNOD.</summary>
        internal const uint MkNod = 11;

        /// <summary>NFSPROC3_REMOVE.</summary>
        internal const uint Remove = 12;

        /// <summary>NFSPROC3_RMDIR.</summary>
        internal const uint RmDir = 13;

        /// <summary>NFSPROC3_RENAME.</summary>
        internal const uint Rename = 14;

        /// <summary>NFSPROC3_LINK.</summary>
        internal const uint Link = 15;

        /// <summary>NFSPROC3_READDIR.</summary>
        internal const uint ReadDir = 16;

        /// <summary>NFSPROC3_READDIRPLUS.</summary>
        internal const uint ReadDirPlus = 17;

        /// <summary>NFSPROC3_FSSTAT.</summary>
        internal const uint FsStat = 18;

        /// <summary>NFSPROC3_FSINFO.</summary>
        internal const uint FsInfo = 19;

        /// <summary>NFSPROC3_PATHCONF.</summary>
        internal const uint PathConf = 20;

        /// <summary>NFSPROC3_COMMIT.</summary>
        internal const uint Commit = 21;

        /// <summary>GETATTR.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">Object.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<GETATTR3res> GetAttrAsync(V3ComplianceConnection connection, byte[] handle, CancellationToken cancellationToken)
        {
            return connection.CallAsync(GetAttr, new GETATTR3args { @object = V3Xdr.Fh(handle) }, static (v, w) => v.WriteTo(w), GETATTR3res.ReadFrom, "GETATTR", cancellationToken);
        }

        /// <summary>SETATTR.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">Object.</param>
        /// <param name="attributes">New attributes.</param>
        /// <param name="guard">ctime guard, or null for none.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<SETATTR3res> SetAttrAsync(V3ComplianceConnection connection, byte[] handle, sattr3 attributes, nfstime3? guard, CancellationToken cancellationToken)
        {
            SETATTR3args arguments = new SETATTR3args
            {
                @object = V3Xdr.Fh(handle),
                new_attributes = attributes,
                guard = new sattrguard3 { check = guard is not null, obj_ctime = guard },
            };
            return connection.CallAsync(SetAttr, arguments, static (v, w) => v.WriteTo(w), SETATTR3res.ReadFrom, "SETATTR", cancellationToken);
        }

        /// <summary>LOOKUP.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Directory.</param>
        /// <param name="name">Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<LOOKUP3res> LookupAsync(V3ComplianceConnection connection, byte[] directory, string name, CancellationToken cancellationToken)
        {
            return connection.CallAsync(Lookup, new LOOKUP3args { what = V3Xdr.Dir(directory, name) }, static (v, w) => v.WriteTo(w), LOOKUP3res.ReadFrom, "LOOKUP " + name, cancellationToken);
        }

        /// <summary>LOOKUP that must succeed; returns the handle.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Directory.</param>
        /// <param name="name">Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The handle.</returns>
        internal static async Task<byte[]> LookupHandleAsync(V3ComplianceConnection connection, byte[] directory, string name, CancellationToken cancellationToken)
        {
            LOOKUP3res result = await LookupAsync(connection, directory, name, cancellationToken).ConfigureAwait(false);
            V3Expect.Status(result.status, nfsstat3.NFS3_OK, "LOOKUP " + name);
            return result.resok!.@object!.data!;
        }

        /// <summary>ACCESS.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">Object.</param>
        /// <param name="access">Requested bits.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<ACCESS3res> AccessAsync(V3ComplianceConnection connection, byte[] handle, uint access, CancellationToken cancellationToken)
        {
            return connection.CallAsync(Access, new ACCESS3args { @object = V3Xdr.Fh(handle), access = V3Xdr.U32(access) }, static (v, w) => v.WriteTo(w), ACCESS3res.ReadFrom, "ACCESS", cancellationToken);
        }

        /// <summary>READLINK.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">Link.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<READLINK3res> ReadLinkAsync(V3ComplianceConnection connection, byte[] handle, CancellationToken cancellationToken)
        {
            return connection.CallAsync(ReadLink, new READLINK3args { symlink = V3Xdr.Fh(handle) }, static (v, w) => v.WriteTo(w), READLINK3res.ReadFrom, "READLINK", cancellationToken);
        }

        /// <summary>READ.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">File.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<READ3res> ReadAsync(V3ComplianceConnection connection, byte[] handle, ulong offset, uint count, CancellationToken cancellationToken)
        {
            READ3args arguments = new READ3args { file = V3Xdr.Fh(handle), offset = V3Xdr.Offset(offset), count = V3Xdr.Count(count) };
            return connection.CallAsync(Read, arguments, static (v, w) => v.WriteTo(w), READ3res.ReadFrom, "READ", cancellationToken);
        }

        /// <summary>WRITE.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">File.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="data">Data.</param>
        /// <param name="stable">Stability.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<WRITE3res> WriteAsync(V3ComplianceConnection connection, byte[] handle, ulong offset, byte[] data, stable_how stable, CancellationToken cancellationToken)
        {
            WRITE3args arguments = new WRITE3args
            {
                file = V3Xdr.Fh(handle),
                offset = V3Xdr.Offset(offset),
                count = V3Xdr.Count((uint)data.Length),
                stable = stable,
                data = data,
            };
            return connection.CallAsync(Write, arguments, static (v, w) => v.WriteTo(w), WRITE3res.ReadFrom, "WRITE", cancellationToken);
        }

        /// <summary>CREATE.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Directory.</param>
        /// <param name="name">Name.</param>
        /// <param name="mode">UNCHECKED, GUARDED or EXCLUSIVE.</param>
        /// <param name="verifier">Exclusive-create verifier (EXCLUSIVE only).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<CREATE3res> CreateAsync(V3ComplianceConnection connection, byte[] directory, string name, createmode3 mode, byte[]? verifier, CancellationToken cancellationToken)
        {
            createhow3 how = mode == createmode3.EXCLUSIVE
                ? new createhow3 { mode = mode, verf = new createverf3 { Value = verifier ?? V3Xdr.Verifier(7) } }
                : new createhow3 { mode = mode, obj_attributes = V3Xdr.Sattr(0x1A4) };
            return connection.CallAsync(Create, new CREATE3args { where = V3Xdr.Dir(directory, name), how = how }, static (v, w) => v.WriteTo(w), CREATE3res.ReadFrom, "CREATE " + name, cancellationToken);
        }

        /// <summary>CREATE GUARDED that must succeed; returns the new handle.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Directory.</param>
        /// <param name="name">Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The handle.</returns>
        internal static async Task<byte[]> CreateFileAsync(V3ComplianceConnection connection, byte[] directory, string name, CancellationToken cancellationToken)
        {
            CREATE3res result = await CreateAsync(connection, directory, name, createmode3.GUARDED, null, cancellationToken).ConfigureAwait(false);
            V3Expect.Status(result.status, nfsstat3.NFS3_OK, "CREATE " + name);
            if (result.resok?.obj?.handle_follows == true && result.resok.obj.handle?.data is not null)
            {
                return result.resok.obj.handle.data;
            }

            return await LookupHandleAsync(connection, directory, name, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>MKDIR.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Parent.</param>
        /// <param name="name">Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<MKDIR3res> MkDirAsync(V3ComplianceConnection connection, byte[] directory, string name, CancellationToken cancellationToken)
        {
            return connection.CallAsync(MkDir, new MKDIR3args { where = V3Xdr.Dir(directory, name), attributes = V3Xdr.Sattr(0x1ED) }, static (v, w) => v.WriteTo(w), MKDIR3res.ReadFrom, "MKDIR " + name, cancellationToken);
        }

        /// <summary>MKDIR that must succeed; returns the new handle.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Parent.</param>
        /// <param name="name">Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The handle.</returns>
        internal static async Task<byte[]> MakeDirectoryAsync(V3ComplianceConnection connection, byte[] directory, string name, CancellationToken cancellationToken)
        {
            MKDIR3res result = await MkDirAsync(connection, directory, name, cancellationToken).ConfigureAwait(false);
            V3Expect.Status(result.status, nfsstat3.NFS3_OK, "MKDIR " + name);
            return await LookupHandleAsync(connection, directory, name, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>SYMLINK.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Parent.</param>
        /// <param name="name">Name.</param>
        /// <param name="target">Link text.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<SYMLINK3res> SymLinkAsync(V3ComplianceConnection connection, byte[] directory, string name, string target, CancellationToken cancellationToken)
        {
            SYMLINK3args arguments = new SYMLINK3args
            {
                where = V3Xdr.Dir(directory, name),
                symlink = new symlinkdata3 { symlink_attributes = V3Xdr.Sattr(), symlink_data = new nfspath3 { Value = target } },
            };
            return connection.CallAsync(SymLink, arguments, static (v, w) => v.WriteTo(w), SYMLINK3res.ReadFrom, "SYMLINK " + name, cancellationToken);
        }

        /// <summary>MKNOD.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Parent.</param>
        /// <param name="name">Name.</param>
        /// <param name="type">Type to create.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<MKNOD3res> MkNodAsync(V3ComplianceConnection connection, byte[] directory, string name, ftype3 type, CancellationToken cancellationToken)
        {
            mknoddata3 what = type == ftype3.NF3CHR || type == ftype3.NF3BLK
                ? new mknoddata3 { type = type, device = new devicedata3 { dev_attributes = V3Xdr.Sattr(), spec = new specdata3 { specdata1 = V3Xdr.U32(1), specdata2 = V3Xdr.U32(3) } } }
                : type == ftype3.NF3SOCK || type == ftype3.NF3FIFO
                    ? new mknoddata3 { type = type, pipe_attributes = V3Xdr.Sattr() }
                    : new mknoddata3 { type = type };
            return connection.CallAsync(MkNod, new MKNOD3args { where = V3Xdr.Dir(directory, name), what = what }, static (v, w) => v.WriteTo(w), MKNOD3res.ReadFrom, "MKNOD " + name, cancellationToken);
        }

        /// <summary>REMOVE.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Parent.</param>
        /// <param name="name">Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<REMOVE3res> RemoveAsync(V3ComplianceConnection connection, byte[] directory, string name, CancellationToken cancellationToken)
        {
            return connection.CallAsync(Remove, new REMOVE3args { @object = V3Xdr.Dir(directory, name) }, static (v, w) => v.WriteTo(w), REMOVE3res.ReadFrom, "REMOVE " + name, cancellationToken);
        }

        /// <summary>RMDIR.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Parent.</param>
        /// <param name="name">Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<RMDIR3res> RmDirAsync(V3ComplianceConnection connection, byte[] directory, string name, CancellationToken cancellationToken)
        {
            return connection.CallAsync(RmDir, new RMDIR3args { @object = V3Xdr.Dir(directory, name) }, static (v, w) => v.WriteTo(w), RMDIR3res.ReadFrom, "RMDIR " + name, cancellationToken);
        }

        /// <summary>RENAME.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="fromDirectory">Source directory.</param>
        /// <param name="fromName">Source name.</param>
        /// <param name="toDirectory">Target directory.</param>
        /// <param name="toName">Target name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<RENAME3res> RenameAsync(V3ComplianceConnection connection, byte[] fromDirectory, string fromName, byte[] toDirectory, string toName, CancellationToken cancellationToken)
        {
            RENAME3args arguments = new RENAME3args { from = V3Xdr.Dir(fromDirectory, fromName), to = V3Xdr.Dir(toDirectory, toName) };
            return connection.CallAsync(Rename, arguments, static (v, w) => v.WriteTo(w), RENAME3res.ReadFrom, "RENAME " + fromName + " " + toName, cancellationToken);
        }

        /// <summary>LINK.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="file">Existing object.</param>
        /// <param name="directory">Directory of the new link.</param>
        /// <param name="name">Link name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<LINK3res> LinkAsync(V3ComplianceConnection connection, byte[] file, byte[] directory, string name, CancellationToken cancellationToken)
        {
            return connection.CallAsync(Link, new LINK3args { file = V3Xdr.Fh(file), link = V3Xdr.Dir(directory, name) }, static (v, w) => v.WriteTo(w), LINK3res.ReadFrom, "LINK " + name, cancellationToken);
        }

        /// <summary>READDIR.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Directory.</param>
        /// <param name="cookie">Cookie.</param>
        /// <param name="verifier">Cookie verifier.</param>
        /// <param name="count">Maximum reply size.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<READDIR3res> ReadDirAsync(V3ComplianceConnection connection, byte[] directory, ulong cookie, byte[] verifier, uint count, CancellationToken cancellationToken)
        {
            READDIR3args arguments = new READDIR3args
            {
                dir = V3Xdr.Fh(directory),
                cookie = V3Xdr.Cookie(cookie),
                cookieverf = new cookieverf3 { Value = verifier },
                count = V3Xdr.Count(count),
            };
            return connection.CallAsync(ReadDir, arguments, static (v, w) => v.WriteTo(w), READDIR3res.ReadFrom, "READDIR", cancellationToken);
        }

        /// <summary>READDIRPLUS.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="directory">Directory.</param>
        /// <param name="cookie">Cookie.</param>
        /// <param name="verifier">Cookie verifier.</param>
        /// <param name="dirCount">Maximum directory information size.</param>
        /// <param name="maxCount">Maximum reply size.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<READDIRPLUS3res> ReadDirPlusAsync(V3ComplianceConnection connection, byte[] directory, ulong cookie, byte[] verifier, uint dirCount, uint maxCount, CancellationToken cancellationToken)
        {
            READDIRPLUS3args arguments = new READDIRPLUS3args
            {
                dir = V3Xdr.Fh(directory),
                cookie = V3Xdr.Cookie(cookie),
                cookieverf = new cookieverf3 { Value = verifier },
                dircount = V3Xdr.Count(dirCount),
                maxcount = V3Xdr.Count(maxCount),
            };
            return connection.CallAsync(ReadDirPlus, arguments, static (v, w) => v.WriteTo(w), READDIRPLUS3res.ReadFrom, "READDIRPLUS", cancellationToken);
        }

        /// <summary>FSSTAT.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">Object.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<FSSTAT3res> FsStatAsync(V3ComplianceConnection connection, byte[] handle, CancellationToken cancellationToken)
        {
            return connection.CallAsync(FsStat, new FSSTAT3args { fsroot = V3Xdr.Fh(handle) }, static (v, w) => v.WriteTo(w), FSSTAT3res.ReadFrom, "FSSTAT", cancellationToken);
        }

        /// <summary>FSINFO.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">Object.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<FSINFO3res> FsInfoAsync(V3ComplianceConnection connection, byte[] handle, CancellationToken cancellationToken)
        {
            return connection.CallAsync(FsInfo, new FSINFO3args { fsroot = V3Xdr.Fh(handle) }, static (v, w) => v.WriteTo(w), FSINFO3res.ReadFrom, "FSINFO", cancellationToken);
        }

        /// <summary>PATHCONF.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">Object.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<PATHCONF3res> PathConfAsync(V3ComplianceConnection connection, byte[] handle, CancellationToken cancellationToken)
        {
            return connection.CallAsync(PathConf, new PATHCONF3args { @object = V3Xdr.Fh(handle) }, static (v, w) => v.WriteTo(w), PATHCONF3res.ReadFrom, "PATHCONF", cancellationToken);
        }

        /// <summary>COMMIT.</summary>
        /// <param name="connection">Connection.</param>
        /// <param name="handle">File.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<COMMIT3res> CommitAsync(V3ComplianceConnection connection, byte[] handle, ulong offset, uint count, CancellationToken cancellationToken)
        {
            COMMIT3args arguments = new COMMIT3args { file = V3Xdr.Fh(handle), offset = V3Xdr.Offset(offset), count = V3Xdr.Count(count) };
            return connection.CallAsync(Commit, arguments, static (v, w) => v.WriteTo(w), COMMIT3res.ReadFrom, "COMMIT", cancellationToken);
        }
    }
}
