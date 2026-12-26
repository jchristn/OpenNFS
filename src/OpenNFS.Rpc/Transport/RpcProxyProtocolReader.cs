namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Buffers.Binary;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Reads one PROXY protocol header (haproxy <c>proxy-protocol.txt</c>, versions 1 and 2) from the start of a connection. It
    /// consumes the header's bytes and no others.
    /// </summary>
    internal static class RpcProxyProtocolReader
    {
        private const int Version1MaximumLength = 107;
        private const int Version2FixedLength = 16;
        private const int Tcp4AddressLength = 12;
        private const int Tcp6AddressLength = 36;
        private const byte Version1FirstByte = (byte)'P';
        private const byte Version2FirstByte = 0x0D;
        private static readonly byte[] _Version2Signature = new byte[] { 0x0D, 0x0A, 0x0D, 0x0A, 0x00, 0x0D, 0x0A, 0x51, 0x55, 0x49, 0x54, 0x0A };

        /// <summary>
        /// Reads the header.
        /// </summary>
        /// <param name="socket">The connection.</param>
        /// <param name="options">The settings.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// The client's and the server's endpoint as the client saw them, or two nulls when the header names none (a health check
        /// of the load balancer itself, or an address family other than TCP) or is allowed to be missing.
        /// </returns>
        /// <exception cref="InvalidDataException">Thrown when the connection does not begin with a well-formed header.</exception>
        /// <exception cref="EndOfStreamException">Thrown when the peer closed the connection first.</exception>
        /// <exception cref="TimeoutException">Thrown when the header did not arrive in time.</exception>
        internal static async Task<(IPEndPoint? Remote, IPEndPoint? Local)> ReadAsync(Socket socket, RpcProxyProtocolOptions options, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(socket);
            ArgumentNullException.ThrowIfNull(options);
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.HeaderTimeout);
            try
            {
                byte[] first = new byte[1];
                if (await socket.ReceiveAsync(first, SocketFlags.Peek, timeout.Token).ConfigureAwait(false) == 0)
                {
                    throw new EndOfStreamException("The peer closed the connection before the PROXY header.");
                }

                return first[0] switch
                {
                    Version1FirstByte => ParseVersion1(await ReadLineAsync(socket, timeout.Token).ConfigureAwait(false)),
                    Version2FirstByte => await ReadVersion2Async(socket, timeout.Token).ConfigureAwait(false),
                    _ when options.AllowMissingHeader => (null, null),
                    _ => throw new InvalidDataException("The connection of a trusted proxy does not begin with a PROXY header."),
                };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("The PROXY header did not arrive within " + options.HeaderTimeout + ".");
            }
        }

        private static async Task<string> ReadLineAsync(Socket socket, CancellationToken cancellationToken)
        {
            // One byte at a time: what follows the line belongs to the RPC stream.
            byte[] line = new byte[Version1MaximumLength];
            for (int length = 0; length < line.Length;)
            {
                await ReadExactlyAsync(socket, line.AsMemory(length, 1), cancellationToken).ConfigureAwait(false);
                length++;
                if (length >= 2 && line[length - 2] == (byte)'\r' && line[length - 1] == (byte)'\n')
                {
                    return Encoding.ASCII.GetString(line, 0, length - 2);
                }
            }

            throw new InvalidDataException("The PROXY version 1 header is longer than " + Version1MaximumLength + " bytes.");
        }

        private static (IPEndPoint? Remote, IPEndPoint? Local) ParseVersion1(string line)
        {
            string[] fields = line.Split(' ');
            if (fields.Length >= 2 && fields[0] == "PROXY" && fields[1] == "UNKNOWN")
            {
                return (null, null);
            }

            AddressFamily family = fields.Length == 6 && fields[0] == "PROXY"
                ? fields[1] switch
                {
                    "TCP4" => AddressFamily.InterNetwork,
                    "TCP6" => AddressFamily.InterNetworkV6,
                    _ => AddressFamily.Unspecified,
                }
                : AddressFamily.Unspecified;
            if (family == AddressFamily.Unspecified
                || !IPAddress.TryParse(fields[2], out IPAddress? source)
                || !IPAddress.TryParse(fields[3], out IPAddress? destination)
                || source.AddressFamily != family
                || destination.AddressFamily != family
                || !ushort.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out ushort sourcePort)
                || !ushort.TryParse(fields[5], NumberStyles.None, CultureInfo.InvariantCulture, out ushort destinationPort))
            {
                throw new InvalidDataException("The PROXY version 1 header is malformed.");
            }

            return (new IPEndPoint(source, sourcePort), new IPEndPoint(destination, destinationPort));
        }

        private static async Task<(IPEndPoint? Remote, IPEndPoint? Local)> ReadVersion2Async(Socket socket, CancellationToken cancellationToken)
        {
            byte[] header = new byte[Version2FixedLength];
            await ReadExactlyAsync(socket, header, cancellationToken).ConfigureAwait(false);
            int command = header[12] & 0x0F;
            if (!header.AsSpan(0, _Version2Signature.Length).SequenceEqual(_Version2Signature) || (header[12] & 0xF0) != 0x20 || command > 1)
            {
                throw new InvalidDataException("The PROXY version 2 header is malformed.");
            }

            byte[] body = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(14))];
            await ReadExactlyAsync(socket, body, cancellationToken).ConfigureAwait(false);
            if (command == 0)
            {
                // LOCAL: the proxy's own connection, such as a health check.
                return (null, null);
            }

            // Family and transport: 0x11 is TCP over IPv4, 0x21 TCP over IPv6. Others carry no address this server can use,
            // and what follows the addresses are extensions, which are skipped.
            int addressLength = header[13] switch
            {
                0x11 => 4,
                0x21 => 16,
                _ => 0,
            };
            if (addressLength == 0)
            {
                return (null, null);
            }

            if (body.Length < (addressLength == 4 ? Tcp4AddressLength : Tcp6AddressLength))
            {
                throw new InvalidDataException("The PROXY version 2 header is too short for its addresses.");
            }

            return (
                new IPEndPoint(new IPAddress(body.AsSpan(0, addressLength)), BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(2 * addressLength))),
                new IPEndPoint(new IPAddress(body.AsSpan(addressLength, addressLength)), BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan((2 * addressLength) + 2))));
        }

        private static async Task ReadExactlyAsync(Socket socket, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            while (buffer.Length > 0)
            {
                int read = await socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("The peer closed the connection within the PROXY header.");
                }

                buffer = buffer[read..];
            }
        }
    }
}
