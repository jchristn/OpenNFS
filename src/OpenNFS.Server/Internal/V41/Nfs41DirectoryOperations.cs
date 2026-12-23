namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// READDIR (RFC 8881 Section 18.23). Cookies are a stable 63-bit hash of the entry name and entries are
    /// returned in cookie order, so a listing resumed after concurrent creates or removes neither repeats nor
    /// skips the entries that were present throughout.
    /// </summary>
    internal sealed class Nfs41DirectoryOperations
    {
        private const ulong FirstUsableCookie = 3UL;
        private const uint ReplyFixedOverhead = 4U + 8U + 4U + 4U;
        private const uint EntryFixedOverhead = 4U + 8U + 4U;

        private readonly Nfs41OperationServices _Services;

        internal Nfs41DirectoryOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        internal static ulong CreateCookie(string name)
        {
            // FNV-1a over the UTF-8 name, folded to 63 bits and kept clear of the reserved cookies 0, 1 and 2.
            byte[] bytes = Encoding.UTF8.GetBytes(name);
            ulong hash = 14695981039346656037UL;
            for (int index = 0; index < bytes.Length; index++)
            {
                hash ^= bytes[index];
                hash = unchecked(hash * 1099511628211UL);
            }

            hash &= 0x7FFFFFFFFFFFFFFFUL;
            return hash < FirstUsableCookie ? hash + FirstUsableCookie : hash;
        }

        internal async Task<nfs_resop4> ReadDirectoryAsync(READDIR4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            Nfs41HandleResolution refreshed = await _Services.Handles.RefreshAsync(current, cancellationToken).ConfigureAwait(false);
            if (refreshed.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, refreshed.Status);
            }

            Nfs41ResolvedHandle directory = refreshed.Handle;
            if (directory.PathInfo.Kind != NfsPathKind.Directory)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_NOTDIR);
            }

            if (arguments?.cookie is null || arguments.cookieverf?.Value is null || arguments.maxcount is null || arguments.attr_request?.Value is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_BADXDR);
            }

            ulong cookie = arguments.cookie.Value;
            if (cookie == 1UL || cookie == 2UL)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_BAD_COOKIE);
            }

            // Without host paging the cookie verifier is always zero: cookies stay valid across directory changes.
            // With INfsDirectoryPaging the host owns the verifier and reports a stale one.
            bool paged = _Services.Host.HasDirectoryPaging;
            if (!paged && cookie != 0UL && !Nfs41StateManager.IsAllZero(arguments.cookieverf.Value))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_NOT_SAME);
            }

            List<int> requested = Nfs41AttributeEncoder.GetRequestedAttributeIds(arguments.attr_request);
            for (int index = 0; index < requested.Count; index++)
            {
                if (Nfs41AttributeEncoder.IsWriteOnlyAttribute(requested[index]))
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_INVAL);
                }
            }

            uint maximum = arguments.maxcount.Value;
            if (environment.Session is not null)
            {
                uint sessionLimit = environment.Session.ForeChannel.MaximumResponseSize;
                uint headroom = 512U;
                maximum = Math.Min(maximum, sessionLimit > headroom ? sessionLimit - headroom : sessionLimit);
            }

            if (maximum < ReplyFixedOverhead)
            {
                // RFC 8881 18.23.3: maxcount cannot hold even an empty READDIR4resok, so the reply would exceed it.
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_TOOSMALL);
            }

            List<Nfs41DirectoryCandidate> candidates;
            bool endOfDirectory = true;
            byte[] replyVerifier = new byte[8];
            try
            {
                if (paged)
                {
                    uint entryBudget = maximum > ReplyFixedOverhead ? maximum - ReplyFixedOverhead : 0U;
                    NfsReadDirectoryPageResponse page = await _Services.Host.ReadDirectoryPageAsync(
                        directory.Target.SourcePath,
                        cookie,
                        NfsDirectoryPagingSupport.ReadVerifier(arguments.cookieverf.Value),
                        entryBudget,
                        maximum,
                        cancellationToken).ConfigureAwait(false);
                    if (page.Status == NfsReadDirectoryPageStatus.StaleCookieVerifier)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_NOT_SAME);
                    }

                    if (page.Status != NfsReadDirectoryPageStatus.Ok)
                    {
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_BAD_COOKIE);
                    }

                    candidates = new List<Nfs41DirectoryCandidate>(page.Entries.Count);
                    for (int index = 0; index < page.Entries.Count; index++)
                    {
                        NfsDirectoryPageEntry pageEntry = page.Entries[index];
                        if (pageEntry.Cookie < NfsDirectoryPageEntry.MinimumCookie)
                        {
                            throw new InvalidOperationException("The file system returned a directory cookie below 3, which NFSv4 reserves.");
                        }

                        candidates.Add(new Nfs41DirectoryCandidate(pageEntry.Cookie, new NfsDirectoryEntryInfo(pageEntry.Name, pageEntry.PathInfo)));
                    }

                    endOfDirectory = page.EndOfDirectory;
                    replyVerifier = NfsDirectoryPagingSupport.WriteVerifier(page.CookieVerifier);
                }
                else
                {
                    IReadOnlyList<NfsDirectoryEntryInfo> listing = await _Services.Host.ReadDirectoryAsync(directory.Target.SourcePath, cancellationToken).ConfigureAwait(false);
                    candidates = new List<Nfs41DirectoryCandidate>(listing.Count);
                    for (int index = 0; index < listing.Count; index++)
                    {
                        ulong entryCookie = CreateCookie(listing[index].Name);
                        if (entryCookie > cookie)
                        {
                            candidates.Add(new Nfs41DirectoryCandidate(entryCookie, listing[index]));
                        }
                    }

                    candidates.Sort(static (left, right) => left.Cookie.CompareTo(right.Cookie));
                }
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
            }

            uint used = ReplyFixedOverhead;
            List<entry4> entries = new List<entry4>();
            bool eof = endOfDirectory;
            for (int index = 0; index < candidates.Count; index++)
            {
                Nfs41DirectoryCandidate candidate = candidates[index];
                NfsDirectoryEntryInfo info = candidate.Entry;
                Nfs41ResolvedHandle child = await _Services.Handles.CreateWithInfoAsync(
                    directory.Export,
                    new NfsFileHandleTarget(directory.Target.ExportPath, info.PathInfo.Path),
                    info.PathInfo,
                    cancellationToken).ConfigureAwait(false);
                Nfs41AttributeEncodeResult encoded = await Nfs41AttributeEncoder.EncodeDirectoryEntryAsync(
                    _Services.Host,
                    child,
                    arguments.attr_request,
                    environment.AttributeOptions,
                    cancellationToken).ConfigureAwait(false);
                if (encoded.Attributes is null)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, encoded.Status);
                }

                entry4 entry = new entry4
                {
                    cookie = new nfs_cookie4 { Value = candidate.Cookie },
                    name = Nfs41OperationSupport.CreateComponent(info.Name),
                    attrs = encoded.Attributes,
                };
                uint size = EntryFixedOverhead + MeasureName(entry) + MeasureAttributes(encoded.Attributes);
                if (used + size > maximum)
                {
                    if (entries.Count == 0)
                    {
                        // RFC 8881 18.23.3: if not even one entry fits in maxcount, NFS4ERR_TOOSMALL.
                        return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_TOOSMALL);
                    }

                    eof = false;
                    break;
                }

                used += size;
                entries.Add(entry);
            }

            entry4? head = null;
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                entries[index].nextentry = head;
                head = entries[index];
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_READDIR,
                opreaddir = new READDIR4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new READDIR4resok
                    {
                        cookieverf = new verifier4 { Value = replyVerifier },
                        reply = new dirlist4 { entries = head, eof = eof },
                    },
                },
            };
        }

        private static uint MeasureName(entry4 entry)
        {
            int length = entry.name?.Value?.Value?.Value?.Length ?? 0;
            return 4U + (uint)((length + 3) & ~3);
        }

        private static uint MeasureAttributes(fattr4 attributes)
        {
            XdrWriter writer = new XdrWriter();
            attributes.WriteTo(writer);
            return (uint)writer.Position;
        }
    }
}
