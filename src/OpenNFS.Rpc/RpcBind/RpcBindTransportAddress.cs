namespace OpenNFS.Rpc.RpcBind
{
    using System;
    using System.Globalization;
    using System.Net;
    using System.Net.Sockets;
    using OpenNFS.Rpc.Generated;

    /// <summary>
    /// Converts between universal addresses and <c>netbuf</c> transport addresses for RPCBPROC_UADDR2TADDR and
    /// RPCBPROC_TADDR2UADDR (RFC 1833 Section 2.2.1). The <c>netbuf</c> holds an IPv4 socket address in the layout of a
    /// <c>struct sockaddr_in</c>: family 2 in host order as two bytes, the port and address in network order, and eight
    /// bytes of zero padding, so <c>maxlen</c> and <c>len</c> are 16. An address that does not convert gives an empty
    /// <c>netbuf</c> or an empty string, as rpcbind implementations answer.
    /// </summary>
    internal static class RpcBindTransportAddress
    {
        private const int SocketAddressLength = 16;

        internal static netbuf FromUniversalAddress(string universalAddress)
        {
            ArgumentNullException.ThrowIfNull(universalAddress);
            if (!RpcBindUniversalAddress.TryGetPort(universalAddress, out uint port))
            {
                return Empty();
            }

            int portSeparator = universalAddress.LastIndexOf('.', universalAddress.LastIndexOf('.') - 1);
            string host = universalAddress.Substring(0, portSeparator);
            if (host.Split('.').Length != 4
                || !IPAddress.TryParse(host, out IPAddress? address)
                || address.AddressFamily != AddressFamily.InterNetwork)
            {
                return Empty();
            }

            byte[] buffer = new byte[SocketAddressLength];
            buffer[0] = 0x02;
            buffer[2] = (byte)(port >> 8);
            buffer[3] = (byte)(port & 0xFF);
            address.GetAddressBytes().CopyTo(buffer, 4);
            return new netbuf { maxlen = SocketAddressLength, buf = buffer };
        }

        private static netbuf Empty()
        {
            return new netbuf { maxlen = 0, buf = Array.Empty<byte>() };
        }

        internal static string ToUniversalAddress(netbuf transportAddress)
        {
            ArgumentNullException.ThrowIfNull(transportAddress);
            byte[]? buffer = transportAddress.buf;
            if (buffer is null || buffer.Length < 8 || buffer[0] != 0x02 || buffer[1] != 0x00)
            {
                return string.Empty;
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}.{1}.{2}.{3}.{4}.{5}",
                buffer[4],
                buffer[5],
                buffer[6],
                buffer[7],
                buffer[2],
                buffer[3]);
        }
    }
}
