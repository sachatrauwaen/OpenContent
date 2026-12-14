using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using DotNetNuke.Common.Utilities;
using Satrabel.OpenContent.Components;

namespace Satrabel.OpenContent.Components.Dnn
{
    /// <summary>
    /// Fetches remote images over HTTPS with SSRF mitigations.
    /// DNS is resolved and endpoints are checked before the request; this does not fully
    /// eliminate DNS rebinding without connection pinning.
    /// </summary>
    public static class SafeRemoteImageDownload
    {
        private const int RequestTimeoutSeconds = 30;
        private const long FallbackMaxBytes = 12L * 1024 * 1024;

        public const string UrlNotAllowedMessage = "URL not allowed.";
        public const string DownloadFailedMessage = "Download failed.";

        public static bool TryDownload(
            string url,
            ILogAdapter logger,
            out byte[] bytes,
            out string suggestedExtension,
            out string errorMessage)
        {
            bytes = null;
            suggestedExtension = null;
            errorMessage = null;

            Uri uri;
            if (!TryParseAndValidateUrl(url, out uri, out errorMessage))
            {
                return false;
            }

            if (!TryValidateHostAddresses(uri, logger, out errorMessage))
            {
                return false;
            }

            var maxBytes = GetMaxDownloadBytes();
            try
            {
                using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
                using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(RequestTimeoutSeconds) })
                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                using (var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                    {
                        errorMessage = DownloadFailedMessage;
                        return false;
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        errorMessage = DownloadFailedMessage;
                        return false;
                    }

                    var mediaType = response.Content.Headers.ContentType?.MediaType;
                    if (string.IsNullOrEmpty(mediaType) ||
                        !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    {
                        errorMessage = DownloadFailedMessage;
                        return false;
                    }

                    if (!TryMapExtension(mediaType, out suggestedExtension))
                    {
                        errorMessage = DownloadFailedMessage;
                        return false;
                    }

                    var contentLength = response.Content.Headers.ContentLength;
                    if (contentLength.HasValue && contentLength.Value > maxBytes)
                    {
                        errorMessage = DownloadFailedMessage;
                        return false;
                    }

                    using (var responseStream = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    {
                        if (!TryReadCapped(responseStream, maxBytes, out bytes))
                        {
                            errorMessage = DownloadFailedMessage;
                            bytes = null;
                            return false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.Error($"SafeRemoteImageDownload failed for host '{uri.Host}'.", ex);
                errorMessage = DownloadFailedMessage;
                bytes = null;
                return false;
            }

            if (!TryValidateImageBytes(bytes, logger))
            {
                bytes = null;
                errorMessage = DownloadFailedMessage;
                return false;
            }

            return true;
        }

        private static long GetMaxDownloadBytes()
        {
            var max = Config.GetMaxUploadSize();
            return max > 0 ? max : FallbackMaxBytes;
        }

        private static bool TryParseAndValidateUrl(string url, out Uri uri, out string errorMessage)
        {
            uri = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(url))
            {
                errorMessage = UrlNotAllowedMessage;
                return false;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                errorMessage = UrlNotAllowedMessage;
                return false;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = UrlNotAllowedMessage;
                return false;
            }

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                errorMessage = UrlNotAllowedMessage;
                return false;
            }

            if (string.IsNullOrEmpty(uri.Host))
            {
                errorMessage = UrlNotAllowedMessage;
                return false;
            }

            return true;
        }

        private static bool TryValidateHostAddresses(Uri uri, ILogAdapter logger, out string errorMessage)
        {
            errorMessage = null;
            IPAddress[] addresses;

            IPAddress literal;
            if (IPAddress.TryParse(uri.Host, out literal))
            {
                addresses = new[] { literal };
            }
            else
            {
                try
                {
                    addresses = Dns.GetHostAddresses(uri.Host);
                }
                catch (Exception ex)
                {
                    logger?.Error($"DNS resolution failed for host '{uri.Host}'.", ex);
                    errorMessage = UrlNotAllowedMessage;
                    return false;
                }
            }

            if (addresses == null || addresses.Length == 0)
            {
                errorMessage = UrlNotAllowedMessage;
                return false;
            }

            foreach (var address in addresses)
            {
                if (IsBlockedAddress(address))
                {
                    errorMessage = UrlNotAllowedMessage;
                    return false;
                }
            }

            return true;
        }

        private static bool IsBlockedAddress(IPAddress address)
        {
            if (address == null || IPAddress.IsLoopback(address) || IsMulticastAddress(address))
                return true;

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (address.IsIPv4MappedToIPv6)
                    return IsBlockedAddress(address.MapToIPv4());

                if (address.Equals(IPAddress.IPv6Any))
                    return true;

                var bytes = address.GetAddressBytes();
                if (bytes.Length >= 2)
                {
                    // fe80::/10 link-local
                    if (bytes[0] == 0xfe && (bytes[1] & 0xc0) == 0x80)
                        return true;
                    // fc00::/7 unique local
                    if ((bytes[0] & 0xfe) == 0xfc)
                        return true;
                }

                return false;
            }

            if (address.AddressFamily != AddressFamily.InterNetwork)
                return true;

            var ipv4 = address.GetAddressBytes();
            if (ipv4.Length != 4)
                return true;

            // 0.0.0.0/8, 10.0.0.0/8, 127.0.0.0/8
            if (ipv4[0] == 0 || ipv4[0] == 10 || ipv4[0] == 127)
                return true;

            // 169.254.0.0/16 link-local / metadata
            if (ipv4[0] == 169 && ipv4[1] == 254)
                return true;

            // 172.16.0.0/12
            if (ipv4[0] == 172 && ipv4[1] >= 16 && ipv4[1] <= 31)
                return true;

            // 192.168.0.0/16
            if (ipv4[0] == 192 && ipv4[1] == 168)
                return true;

            return false;
        }

        private static bool IsMulticastAddress(IPAddress address)
        {
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var ipv4 = address.GetAddressBytes();
                return ipv4.Length == 4 && ipv4[0] >= 224 && ipv4[0] <= 239;
            }

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var ipv6 = address.GetAddressBytes();
                return ipv6.Length > 0 && ipv6[0] == 0xff;
            }

            return false;
        }

        private static bool TryMapExtension(string mediaType, out string extension)
        {
            extension = null;
            if (string.IsNullOrEmpty(mediaType))
                return false;

            switch (mediaType.ToLowerInvariant())
            {
                case "image/jpeg":
                case "image/jpg":
                    extension = ".jpg";
                    return true;
                case "image/png":
                    extension = ".png";
                    return true;
                case "image/gif":
                    extension = ".gif";
                    return true;
                case "image/bmp":
                    extension = ".bmp";
                    return true;
                case "image/webp":
                    extension = ".webp";
                    return true;
                default:
                    if (mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    {
                        extension = ".img";
                        return true;
                    }
                    return false;
            }
        }

        private static bool TryReadCapped(Stream stream, long maxBytes, out byte[] data)
        {
            data = null;
            if (stream == null)
                return false;

            using (var bufferStream = new MemoryStream())
            {
                var buffer = new byte[8192];
                long total = 0;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                        return false;

                    bufferStream.Write(buffer, 0, read);
                }

                data = bufferStream.ToArray();
                return true;
            }
        }

        private static bool TryValidateImageBytes(byte[] bytes, ILogAdapter logger)
        {
            if (bytes == null || bytes.Length == 0)
                return false;

            try
            {
                using (var stream = new MemoryStream(bytes))
                using (var image = Image.FromStream(stream, false))
                {
                    return image.Width > 0 && image.Height > 0;
                }
            }
            catch (Exception ex)
            {
                logger?.Error("Downloaded bytes failed image validation.", ex);
                return false;
            }
        }
    }
}