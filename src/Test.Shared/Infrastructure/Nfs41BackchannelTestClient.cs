namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// An NFSv4.1 wire-test client whose one TCP connection is also its backchannel (RFC 8881 Sections 2.10.3.1 and
    /// 18.36): a reader task answers the server's CB_NULL and CB_COMPOUND calls (CB_SEQUENCE, CB_RECALL, CB_GETATTR,
    /// CB_RECALL_ANY) while the test sends fore-channel COMPOUNDs.
    /// </summary>
    internal sealed class Nfs41BackchannelTestClient : IAsyncDisposable
    {
        internal const uint CallbackProgram = 0x40000321U;

        private readonly TcpClient _TcpClient;
        private readonly RpcTcpTransport _Transport;
        private readonly SemaphoreSlim _SendGate = new SemaphoreSlim(1, 1);
        private readonly ConcurrentDictionary<uint, TaskCompletionSource<RpcMessageEnvelope>> _Pending = new ConcurrentDictionary<uint, TaskCompletionSource<RpcMessageEnvelope>>();
        private readonly ConcurrentQueue<Nfs41BackchannelTestCall> _Calls = new ConcurrentQueue<Nfs41BackchannelTestCall>();
        private readonly ConcurrentDictionary<string, ulong[]> _Attributes = new ConcurrentDictionary<string, ulong[]>(StringComparer.Ordinal);
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly Task _Reader;
        private int _NextXid = 1;
        private int _NullCount;
        private uint _Sequence;
        private uint _LastCallbackSequence;

        private Nfs41BackchannelTestClient(TcpClient tcpClient)
        {
            _TcpClient = tcpClient;
            _Transport = new RpcTcpTransport(tcpClient.GetStream());
            _Reader = Task.Run(ReadLoopAsync);
        }

        internal ulong ClientId { get; private set; }

        /// <summary>Gets or sets the COMPOUND minor version: 1 (the default) or 2 (RFC 7862).</summary>
        internal uint MinorVersion { get; set; } = 1U;

        internal byte[] SessionId { get; private set; } = Array.Empty<byte>();

        /// <summary>Gets or sets the status CB_RECALL answers with.</summary>
        internal nfsstat4 RecallStatus { get; set; } = nfsstat4.NFS4_OK;

        /// <summary>Gets or sets a value indicating whether callbacks, CB_NULL included, get no answer at all.</summary>
        internal bool Silent { get; set; }

        /// <summary>Gets the number of CB_NULL calls answered.</summary>
        internal int NullCount => Volatile.Read(ref _NullCount);

        /// <summary>Gets the callback operations received so far.</summary>
        internal IReadOnlyCollection<Nfs41BackchannelTestCall> Calls => _Calls.ToArray();

        /// <summary>Gets the last CB_SEQUENCE sequenceid received.</summary>
        internal uint LastCallbackSequence => Volatile.Read(ref _LastCallbackSequence);

        internal static async Task<Nfs41BackchannelTestClient> ConnectAsync(int port, CancellationToken cancellationToken)
        {
            TcpClient tcpClient = new TcpClient();
            try
            {
                await tcpClient.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                tcpClient.Dispose();
                throw;
            }

            return new Nfs41BackchannelTestClient(tcpClient);
        }

        /// <summary>
        /// EXCHANGE_ID, CREATE_SESSION with CREATE_SESSION4_FLAG_CONN_BACK_CHAN and the callback program, and
        /// RECLAIM_COMPLETE. With <paramref name="waitForProbe"/>, waits for the server's CB_NULL on the backchannel.
        /// </summary>
        internal Task EstablishAsync(string ownerName, bool backchannel, bool waitForProbe, CancellationToken cancellationToken)
        {
            return EstablishAsync(ownerName, Guid.NewGuid().ToByteArray().AsSpan(0, 8).ToArray(), backchannel, waitForProbe, true, cancellationToken);
        }

        /// <summary>
        /// As <see cref="EstablishAsync(string, bool, bool, CancellationToken)"/> with a given verifier, so a client can
        /// come back after a server restart as the same client, and RECLAIM_COMPLETE only when asked.
        /// </summary>
        internal async Task EstablishAsync(string ownerName, byte[] verifier, bool backchannel, bool waitForProbe, bool reclaimComplete, CancellationToken cancellationToken)
        {
            COMPOUND4res exchanged = await SendAsync(new[] { Nfs41WireOps.ExchangeId(Encoding.UTF8.GetBytes(ownerName), verifier, 0U) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(exchanged, 0, nfsstat4.NFS4_OK, "EXCHANGE_ID");
            EXCHANGE_ID4resok exchange = exchanged.resarray![0].opexchange_id!.eir_resok4!;
            ClientId = exchange.eir_clientid!.Value;
            nfs_argop4 create = Nfs41WireOps.CreateSession(ClientId, exchange.eir_sequenceid!.Value, backchannel ? (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_BACK_CHAN : 0U);
            create.opcreate_session!.csa_cb_program = CallbackProgram;
            create.opcreate_session.csa_sec_parms = new[]
            {
                new callback_sec_parms4
                {
                    cb_secflavor = 1U,
                    cbsp_sys_cred = new authsys_parms { stamp = 7U, machinename = "nfs41-backchannel-test", uid = 0U, gid = 0U, gids = Array.Empty<uint>() },
                },
            };
            int probesBefore = NullCount;
            COMPOUND4res created = await SendAsync(new[] { create }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Status(created, 0, nfsstat4.NFS4_OK, "CREATE_SESSION");
            CREATE_SESSION4resok session = created.resarray![0].opcreate_session!.csr_resok4!;
            SessionId = session.csr_sessionid!.Value!;
            _Sequence = 0U;
            Nfs41WireAssert.True(
                !backchannel || (session.csr_flags & (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_BACK_CHAN) != 0U,
                "CREATE_SESSION binds the connection to the backchannel (RFC 8881 18.36.4).");
            if (reclaimComplete)
            {
                COMPOUND4res reclaimed = await SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
                Nfs41WireAssert.Compound(reclaimed, nfsstat4.NFS4_OK, "RECLAIM_COMPLETE");
            }

            if (backchannel && waitForProbe)
            {
                await WaitForAsync(() => NullCount > probesBefore, TimeSpan.FromSeconds(10), "the server's CB_NULL probe of the backchannel", cancellationToken).ConfigureAwait(false);

                // The server records the reply after it arrives; one more round trip orders that before the next OPEN.
                await SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>Registers the change and size CB_GETATTR answers with for a filehandle.</summary>
        internal void SetAttributes(byte[] fileHandle, ulong change, ulong size)
        {
            _Attributes[Convert.ToHexString(fileHandle)] = new[] { change, size };
        }

        /// <summary>Returns the callbacks received for a filehandle (all of them for CB_RECALL_ANY).</summary>
        internal IReadOnlyList<Nfs41BackchannelTestCall> CallsOf(nfs_cb_opnum4 operation)
        {
            List<Nfs41BackchannelTestCall> calls = new List<Nfs41BackchannelTestCall>();
            foreach (Nfs41BackchannelTestCall call in _Calls)
            {
                if (call.Operation == operation)
                {
                    calls.Add(call);
                }
            }

            return calls;
        }

        internal async Task WaitForAsync(Func<bool> condition, TimeSpan timeout, string what, CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
            while (!condition())
            {
                if (DateTimeOffset.UtcNow > deadline)
                {
                    throw new TimeoutException("Timed out waiting for " + what + ".");
                }

                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            }
        }

        internal nfs_argop4 NextSequence()
        {
            _Sequence++;
            return Nfs41WireOps.Sequence(SessionId, 0U, _Sequence, false);
        }

        internal async Task<COMPOUND4res> SendInSessionAsync(CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            List<nfs_argop4> list = new List<nfs_argop4> { NextSequence() };
            list.AddRange(operations);
            return await SendAsync(list, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<COMPOUND4res> SendAsync(IReadOnlyList<nfs_argop4> operations, CancellationToken cancellationToken)
        {
            COMPOUND4args arguments = new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("backchannel") } },
                minorversion = MinorVersion,
                argarray = new List<nfs_argop4>(operations).ToArray(),
            };
            XdrWriter writer = new XdrWriter();
            arguments.WriteTo(writer);
            uint xid = (uint)Interlocked.Increment(ref _NextXid);
            TaskCompletionSource<RpcMessageEnvelope> completion = new TaskCompletionSource<RpcMessageEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
            _Pending[xid] = completion;
            RpcMessageEnvelope request = RpcMessageFactory.CreateCall(
                xid: xid,
                program: (uint)NFS4_PROGRAM_Program.Program,
                version: (uint)NFS4_PROGRAM_Program.Version_NFS_V4,
                procedure: (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND,
                credential: RpcAuthenticationCodec.CreateSystem(new authsys_parms { stamp = 1U, machinename = "nfs41-backchannel-test", uid = 0U, gid = 0U, gids = Array.Empty<uint>() }),
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: writer.ToArray());
            await SendRecordAsync(request, cancellationToken).ConfigureAwait(false);
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            RpcMessageEnvelope reply = await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            if (reply.Header.body?.rbody?.areply?.reply_data?.stat != accept_stat.SUCCESS)
            {
                throw new InvalidOperationException("The server did not accept the COMPOUND call.");
            }

            return COMPOUND4res.ReadFrom(new XdrReader(reply.ProcedurePayload));
        }

        public async ValueTask DisposeAsync()
        {
            _Stop.Cancel();
            _TcpClient.Dispose();
            try
            {
                await _Reader.ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException || exception is IOException || exception is ObjectDisposedException)
            {
                // Closed.
            }

            _Stop.Dispose();
            _SendGate.Dispose();
        }

        private async Task SendRecordAsync(RpcMessageEnvelope message, CancellationToken cancellationToken)
        {
            await _SendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _Transport.SendAsync(message, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _SendGate.Release();
            }
        }

        private async Task ReadLoopAsync()
        {
            while (!_Stop.IsCancellationRequested)
            {
                RpcMessageEnvelope message;
                try
                {
                    message = await _Transport.ReceiveAsync(_Stop.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException || exception is OperationCanceledException || exception is XdrDataException || exception is InvalidDataException || exception is ObjectDisposedException || exception is SocketException)
                {
                    foreach (TaskCompletionSource<RpcMessageEnvelope> pending in _Pending.Values)
                    {
                        pending.TrySetException(new IOException("The connection closed."));
                    }

                    return;
                }

                call_body? call = message.Header.body?.cbody;
                if (call is null)
                {
                    if (_Pending.TryRemove(message.Header.xid, out TaskCompletionSource<RpcMessageEnvelope>? completion))
                    {
                        completion.TrySetResult(message);
                    }

                    continue;
                }

                RpcMessageEnvelope? reply;
                if (Silent)
                {
                    reply = null;
                }
                else if (call.prog != CallbackProgram || call.vers != 1U)
                {
                    reply = RpcMessageFactory.CreateAcceptedReply(message.Header.xid, accept_stat.PROG_UNAVAIL);
                }
                else if (call.proc == 0U)
                {
                    Interlocked.Increment(ref _NullCount);
                    reply = RpcMessageFactory.CreateAcceptedReply(message.Header.xid, accept_stat.SUCCESS);
                }
                else if (call.proc == 1U)
                {
                    reply = RpcMessageFactory.CreateAcceptedReply(message.Header.xid, accept_stat.SUCCESS, procedurePayload: AnswerCompound(message.ProcedurePayload));
                }
                else
                {
                    reply = RpcMessageFactory.CreateAcceptedReply(message.Header.xid, accept_stat.PROC_UNAVAIL);
                }

                if (reply is not null)
                {
                    try
                    {
                        await SendRecordAsync(reply, _Stop.Token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException || exception is OperationCanceledException || exception is ObjectDisposedException || exception is SocketException)
                    {
                        return;
                    }
                }
            }
        }

        private byte[] AnswerCompound(ReadOnlyMemory<byte> payload)
        {
            CB_COMPOUND4args arguments = CB_COMPOUND4args.ReadFrom(new XdrReader(payload));
            nfs_cb_argop4[] operations = arguments.argarray ?? Array.Empty<nfs_cb_argop4>();
            List<nfs_cb_resop4> results = new List<nfs_cb_resop4>();
            nfsstat4 status = nfsstat4.NFS4_OK;
            for (int index = 0; index < operations.Length && status == nfsstat4.NFS4_OK; index++)
            {
                nfs_cb_argop4 operation = operations[index];
                if (operation.argop == (uint)nfs_cb_opnum4.OP_CB_SEQUENCE && operation.opcbsequence is CB_SEQUENCE4args sequence)
                {
                    uint sequenceId = sequence.csa_sequenceid?.Value ?? 0U;
                    Volatile.Write(ref _LastCallbackSequence, sequenceId);
                    _Calls.Enqueue(new Nfs41BackchannelTestCall(nfs_cb_opnum4.OP_CB_SEQUENCE, string.Empty, null, sequenceId, arguments.minorversion, null));
                    results.Add(new nfs_cb_resop4
                    {
                        resop = operation.argop,
                        opcbsequence = new CB_SEQUENCE4res
                        {
                            csr_status = nfsstat4.NFS4_OK,
                            csr_resok4 = new CB_SEQUENCE4resok
                            {
                                csr_sessionid = sequence.csa_sessionid,
                                csr_sequenceid = sequence.csa_sequenceid,
                                csr_slotid = sequence.csa_slotid,
                                csr_highest_slotid = new slotid4 { Value = 0U },
                                csr_target_highest_slotid = new slotid4 { Value = 0U },
                            },
                        },
                    });
                }
                else if (operation.argop == (uint)nfs_cb_opnum4.OP_CB_RECALL && operation.opcbrecall is not null)
                {
                    string handle = Convert.ToHexString(operation.opcbrecall.fh?.Value ?? Array.Empty<byte>());
                    _Calls.Enqueue(new Nfs41BackchannelTestCall(nfs_cb_opnum4.OP_CB_RECALL, handle, operation.opcbrecall.stateid, 0U, arguments.minorversion, null));
                    status = RecallStatus;
                    results.Add(new nfs_cb_resop4 { resop = operation.argop, opcbrecall = new CB_RECALL4res { status = status } });
                }
                else if (operation.argop == (uint)nfs_cb_opnum4.OP_CB_RECALL_ANY && operation.opcbrecall_any is not null)
                {
                    _Calls.Enqueue(new Nfs41BackchannelTestCall(nfs_cb_opnum4.OP_CB_RECALL_ANY, string.Empty, null, operation.opcbrecall_any.craa_objects_to_keep, arguments.minorversion, operation.opcbrecall_any.craa_type_mask?.Value));
                    results.Add(new nfs_cb_resop4 { resop = operation.argop, opcbrecall_any = new CB_RECALL_ANY4res { crar_status = nfsstat4.NFS4_OK } });
                }
                else if (operation.argop == (uint)nfs_cb_opnum4.OP_CB_GETATTR && operation.opcbgetattr is not null)
                {
                    string key = Convert.ToHexString(operation.opcbgetattr.fh?.Value ?? Array.Empty<byte>());
                    _Calls.Enqueue(new Nfs41BackchannelTestCall(nfs_cb_opnum4.OP_CB_GETATTR, key, null, 0U, arguments.minorversion, operation.opcbgetattr.attr_request?.Value));
                    if (_Attributes.TryGetValue(key, out ulong[]? attributes))
                    {
                        XdrWriter values = new XdrWriter();
                        values.WriteUInt64(attributes[0]);
                        values.WriteUInt64(attributes[1]);
                        results.Add(new nfs_cb_resop4
                        {
                            resop = operation.argop,
                            opcbgetattr = new CB_GETATTR4res
                            {
                                status = nfsstat4.NFS4_OK,
                                resok4 = new CB_GETATTR4resok
                                {
                                    obj_attributes = new fattr4
                                    {
                                        attrmask = new bitmap4 { Value = new[] { (1U << (int)Nfs41Constants.FATTR4_CHANGE) | (1U << (int)Nfs41Constants.FATTR4_SIZE) } },
                                        attr_vals = new attrlist4 { Value = values.ToArray() },
                                    },
                                },
                            },
                        });
                    }
                    else
                    {
                        status = nfsstat4.NFS4ERR_BADHANDLE;
                        results.Add(new nfs_cb_resop4 { resop = operation.argop, opcbgetattr = new CB_GETATTR4res { status = status } });
                    }
                }
                else
                {
                    status = nfsstat4.NFS4ERR_OP_ILLEGAL;
                    results.Add(new nfs_cb_resop4 { resop = (uint)nfs_cb_opnum4.OP_CB_ILLEGAL, opcbillegal = new CB_ILLEGAL4res { status = status } });
                }
            }

            CB_COMPOUND4res result = new CB_COMPOUND4res
            {
                status = status,
                tag = arguments.tag ?? new utf8str_cs { Value = new utf8string { Value = Array.Empty<byte>() } },
                resarray = results.ToArray(),
            };
            XdrWriter writer = new XdrWriter();
            result.WriteTo(writer);
            return writer.ToArray();
        }
    }
}
