namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// Suites for the PROXY protocol on the TCP listeners: whose address the host sees, and which connections are closed.
    /// </summary>
    public static class ProxyProtocolSuites
    {
        private const string SuiteId = "ProxyProtocolSuites";
        private static readonly byte[] _Signature = new byte[] { 0x0D, 0x0A, 0x0D, 0x0A, 0x00, 0x0D, 0x0A, 0x51, 0x55, 0x49, 0x54, 0x0A };

        /// <summary>
        /// Creates the PROXY protocol suite catalog.
        /// </summary>
        /// <returns>The suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                Case("HeadersNameTheClient", "Version 1 and 2 headers over IPv4 and IPv6 give the host the client's and the server's address; UNKNOWN, LOCAL and other families the proxy's", HeadersNameTheClientAsync),
                Case("BadHeadersClose", "A malformed, truncated, oversized, missing or late header closes the connection of a trusted proxy", BadHeadersCloseAsync),
                Case("MissingHeaderAllowed", "AllowMissingHeader serves a trusted peer that sends none", MissingHeaderAllowedAsync),
                Case("UntrustedPeerCannotPose", "A header from an untrusted peer closes the connection, and without one it is served under its own address", UntrustedPeerCannotPoseAsync),
                Case("EveryListenerReadsHeaders", "MOUNT, NFSv4.0, NFSv4.1 and rpcbind read the header too", EveryListenerReadsHeadersAsync),
                Case("OptionsAreValidated", "The header timeout is validated and no one is trusted by default", OptionsAreValidatedAsync),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "LinuxClientsThroughHaproxy",
                    displayName: "Linux kernel NFSv3, NFSv4.0 and NFSv4.1 clients work through haproxy with send-proxy and send-proxy-v2, and the host sees their addresses",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: DockerInteropEnvironmentProbe.Current.SkipReason,
                    executeAsync: LinuxClientsThroughHaproxyAsync),
            };
            return new TestSuiteDescriptor(suiteId: SuiteId, displayName: "PROXY Protocol", cases: cases);
        }

        private static TestCaseDescriptor Case(string id, string name, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: id,
                displayName: name,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: body);
        }

        private static byte[] Version2(byte command, byte family, byte[] body)
        {
            return _Signature.Concat(new byte[] { command, family, (byte)(body.Length >> 8), (byte)body.Length }).Concat(body).ToArray();
        }

        private static byte[] Addresses(string source, string destination, ushort sourcePort, ushort destinationPort)
        {
            return IPAddress.Parse(source).GetAddressBytes()
                .Concat(IPAddress.Parse(destination).GetAddressBytes())
                .Concat(new byte[] { (byte)(sourcePort >> 8), (byte)sourcePort, (byte)(destinationPort >> 8), (byte)destinationPort })
                .ToArray();
        }

        private static byte[] Version1(string line)
        {
            return Encoding.ASCII.GetBytes(line + "\r\n");
        }

        private static async Task<OpenNfsServerApplication> StartAsync(HostHooksFixture fixture, CancellationToken cancellationToken)
        {
            OpenNfsServerApplication application = new OpenNfsServerApplication(
                fixture.Server,
                new OpenNfsServerApplicationOptions
                {
                    ListenerAddress = "127.0.0.1",
                    EnableNfsV3 = true,
                    EnableNfs40 = true,
                    EnableNfs41 = true,
                    EnableRpcBind = true,
                    RpcBindPort = 0,
                    MountPort = 0,
                    NfsPort = 0,
                    Nfs40Port = 0,
                    Nfs41Port = 0,
                });
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
            return application;
        }

        private static Task<HostHooksFixture> CreateAsync(string trusted, CancellationToken cancellationToken, bool allowMissing = false, TimeSpan? timeout = null)
        {
            return HostHooksFixture.CreateAsync(
                cancellationToken,
                builder => builder.UseProxyProtocol(new RpcProxyProtocolOptions
                {
                    TrustedNetworks = new[] { IPNetwork.Parse(trusted) },
                    AllowMissingHeader = allowMissing,
                    HeaderTimeout = timeout ?? RpcProxyProtocolOptions.DefaultHeaderTimeout,
                }));
        }

        /// <summary>Sends a prefix and an NFSv3 ACCESS call, and returns the caller the host saw, or null when the connection closed.</summary>
        private static async Task<NfsCallerContext?> AccessAsync(HostHooksFixture fixture, int port, byte[][] prefix, CancellationToken cancellationToken)
        {
            await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(fixture.File.ToArray());
            writer.WriteUInt32(1U);
            byte[] call = HardeningRawSocket.Frame(RpcMessageCodec.Encode(NfsV3FoundationSuiteSupport.CreateCall(HostHooksFixture.NextXid(), 4U, writer.ToArray())));
            int before = fixture.FileSystem.AccessChecks.Count;
            for (int index = 0; index < prefix.Length; index++)
            {
                // The last piece of the header travels with the call, so the reader must stop exactly at its end.
                byte[] piece = index == prefix.Length - 1 ? prefix[index].Concat(call).ToArray() : prefix[index];
                if (!await socket.TryWriteAsync(piece, cancellationToken).ConfigureAwait(false))
                {
                    break;
                }

                if (index < prefix.Length - 1)
                {
                    await Task.Delay(5, cancellationToken).ConfigureAwait(false);
                }
            }

            HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            if (result.Outcome == HardeningReadOutcome.Closed)
            {
                Expect(fixture.FileSystem.AccessChecks.Count == before, "A closed connection must not reach the host.");
                return null;
            }

            Expect(fixture.FileSystem.AccessChecks.Count == before + 1, "The call must reach the host once; the connection was " + result.Outcome + ".");
            return fixture.FileSystem.AccessChecks[before].Caller;
        }

        private static async Task HeadersNameTheClientAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await CreateAsync("127.0.0.0/8", cancellationToken).ConfigureAwait(false);
            await using OpenNfsServerApplication application = await StartAsync(fixture, cancellationToken).ConfigureAwait(false);
            byte[] tcp4 = Addresses("198.51.100.7", "192.0.2.1", 700, 2049);
            byte[] tcp6 = Addresses("2001:db8::7", "2001:db8::1", 701, 2049);
            (string Label, byte[] Header, string? Remote, string? Local)[] headers = new (string, byte[], string?, string?)[]
            {
                ("v1 TCP4", Version1("PROXY TCP4 198.51.100.7 192.0.2.1 700 2049"), "198.51.100.7:700", "192.0.2.1:2049"),
                ("v1 TCP6", Version1("PROXY TCP6 2001:db8::7 2001:db8::1 701 2049"), "[2001:db8::7]:701", "[2001:db8::1]:2049"),
                ("v1 UNKNOWN", Version1("PROXY UNKNOWN"), null, null),
                ("v1 UNKNOWN with addresses", Version1("PROXY UNKNOWN ffff::1 ffff::2 1 2"), null, null),
                ("v2 TCP4", Version2(0x21, 0x11, tcp4), "198.51.100.7:700", "192.0.2.1:2049"),
                ("v2 TCP4 with extensions", Version2(0x21, 0x11, tcp4.Concat(new byte[] { 0x04, 0x00, 0x03, 0x00, 0x00, 0x00 }).ToArray()), "198.51.100.7:700", "192.0.2.1:2049"),
                ("v2 TCP6", Version2(0x21, 0x21, tcp6), "[2001:db8::7]:701", "[2001:db8::1]:2049"),
                ("v2 LOCAL", Version2(0x20, 0x00, Array.Empty<byte>()), null, null),
                ("v2 UNSPEC", Version2(0x21, 0x00, new byte[4]), null, null),
                ("v2 UNIX", Version2(0x21, 0x31, new byte[216]), null, null),
            };
            foreach ((string label, byte[] header, string? remote, string? local) in headers)
            {
                foreach (byte[][] pieces in new[] { new[] { header }, header.Select(static value => new[] { value }).Take(20).Append(header.Skip(20).ToArray()).ToArray() })
                {
                    NfsCallerContext? caller = await AccessAsync(fixture, application.NfsPort, pieces, cancellationToken).ConfigureAwait(false);
                    Expect(caller is not null, label + ": the connection must be served.");
                    if (remote is null)
                    {
                        Expect(IPAddress.IsLoopback(caller!.RemoteEndPoint!.Address), label + ": expected the proxy's own address, got " + caller.RemoteEndPoint + ".");
                    }
                    else
                    {
                        Expect(caller!.RemoteEndPoint?.ToString() == remote && caller.LocalEndPoint?.ToString() == local, label + ": got " + caller.RemoteEndPoint + " to " + caller.LocalEndPoint + ".");
                    }
                }
            }
        }

        private static async Task BadHeadersCloseAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await CreateAsync("127.0.0.0/8", cancellationToken, timeout: TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            await using OpenNfsServerApplication application = await StartAsync(fixture, cancellationToken).ConfigureAwait(false);
            byte[] tcp4 = Addresses("198.51.100.7", "192.0.2.1", 700, 2049);
            byte[] badSignature = Version2(0x21, 0x11, tcp4);
            badSignature[11] = 0x0B;
            (string Label, byte[] Header)[] headers = new (string, byte[])[]
            {
                ("no header", Array.Empty<byte>()),
                ("v1 without addresses", Version1("PROXY TCP4")),
                ("v1 with a bad address", Version1("PROXY TCP4 198.51.100.777 192.0.2.1 700 2049")),
                ("v1 with the wrong family", Version1("PROXY TCP4 2001:db8::7 2001:db8::1 700 2049")),
                ("v1 with a bad port", Version1("PROXY TCP4 198.51.100.7 192.0.2.1 70000 2049")),
                ("v1 with a signed port", Version1("PROXY TCP4 198.51.100.7 192.0.2.1 +700 2049")),
                ("v1 of another protocol", Version1("POST / HTTP/1.1")),
                ("v1 too long", Version1("PROXY UNKNOWN " + new string('x', 200))),
                ("v2 with a bad signature", badSignature),
                ("v2 version 3", Version2(0x31, 0x11, tcp4)),
                ("v2 command 2", Version2(0x22, 0x11, tcp4)),
                ("v2 too short", Version2(0x21, 0x11, new byte[11])),
            };
            foreach ((string label, byte[] header) in headers)
            {
                Expect(await AccessAsync(fixture, application.NfsPort, new[] { header }, cancellationToken).ConfigureAwait(false) is null, label + ": the connection must be closed.");
            }

            await using HardeningRawSocket slow = await HardeningRawSocket.ConnectAsync(application.NfsPort, cancellationToken).ConfigureAwait(false);
            Stopwatch watch = Stopwatch.StartNew();
            _ = await slow.TryWriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 198."), cancellationToken).ConfigureAwait(false);
            HardeningReadResult late = await slow.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            Expect(late.Outcome == HardeningReadOutcome.Closed && watch.Elapsed < TimeSpan.FromSeconds(8), "An unfinished header must be given up after the timeout; the connection was " + late.Outcome + ".");
            NfsCallerContext? good = await AccessAsync(fixture, application.NfsPort, new[] { Version2(0x21, 0x11, tcp4) }, cancellationToken).ConfigureAwait(false);
            Expect(good is not null, "The listener must go on serving.");
        }

        private static async Task MissingHeaderAllowedAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await CreateAsync("127.0.0.1/32", cancellationToken, allowMissing: true).ConfigureAwait(false);
            await using OpenNfsServerApplication application = await StartAsync(fixture, cancellationToken).ConfigureAwait(false);
            NfsCallerContext? plain = await AccessAsync(fixture, application.NfsPort, new[] { Array.Empty<byte>() }, cancellationToken).ConfigureAwait(false);
            Expect(plain is not null && IPAddress.IsLoopback(plain.RemoteEndPoint!.Address), "A connection without a header must be served.");
            NfsCallerContext? proxied = await AccessAsync(fixture, application.NfsPort, new[] { Version1("PROXY TCP4 198.51.100.7 192.0.2.1 700 2049") }, cancellationToken).ConfigureAwait(false);
            Expect(proxied?.RemoteEndPoint?.ToString() == "198.51.100.7:700", "A header must still be read.");
        }

        private static async Task UntrustedPeerCannotPoseAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await CreateAsync("192.0.2.0/24", cancellationToken).ConfigureAwait(false);
            await using OpenNfsServerApplication application = await StartAsync(fixture, cancellationToken).ConfigureAwait(false);
            Expect(await AccessAsync(fixture, application.NfsPort, new[] { Version1("PROXY TCP4 198.51.100.7 192.0.2.1 700 2049") }, cancellationToken).ConfigureAwait(false) is null, "A header from an untrusted peer must not be believed.");
            Expect(await AccessAsync(fixture, application.NfsPort, new[] { Version2(0x21, 0x11, Addresses("198.51.100.7", "192.0.2.1", 700, 2049)) }, cancellationToken).ConfigureAwait(false) is null, "A version 2 header from an untrusted peer must not be believed.");
            NfsCallerContext? plain = await AccessAsync(fixture, application.NfsPort, new[] { Array.Empty<byte>() }, cancellationToken).ConfigureAwait(false);
            Expect(plain is not null && IPAddress.IsLoopback(plain.RemoteEndPoint!.Address), "An untrusted peer is served under its own address.");
        }

        private static async Task EveryListenerReadsHeadersAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await CreateAsync("127.0.0.0/8", cancellationToken).ConfigureAwait(false);
            await using OpenNfsServerApplication application = await StartAsync(fixture, cancellationToken).ConfigureAwait(false);
            (string Label, int Port, uint Program, uint Version)[] listeners = new (string, int, uint, uint)[]
            {
                ("MOUNT", application.MountPort, 100005U, 3U),
                ("NFSv4.0", application.Nfs40Port, 100003U, 4U),
                ("NFSv4.1", application.Nfs41Port, 100003U, 4U),
                ("rpcbind", application.RpcBindPort, 100000U, 2U),
            };
            foreach ((string label, int port, uint program, uint version) in listeners)
            {
                foreach (bool header in new[] { true, false })
                {
                    await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
                    byte[] call = HardeningRawSocket.Frame(HardeningRpcWire.Call(9U, program, version, 0U));
                    _ = await socket.TryWriteAsync(header ? Version1("PROXY TCP4 198.51.100.7 192.0.2.1 700 2049").Concat(call).ToArray() : call, cancellationToken).ConfigureAwait(false);
                    HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                    Expect((result.Outcome == HardeningReadOutcome.Closed) != header, label + (header ? " with" : " without") + " a header: the connection was " + result.Outcome + ".");
                }
            }
        }

        private static async Task LinuxClientsThroughHaproxyAsync(CancellationToken cancellationToken)
        {
            // The proxy and the client share a network namespace, so a client connects to 127.0.0.1:2049 there; the host tells
            // the proxied connection from its own by the server port, which is the proxy's.
            await using HostHooksFixture fixture = await CreateAsync("0.0.0.0/0", cancellationToken).ConfigureAwait(false);
            OpenNfsServerApplicationOptions options = new OpenNfsServerApplicationOptions
            {
                ListenerAddress = "0.0.0.0",
                EnableNfsV3 = true,
                EnableNfs40 = true,
                EnableNfs41 = true,
                UseSingleNfsPort = true,
                SingleNfsPort = NfsSeamSupport.ReservePort(),
                MountPort = NfsSeamSupport.ReservePort(),
                Nfs41GracePeriodSeconds = 0,
            };
            await using OpenNfsServerApplication application = new OpenNfsServerApplication(fixture.Server, options);
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
            await DockerInteropImages.EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);
            string suffix = Guid.NewGuid().ToString("N");
            string proxyName = "onfs-hooks-proxy-" + suffix;
            string clientName = "onfs-hooks-client-" + suffix;
            string configuration = string.Join(
                "\n",
                "defaults",
                "  mode tcp",
                "  timeout connect 5s",
                "  timeout client 5m",
                "  timeout server 5m",
                "listen nfs",
                "  bind :2049",
                "  server s host.docker.internal:" + options.SingleNfsPort + " send-proxy-v2",
                "listen mountd",
                "  bind :20048",
                "  server s host.docker.internal:" + options.MountPort + " send-proxy",
                string.Empty);
            string script = string.Join(
                "\n",
                "mkdir -p /mnt/s",
                "for o in vers=3,nolock,proto=tcp,mountproto=tcp,mountport=20048 vers=4.0 vers=4.1; do",
                "  mount -t nfs -o $o,port=2049 127.0.0.1:/ /mnt/s && test \"$(cat /mnt/s/file.txt)\" = content && echo OK $o",
                "  umount /mnt/s || umount -l /mnt/s",
                "done",
                "echo SCRIPT_DONE");
            try
            {
                _ = await DockerCli.RunCheckedAsync(
                    new List<string>
                    {
                        "run", "-d", "--name", proxyName, "--user", "root", "--add-host", "host.docker.internal:host-gateway", "-e", "CFG=" + configuration,
                        "--entrypoint", "sh", "haproxy:3.2-alpine", "-c", "printf '%s\\n' \"$CFG\" > /tmp/h.cfg && exec haproxy -W -db -f /tmp/h.cfg",
                    },
                    cancellationToken).ConfigureAwait(false);
                DockerCommandResult result = await DockerCli.RunAsync(
                    new List<string> { "run", "--name", clientName, "--privileged", "--network", "container:" + proxyName, DockerInteropImages.LinuxNfsClientImage, script },
                    cancellationToken).ConfigureAwait(false);
                string details = Environment.NewLine + result.StandardOutput + result.StandardError;
                Expect(result.StandardOutput.Contains("SCRIPT_DONE", StringComparison.Ordinal), "The script did not complete." + details);
                Expect(result.StandardOutput.Split("OK vers=").Length == 4, "Every version must read the file through the proxy." + details);
                List<NfsCallerContext> callers = fixture.FileSystem.AccessChecks.Select(static check => check.Caller!).ToList();
                foreach ((int version, int minor) in new[] { (3, 0), (4, 0), (4, 1) })
                {
                    Expect(
                        callers.Any(caller => caller.ProtocolVersion == version && caller.MinorVersion == minor),
                        "The host must see NFSv" + version + "." + minor + " calls." + details);
                }

                Expect(
                    fixture.FileSystem.AccessChecks.All(static check =>
                        check.Caller!.LocalEndPoint?.Port == (check.Reason == NfsAccessCheckReason.Mount ? 20048 : 2049)
                        && check.Caller.LocalEndPoint.Address.Equals(IPAddress.Loopback)
                        && check.Caller.RemoteEndPoint!.Address.Equals(IPAddress.Loopback)),
                    "Every caller must carry the addresses of the client's connection to the proxy." + details);
                Expect(
                    fixture.FileSystem.AccessChecks.Any(static check => check.Reason == NfsAccessCheckReason.Mount),
                    "The host must be asked about the mount through the proxy." + details);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(clientName).ConfigureAwait(false);
                await DockerContainerCleanup.RemoveAsync(proxyName).ConfigureAwait(false);
            }
        }

        private static Task OptionsAreValidatedAsync(CancellationToken cancellationToken)
        {
            Expect(new RpcProxyProtocolOptions().TrustedNetworks.Count == 0 && !new RpcProxyProtocolOptions().AllowMissingHeader, "Unexpected defaults.");
            foreach (TimeSpan timeout in new[] { TimeSpan.Zero, TimeSpan.FromMinutes(2) })
            {
                try
                {
                    _ = new RpcProxyProtocolOptions { HeaderTimeout = timeout };
                    Expect(false, "A header timeout of " + timeout + " must be refused.");
                }
                catch (ArgumentOutOfRangeException)
                {
                }
            }

            return Task.CompletedTask;
        }
    }
}
