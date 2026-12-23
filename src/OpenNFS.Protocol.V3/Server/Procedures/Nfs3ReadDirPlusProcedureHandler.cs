namespace OpenNFS.Protocol.V3.Server.Procedures
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    internal sealed class Nfs3ReadDirPlusProcedureHandler : Nfs3ProcedureHandlerBase<READDIRPLUS3args, READDIRPLUS3res>
    {
        private readonly OpenNfsServer _server;

        internal Nfs3ReadDirPlusProcedureHandler(OpenNfsServer server)
            : base((uint)NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_READDIRPLUS, READDIRPLUS3args.ReadFrom)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
        }

        protected override async Task<READDIRPLUS3res> HandleCoreAsync(READDIRPLUS3args arguments, CancellationToken cancellationToken)
        {
            Nfs3ObjectResolution directoryResolution =
                await Nfs3MetadataResolver.ResolveAsync(_server, arguments.dir, cancellationToken).ConfigureAwait(false);

            if (directoryResolution.Status != nfsstat3.NFS3_OK)
            {
                return new READDIRPLUS3res
                {
                    status = directoryResolution.Status,
                    resfail = new READDIRPLUS3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            if (directoryResolution.PathInfo!.Kind != NfsPathKind.Directory)
            {
                return new READDIRPLUS3res
                {
                    status = nfsstat3.NFS3ERR_NOTDIR,
                    resfail = new READDIRPLUS3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            if (_server.Settings.InstrumentedDirectoryPaging is not null)
            {
                return await ReadPageAsync(arguments, directoryResolution, cancellationToken).ConfigureAwait(false);
            }

            NfsReadDirectoryResponse directoryResponse =
                await _server.Settings.InstrumentedFileSystem.ReadDirectoryAsync(
                    new NfsReadDirectoryRequest(
                        directoryResolution.Target!.SourcePath,
                        cancellationToken)).ConfigureAwait(false);

            IReadOnlyList<NfsDirectoryEntryInfo> directoryEntries = directoryResponse.Entries;
            byte[] currentVerifier = Nfs3DirectoryListingSupport.CreateCookieVerifier(
                directoryResolution.Target.SourcePath,
                directoryEntries);
            ulong requestedCookie = Nfs3DirectoryListingSupport.ReadCookie(arguments.cookie);
            byte[] suppliedVerifier = Nfs3DirectoryListingSupport.ReadCookieVerifier(arguments.cookieverf);

            if (!Nfs3DirectoryListingSupport.IsCookieValid(
                requestedCookie,
                suppliedVerifier,
                currentVerifier,
                directoryEntries.Count))
            {
                return new READDIRPLUS3res
                {
                    status = nfsstat3.NFS3ERR_BAD_COOKIE,
                    resfail = new READDIRPLUS3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            uint directoryInformationBudget = arguments.dircount?.Value?.Value ?? 0U;
            // RFC 1813 3.3.17: maxcount bounds the READDIRPLUS3resok; the server may return less, so it is also held to
            // the server's own transfer maximum.
            uint maximumCount = Math.Min(arguments.maxcount?.Value?.Value ?? 0U, (uint)_server.Settings.MaximumIoSize);
            READDIRPLUS3res emptyResult = CreateSuccessResult(
                directoryResolution.PostOperationAttributes,
                currentVerifier,
                new List<entryplus3>(),
                eof: requestedCookie >= (ulong)directoryEntries.Count);

            if (directoryInformationBudget < Nfs3DirectoryListingSupport.MeasureDirectoryInformationLength(
                    new dirlist3
                    {
                        entries = new entry3list(),
                        eof = requestedCookie >= (ulong)directoryEntries.Count,
                    })
                || maximumCount < Nfs3DirectoryListingSupport.MeasureReadDirectoryPlusLength(emptyResult))
            {
                return new READDIRPLUS3res
                {
                    status = nfsstat3.NFS3ERR_TOOSMALL,
                    resfail = new READDIRPLUS3resfail
                    {
                        dir_attributes = directoryResolution.PostOperationAttributes,
                    },
                };
            }

            // Each entry is measured once and added to running totals for dircount (directory information only) and
            // maxcount (the whole READDIRPLUS3resok), so the cost is linear in the entries returned.
            List<entryplus3> selectedEntries = new List<entryplus3>();
            long directoryInformationLength = Nfs3DirectoryListingSupport.MeasureDirectoryInformationLength(
                new dirlist3
                {
                    entries = new entry3list(),
                    eof = requestedCookie >= (ulong)directoryEntries.Count,
                });
            long encodedLength = Nfs3DirectoryListingSupport.MeasureReadDirectoryPlusLength(emptyResult);
            bool eof = true;
            int startIndex = checked((int)requestedCookie);

            for (int index = startIndex; index < directoryEntries.Count; index++)
            {
                NfsDirectoryEntryInfo directoryEntry = directoryEntries[index];
                NfsFileHandleTarget childTarget = new NfsFileHandleTarget(
                    directoryResolution.Target.ExportPath,
                    directoryEntry.PathInfo.Path,
                    directoryEntry.PathInfo.Identity);
                entry3 directoryInformationEntry = new entry3
                {
                    fileid = Nfs3MetadataResolver.CreateFileId(childTarget, directoryEntry.PathInfo),
                    name = new filename3
                    {
                        Value = directoryEntry.Name,
                    },
                    cookie = new cookie3
                    {
                        Value = Nfs3MetadataResolver.CreateUInt64((ulong)(index + 1)),
                    },
                };

                long directoryInformationEntryLength = Nfs3DirectoryListingSupport.MeasureEntryLength(directoryInformationEntry);
                if (directoryInformationLength + directoryInformationEntryLength > directoryInformationBudget)
                {
                    eof = false;
                    if (selectedEntries.Count == 0)
                    {
                        return CreateFailure(nfsstat3.NFS3ERR_TOOSMALL, directoryResolution);
                    }

                    break;
                }

                post_op_attr nameAttributes = new post_op_attr
                {
                    attributes_follow = false,
                };
                post_op_fh3 nameHandle = new post_op_fh3
                {
                    handle_follows = false,
                };

                if (directoryEntry.PathInfo.Kind != NfsPathKind.Other)
                {
                    fattr3 attributes = Nfs3MetadataResolver.CreateAttributes(childTarget, directoryEntry.PathInfo);
                    nameAttributes = new post_op_attr
                    {
                        attributes_follow = true,
                        attributes = attributes,
                    };

                    NfsFileHandle childFileHandle =
                        await _server.CreateFileHandleAsync(childTarget, cancellationToken).ConfigureAwait(false);
                    nameHandle = new post_op_fh3
                    {
                        handle_follows = true,
                        handle = new nfs_fh3
                        {
                            data = childFileHandle.ToArray(),
                        },
                    };
                }

                entryplus3 entry = new entryplus3
                {
                    fileid = directoryInformationEntry.fileid,
                    name = directoryInformationEntry.name,
                    cookie = directoryInformationEntry.cookie,
                    name_attributes = nameAttributes,
                    name_handle = nameHandle,
                };

                long entryLength = Nfs3DirectoryListingSupport.MeasureEntryPlusLength(entry);
                if (encodedLength + entryLength > maximumCount)
                {
                    eof = false;
                    if (selectedEntries.Count == 0)
                    {
                        // RFC 1813 3.3.17: NFS3ERR_TOOSMALL when not even one entry fits.
                        return CreateFailure(nfsstat3.NFS3ERR_TOOSMALL, directoryResolution);
                    }

                    break;
                }

                directoryInformationLength += directoryInformationEntryLength;
                encodedLength += entryLength;
                selectedEntries.Add(entry);
            }

            if (requestedCookie >= (ulong)directoryEntries.Count)
            {
                eof = true;
            }

            return CreateSuccessResult(directoryResolution.PostOperationAttributes, currentVerifier, selectedEntries, eof);
        }

        private async Task<READDIRPLUS3res> ReadPageAsync(
            READDIRPLUS3args arguments,
            Nfs3ObjectResolution directoryResolution,
            CancellationToken cancellationToken)
        {
            // RFC 1813 3.3.17: dircount bounds the directory information (entry3 portion), maxcount the whole reply.
            uint directoryInformationBudget = arguments.dircount?.Value?.Value ?? 0U;
            // RFC 1813 3.3.17: maxcount bounds the READDIRPLUS3resok; the server may return less, so it is also held to
            // the server's own transfer maximum.
            uint maximumCount = Math.Min(arguments.maxcount?.Value?.Value ?? 0U, (uint)_server.Settings.MaximumIoSize);
            ulong requestedCookie = Nfs3DirectoryListingSupport.ReadCookie(arguments.cookie);
            ulong suppliedVerifier = NfsDirectoryPagingSupport.ReadVerifier(
                Nfs3DirectoryListingSupport.ReadCookieVerifier(arguments.cookieverf));
            NfsReadDirectoryPageResponse page = await NfsDirectoryPagingSupport.ReadPageAsync(
                _server.Settings.InstrumentedDirectoryPaging!,
                directoryResolution.Target!.SourcePath,
                requestedCookie,
                suppliedVerifier,
                Math.Min(directoryInformationBudget, maximumCount),
                maximumCount,
                cancellationToken).ConfigureAwait(false);
            if (page.Status != NfsReadDirectoryPageStatus.Ok)
            {
                return CreateFailure(nfsstat3.NFS3ERR_BAD_COOKIE, directoryResolution);
            }

            byte[] currentVerifier = NfsDirectoryPagingSupport.WriteVerifier(page.CookieVerifier);
            int emptyDirectoryInformationLength = Nfs3DirectoryListingSupport.MeasureDirectoryInformationLength(
                new dirlist3
                {
                    entries = new entry3list(),
                    eof = page.EndOfDirectory,
                });
            int emptyLength = Nfs3DirectoryListingSupport.MeasureReadDirectoryPlusLength(
                CreateSuccessResult(directoryResolution.PostOperationAttributes, currentVerifier, new List<entryplus3>(), page.EndOfDirectory));
            if (directoryInformationBudget < emptyDirectoryInformationLength || maximumCount < emptyLength)
            {
                return CreateFailure(nfsstat3.NFS3ERR_TOOSMALL, directoryResolution);
            }

            List<entryplus3> selectedEntries = new List<entryplus3>();
            long directoryInformationLength = emptyDirectoryInformationLength;
            long encodedLength = emptyLength;
            for (int index = 0; index < page.Entries.Count; index++)
            {
                NfsDirectoryPageEntry pageEntry = page.Entries[index];
                NfsFileHandleTarget childTarget = new NfsFileHandleTarget(
                    directoryResolution.Target.ExportPath,
                    pageEntry.PathInfo.Path,
                    pageEntry.PathInfo.Identity);
                entry3 directoryInformationEntry = new entry3
                {
                    fileid = Nfs3MetadataResolver.CreateFileId(childTarget, pageEntry.PathInfo),
                    name = new filename3
                    {
                        Value = pageEntry.Name,
                    },
                    cookie = new cookie3
                    {
                        Value = Nfs3MetadataResolver.CreateUInt64(pageEntry.Cookie),
                    },
                };

                post_op_attr nameAttributes = new post_op_attr
                {
                    attributes_follow = false,
                };
                post_op_fh3 nameHandle = new post_op_fh3
                {
                    handle_follows = false,
                };
                if (pageEntry.PathInfo.Kind != NfsPathKind.Other)
                {
                    nameAttributes = new post_op_attr
                    {
                        attributes_follow = true,
                        attributes = Nfs3MetadataResolver.CreateAttributes(childTarget, pageEntry.PathInfo),
                    };
                    NfsFileHandle childFileHandle =
                        await _server.CreateFileHandleAsync(childTarget, cancellationToken).ConfigureAwait(false);
                    nameHandle = new post_op_fh3
                    {
                        handle_follows = true,
                        handle = new nfs_fh3
                        {
                            data = childFileHandle.ToArray(),
                        },
                    };
                }

                entryplus3 entry = new entryplus3
                {
                    fileid = directoryInformationEntry.fileid,
                    name = directoryInformationEntry.name,
                    cookie = directoryInformationEntry.cookie,
                    name_attributes = nameAttributes,
                    name_handle = nameHandle,
                };

                long directoryInformationEntryLength = Nfs3DirectoryListingSupport.MeasureEntryLength(directoryInformationEntry);
                long entryLength = Nfs3DirectoryListingSupport.MeasureEntryPlusLength(entry);
                if (directoryInformationLength + directoryInformationEntryLength > directoryInformationBudget
                    || encodedLength + entryLength > maximumCount)
                {
                    break;
                }

                directoryInformationLength += directoryInformationEntryLength;
                encodedLength += entryLength;
                selectedEntries.Add(entry);
            }

            if (selectedEntries.Count == 0 && page.Entries.Count > 0)
            {
                return CreateFailure(nfsstat3.NFS3ERR_TOOSMALL, directoryResolution);
            }

            if (selectedEntries.Count == 0 && !page.EndOfDirectory)
            {
                // A page with no entries that is not the end would make the client loop forever.
                return CreateFailure(nfsstat3.NFS3ERR_SERVERFAULT, directoryResolution);
            }

            bool eof = page.EndOfDirectory && selectedEntries.Count == page.Entries.Count;
            return CreateSuccessResult(directoryResolution.PostOperationAttributes, currentVerifier, selectedEntries, eof);
        }

        private static READDIRPLUS3res CreateFailure(nfsstat3 status, Nfs3ObjectResolution directoryResolution)
        {
            return new READDIRPLUS3res
            {
                status = status,
                resfail = new READDIRPLUS3resfail
                {
                    dir_attributes = directoryResolution.PostOperationAttributes,
                },
            };
        }

        protected override void WriteResult(READDIRPLUS3res result, XdrWriter writer)
        {
            result.WriteTo(writer);
        }

        private static READDIRPLUS3res CreateSuccessResult(
            post_op_attr directoryAttributes,
            byte[] cookieVerifier,
            IReadOnlyList<entryplus3> entries,
            bool eof)
        {
            return new READDIRPLUS3res
            {
                status = nfsstat3.NFS3_OK,
                resok = new READDIRPLUS3resok
                {
                    dir_attributes = directoryAttributes,
                    cookieverf = new cookieverf3
                    {
                        Value = cookieVerifier,
                    },
                    reply = new dirlistplus3
                    {
                        entries = Nfs3DirectoryListingSupport.BuildEntryPlusList(entries),
                        eof = eof,
                    },
                },
            };
        }
    }
}
