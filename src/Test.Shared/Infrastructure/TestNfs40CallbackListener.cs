namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// An NFSv4.0 client callback service (RFC 7530 Section 16.33 and RFC 7531 NFS_CB program, version 1) on a loopback
    /// TCP port: answers CB_NULL, and CB_COMPOUND with CB_RECALL (NFS4_OK, or the status a test sets) and CB_GETATTR (the
    /// attributes a test registers, or NFS4ERR_BADHANDLE). Records every call. Thread safe.
    /// </summary>
    internal sealed class TestNfs40CallbackListener : IDisposable
    {
        /// <summary>The callback program number the listener answers, a transient program number (RFC 5531 Section 8.4).</summary>
        internal const uint Program = 0x40000123U;

        private static readonly Lazy<TestNfs40CallbackListener> _Shared = new Lazy<TestNfs40CallbackListener>(() => new TestNfs40CallbackListener(), LazyThreadSafetyMode.ExecutionAndPublication);

        private readonly TcpListener _Listener;
        private readonly CancellationTokenSource _Stop = new CancellationTokenSource();
        private readonly ConcurrentQueue<TestNfs40CallbackCall> _Calls = new ConcurrentQueue<TestNfs40CallbackCall>();
        private readonly ConcurrentDictionary<string, TestNfs40CallbackAttributes> _Attributes = new ConcurrentDictionary<string, TestNfs40CallbackAttributes>(StringComparer.Ordinal);
        private int _NullCount;
        private int _RecallStatus;
        private int _Silent;

        internal TestNfs40CallbackListener()
        {
            _Listener = new TcpListener(IPAddress.Loopback, 0);
            _Listener.Start();
            _ = AcceptLoopAsync();
        }

        /// <summary>
        /// Gets a listener shared by every in-process NFSv4.0 test, started on first use.
        /// </summary>
        internal static TestNfs40CallbackListener Shared => _Shared.Value;

        /// <summary>Gets the loopback port.</summary>
        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        /// <summary>Gets the RFC 5665 universal address of the listener, for netid "tcp".</summary>
        internal string UniversalAddress => "127.0.0.1." + (Port >> 8).ToString(CultureInfo.InvariantCulture) + "." + (Port & 0xFF).ToString(CultureInfo.InvariantCulture);

        /// <summary>Gets the number of CB_NULL calls answered.</summary>
        internal int NullCount => Volatile.Read(ref _NullCount);

        /// <summary>
        /// Gets or sets the status CB_RECALL answers with. Default NFS4_OK.
        /// </summary>
        internal nfsstat4 RecallStatus
        {
            get => (nfsstat4)Volatile.Read(ref _RecallStatus);
            set => Volatile.Write(ref _RecallStatus, (int)value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether CB_COMPOUND calls go unanswered (a client that stopped answering).
        /// CB_NULL is still answered.
        /// </summary>
        internal bool Silent
        {
            get => Volatile.Read(ref _Silent) == 1;
            set => Volatile.Write(ref _Silent, value ? 1 : 0);
        }

        /// <summary>
        /// Builds the SETCLIENTID callback for this listener.
        /// </summary>
        internal cb_client4 CreateCallback()
        {
            return new cb_client4
            {
                cb_program = Program,
                cb_location = new clientaddr4
                {
                    r_netid = "tcp",
                    r_addr = UniversalAddress,
                },
            };
        }

        /// <summary>
        /// Makes CB_GETATTR for the filehandle answer with this change and size.
        /// </summary>
        internal void SetAttributes(byte[] fileHandle, ulong change, ulong size)
        {
            _Attributes[Convert.ToHexString(fileHandle)] = new TestNfs40CallbackAttributes(change, size);
        }

        /// <summary>
        /// Returns the CB_COMPOUND operations received for the filehandle.
        /// </summary>
        internal IReadOnlyList<TestNfs40CallbackCall> CallsFor(byte[] fileHandle)
        {
            string key = Convert.ToHexString(fileHandle);
            List<TestNfs40CallbackCall> calls = new List<TestNfs40CallbackCall>();
            foreach (TestNfs40CallbackCall call in _Calls)
            {
                if (string.Equals(call.FileHandleKey, key, StringComparison.Ordinal))
                {
                    calls.Add(call);
                }
            }

            return calls;
        }

        /// <summary>
        /// Waits until a CB_RECALL for the filehandle arrives.
        /// </summary>
        internal async Task<TestNfs40CallbackCall?> WaitForRecallAsync(byte[] fileHandle, TimeSpan timeout, CancellationToken cancellationToken)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                foreach (TestNfs40CallbackCall call in CallsFor(fileHandle))
                {
                    if (call.Operation == nfs_cb_opnum4.OP_CB_RECALL)
                    {
                        return call;
                    }
                }

                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

            return null;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _Stop.Cancel();
            _Listener.Stop();
        }

        private async Task AcceptLoopAsync()
        {
            while (!_Stop.IsCancellationRequested)
            {
                TcpClient connection;
                try
                {
                    connection = await _Listener.AcceptTcpClientAsync(_Stop.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is OperationCanceledException || exception is SocketException || exception is ObjectDisposedException)
                {
                    return;
                }

                _ = ServeAsync(connection);
            }
        }

        private async Task ServeAsync(TcpClient connection)
        {
            using (connection)
            {
                RpcTcpTransport transport = new RpcTcpTransport(connection.GetStream());
                while (!_Stop.IsCancellationRequested)
                {
                    RpcMessageEnvelope call;
                    try
                    {
                        call = await transport.ReceiveAsync(_Stop.Token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException || exception is OperationCanceledException || exception is XdrDataException || exception is InvalidDataException || exception is ObjectDisposedException || exception is SocketException)
                    {
                        return;
                    }

                    call_body? body = call.Header.body?.cbody;
                    if (body is null)
                    {
                        continue;
                    }

                    RpcMessageEnvelope reply;
                    if (body.prog != Program || body.vers != 1U)
                    {
                        reply = RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.PROG_UNAVAIL);
                    }
                    else if (body.proc == 0U)
                    {
                        Interlocked.Increment(ref _NullCount);
                        reply = RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.SUCCESS);
                    }
                    else if (body.proc == 1U)
                    {
                        if (Silent)
                        {
                            continue;
                        }

                        reply = RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.SUCCESS, procedurePayload: AnswerCompound(call.ProcedurePayload));
                    }
                    else
                    {
                        reply = RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.PROC_UNAVAIL);
                    }

                    try
                    {
                        await transport.SendAsync(reply, _Stop.Token).ConfigureAwait(false);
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
                if (operation.argop == (uint)nfs_cb_opnum4.OP_CB_RECALL && operation.opcbrecall is not null)
                {
                    byte[] handle = operation.opcbrecall.fh?.Value ?? Array.Empty<byte>();
                    _Calls.Enqueue(new TestNfs40CallbackCall(nfs_cb_opnum4.OP_CB_RECALL, Convert.ToHexString(handle), operation.opcbrecall.stateid, arguments.callback_ident, arguments.minorversion));
                    status = RecallStatus;
                    results.Add(new nfs_cb_resop4 { resop = operation.argop, opcbrecall = new CB_RECALL4res { status = status } });
                }
                else if (operation.argop == (uint)nfs_cb_opnum4.OP_CB_GETATTR && operation.opcbgetattr is not null)
                {
                    string key = Convert.ToHexString(operation.opcbgetattr.fh?.Value ?? Array.Empty<byte>());
                    _Calls.Enqueue(new TestNfs40CallbackCall(nfs_cb_opnum4.OP_CB_GETATTR, key, null, arguments.callback_ident, arguments.minorversion));
                    if (_Attributes.TryGetValue(key, out TestNfs40CallbackAttributes? attributes))
                    {
                        XdrWriter values = new XdrWriter();
                        values.WriteUInt64(attributes.Change);
                        values.WriteUInt64(attributes.Size);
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
                                        attrmask = new bitmap4 { Value = new[] { (1U << (int)Nfs40Constants.FATTR4_CHANGE) | (1U << (int)Nfs40Constants.FATTR4_SIZE) } },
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
