// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace GifBolt.Wpf
{
    /// <summary>
    /// Turns a Uri or Stream into something the controllers can load: a file path, or the GIF bytes
    /// (pack resources, downloads, streams).
    /// </summary>
    internal static class GifSourceLoader
    {
        private const long MaxDownloadBytes = 50L * 1024 * 1024;

        private static readonly HttpClient Http = new HttpClient();

        /// <summary>Gets or sets the folder where downloaded GIFs are cached; null disables the cache.</summary>
        internal static string? DownloadCacheLocation { get; set; }

        /// <summary>Resolves a Uri to a path or bytes. Downloads report progress as a percentage.</summary>
        /// <param name="uri">An absolute Uri (pack, http, https, file) or a relative path.</param>
        /// <param name="progress">Receives download progress, 0 to 100.</param>
        /// <returns>Exactly one of path or bytes is set.</returns>
        internal static async Task<(string? Path, byte[]? Bytes)> LoadAsync(Uri uri, IProgress<int>? progress)
        {
            if (!uri.IsAbsoluteUri)
            {
                string text = uri.OriginalString;
                return (GifBehavior.ResolveFilePath(text) ?? text, null);
            }

            switch (uri.Scheme.ToLowerInvariant())
            {
                case "pack":
                    return (null, ReadResource(uri));
                case "http":
                case "https":
                    return (null, await DownloadAsync(uri, progress).ConfigureAwait(true));
                default:
                    return (uri.LocalPath, null);
            }
        }

        /// <summary>Reads a stream completely, from its start when it can seek.</summary>
        /// <param name="stream">The stream.</param>
        /// <returns>The bytes.</returns>
        internal static byte[] ReadAll(Stream stream)
        {
            if (stream.CanSeek)
            {
                stream.Seek(0, SeekOrigin.Begin);
            }

            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        /// <summary>Tells whether data starts with the GIF signature.</summary>
        /// <param name="header">At least the first 3 bytes.</param>
        /// <returns>true for GIF data.</returns>
        internal static bool IsGif(byte[] header) => header.Length >= 3 && header[0] == 'G' && header[1] == 'I' && header[2] == 'F';

        private static byte[] ReadResource(Uri uri)
        {
            var info = Application.GetResourceStream(uri);
            if (info?.Stream == null)
            {
                throw new FileNotFoundException("Resource not found: " + uri);
            }

            using (info.Stream)
            {
                return ReadAll(info.Stream);
            }
        }

        private static async Task<byte[]> DownloadAsync(Uri uri, IProgress<int>? progress)
        {
            string? cacheFile = null;
            if (!string.IsNullOrEmpty(DownloadCacheLocation))
            {
                Directory.CreateDirectory(DownloadCacheLocation);
                cacheFile = Path.Combine(DownloadCacheLocation, Hash(uri) + ".gif");
                if (File.Exists(cacheFile))
                {
                    byte[] cached = File.ReadAllBytes(cacheFile);
                    if (IsGif(cached))
                    {
                        progress?.Report(100);
                        return cached;
                    }
                }
            }

            using (var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(true))
            {
                response.EnsureSuccessStatusCode();
                long? total = response.Content.Headers.ContentLength;
                if (total > MaxDownloadBytes)
                {
                    throw new InvalidDataException("GIF is larger than " + MaxDownloadBytes + " bytes: " + uri);
                }

                using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(true))
                using (var memory = new MemoryStream())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(true)) > 0)
                    {
                        memory.Write(buffer, 0, read);
                        if (memory.Length > MaxDownloadBytes)
                        {
                            throw new InvalidDataException("GIF is larger than " + MaxDownloadBytes + " bytes: " + uri);
                        }

                        if (total > 0)
                        {
                            progress?.Report((int)(memory.Length * 100 / total.Value));
                        }
                    }

                    progress?.Report(100);
                    byte[] bytes = memory.ToArray();
                    if (cacheFile != null && IsGif(bytes))
                    {
                        WriteCache(cacheFile, bytes);
                    }

                    return bytes;
                }
            }
        }

        // Write to a temp name and move it in: concurrent loads of one URL, or a reader, never see a partial file.
        private static void WriteCache(string cacheFile, byte[] bytes)
        {
            string temp = cacheFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(cacheFile))
                {
                    File.Delete(temp);
                }
                else
                {
                    File.Move(temp, cacheFile);
                }
            }
            catch (IOException)
            {
                // The cache is an optimization; another load may have won the race.
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }
            }
        }

        private static string Hash(Uri uri)
        {
            using (var sha = SHA1.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(uri.AbsoluteUri))).Replace("-", string.Empty);
            }
        }
    }
}
