using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DeskDot.Core.Network;

public static class BoundedHttpClient
{
    public const int DefaultMaxResponseBytes = 1024 * 1024;

    public static HttpClient CreateDefault()
    {
        SocketsHttpHandler handler = new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
        };

        HttpClient client = new(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(10),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeskDot/1.0");
        return client;
    }

    public static async Task<string> GetBoundedStringAsync(
        HttpClient client,
        Uri requestUri,
        int maxBytes = DefaultMaxResponseBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(requestUri);

        using HttpResponseMessage response = await client
            .GetAsync(requestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long contentLength && contentLength > maxBytes)
        {
            throw new InvalidOperationException($"Response exceeded {maxBytes} byte safety limit.");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using MemoryStream bufferStream = new();
        byte[] chunk = new byte[8192];
        int totalRead = 0;

        while (true)
        {
            int read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                throw new InvalidOperationException($"Response stream exceeded {maxBytes} byte safety limit.");
            }

            bufferStream.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(bufferStream.GetBuffer(), 0, (int)bufferStream.Length);
    }
}
