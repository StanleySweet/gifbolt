// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using GifBolt.Internal;

namespace GifBolt;

/// <summary>
/// One parsed GIF (compressed data and rasters) kept once in native memory for every player that
/// loaded the same file or bytes. Each player still has its own canvas and frame cache.
/// Reference counted: the native copy is freed when the last player using it is disposed.
/// </summary>
internal sealed class SharedGifSource
{
    internal SharedGifSource(string key, IntPtr handle)
    {
        this.Key = key;
        this.Handle = handle;
    }

    internal string Key { get; }

    internal IntPtr Handle { get; }

    internal int RefCount { get; set; }
}

/// <summary>Registry of the <see cref="SharedGifSource"/> instances that are in use.</summary>
internal static class SharedGifSources
{
    private static readonly object Gate = new object();
    private static readonly Dictionary<string, SharedGifSource> Entries = new Dictionary<string, SharedGifSource>();

    /// <summary>Gets the number of distinct sources in use.</summary>
    internal static int Count
    {
        get
        {
            lock (Gate)
            {
                return Entries.Count;
            }
        }
    }

    /// <summary>Builds the cache key of a file: its full path, size and write time; null when it cannot be read.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The key, or null.</returns>
    internal static string? KeyOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}" : null;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException || ex is UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Builds the cache key of in-memory GIF data: its length and SHA-256.</summary>
    /// <param name="data">The GIF bytes.</param>
    /// <returns>The key.</returns>
    internal static string KeyOf(byte[] data)
    {
        using (var sha = SHA256.Create())
        {
            return data.Length + ":" + BitConverter.ToString(sha.ComputeHash(data));
        }
    }

    /// <summary>Takes a reference to the source with this key.</summary>
    /// <param name="key">The cache key.</param>
    /// <returns>The source, or null when none is in use.</returns>
    internal static SharedGifSource? Acquire(string key)
    {
        lock (Gate)
        {
            if (!Entries.TryGetValue(key, out SharedGifSource? source))
            {
                return null;
            }

            source.RefCount++;
            return source;
        }
    }

    /// <summary>Publishes the GIF a decoder just loaded so later players can share it. Waits until it is parsed.</summary>
    /// <param name="key">The cache key.</param>
    /// <param name="decoder">The loaded decoder.</param>
    /// <returns>The source holding one reference for the caller, or null when the GIF did not parse.</returns>
    internal static SharedGifSource? Publish(string key, DecoderHandle decoder)
    {
        IntPtr handle = Native.gb_decoder_share_source(decoder);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        lock (Gate)
        {
            if (Entries.TryGetValue(key, out SharedGifSource? existing))
            {
                existing.RefCount++;
                Native.gb_source_release(handle);
                return existing;
            }

            var source = new SharedGifSource(key, handle) { RefCount = 1 };
            Entries[key] = source;
            return source;
        }
    }

    /// <summary>Drops a reference; the last one frees the native copy.</summary>
    /// <param name="source">The source.</param>
    internal static void Release(SharedGifSource source)
    {
        lock (Gate)
        {
            if (--source.RefCount > 0)
            {
                return;
            }

            Entries.Remove(source.Key);
        }

        Native.gb_source_release(source.Handle);
    }
}
