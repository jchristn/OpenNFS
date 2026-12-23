namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Implements the attribute comparison behind VERIFY (RFC 8881 18.31) and NVERIFY (RFC 8881 18.15).
    /// </summary>
    internal static class Nfs41AttributeVerifier
    {
        internal static async Task<nfsstat4> VerifyAsync(
            Nfs41HostGateway host,
            Nfs41ResolvedHandle handle,
            fattr4? expected,
            Nfs41AttributeOptions options,
            bool expectMatch,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(handle);
            ArgumentNullException.ThrowIfNull(options);
            cancellationToken.ThrowIfCancellationRequested();

            if (expected?.attrmask is null || expected.attr_vals?.Value is null)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            List<int> attributeIds = Nfs41AttributeEncoder.GetRequestedAttributeIds(expected.attrmask);
            HashSet<int> supported = new HashSet<int>(Nfs41AttributeEncoder.GetSupportedAttributeIds(host.Capabilities, options.MinorVersion));
            for (int index = 0; index < attributeIds.Count; index++)
            {
                int attributeId = attributeIds[index];
                if (attributeId == (int)Nfs41Constants.FATTR4_RDATTR_ERROR || Nfs41AttributeEncoder.IsWriteOnlyAttribute(attributeId))
                {
                    return nfsstat4.NFS4ERR_INVAL;
                }
            }

            for (int index = 0; index < attributeIds.Count; index++)
            {
                if (!supported.Contains(attributeIds[index]))
                {
                    return nfsstat4.NFS4ERR_ATTRNOTSUPP;
                }
            }

            List<byte[]> clientValues = new List<byte[]>(attributeIds.Count);
            try
            {
                XdrReader reader = new XdrReader(expected.attr_vals.Value);
                for (int index = 0; index < attributeIds.Count; index++)
                {
                    XdrWriter valueWriter = new XdrWriter();
                    Nfs41AttributeDecoder.ReencodeValue(reader, attributeIds[index], valueWriter);
                    clientValues.Add(valueWriter.ToArray());
                }

                reader.EnsureFullyConsumed();
            }
            catch (XdrDataException)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }
            catch (InvalidOperationException)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }
            catch (DecoderFallbackException)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }
            catch (ArgumentException)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            Nfs41AttributeSources sources = await Nfs41AttributeEncoder.LoadSourcesAsync(host, handle, attributeIds, cancellationToken).ConfigureAwait(false);
            bool allEqual = true;
            for (int index = 0; index < attributeIds.Count && allEqual; index++)
            {
                XdrWriter serverWriter = new XdrWriter();
                Nfs41AttributeEncoder.WriteAttributeValue(serverWriter, attributeIds[index], handle, host.Capabilities, options, sources);
                allEqual = serverWriter.ToArray().AsSpan().SequenceEqual(clientValues[index]);
            }

            if (expectMatch)
            {
                return allEqual ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_NOT_SAME;
            }

            return allEqual ? nfsstat4.NFS4ERR_SAME : nfsstat4.NFS4_OK;
        }
    }
}
