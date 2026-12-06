// <copyright file="GifBehavior.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.IO;

namespace GifBolt
{
    /// <summary>
    /// Logic shared by the WPF and Avalonia attached behaviors (source resolution and the
    /// "controller finished loading" sequence).
    /// </summary>
    public static class GifBehavior
    {
        /// <summary>
        /// Resolves a file source to an existing path: rooted paths are returned as-is, relative
        /// paths are tried against the application directory, then the current directory.
        /// </summary>
        /// <param name="source">The path or relative path.</param>
        /// <returns>The resolved path, or null when the source is blank or the file cannot be found.</returns>
        public static string? ResolveFilePath(string? source)
        {
            if (source == null || string.IsNullOrWhiteSpace(source))
            {
                return null;
            }

            if (Path.IsPathRooted(source))
            {
                return source;
            }

            string inAppDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, source);
            if (File.Exists(inAppDir))
            {
                return inAppDir;
            }

            return File.Exists(source) ? source : null;
        }

        /// <summary>Reads a stream completely, from its start when it can seek.</summary>
        /// <param name="stream">The stream.</param>
        /// <returns>The bytes.</returns>
        public static byte[] ReadAll(Stream stream)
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

        /// <summary>
        /// Applies the behavior settings to a freshly loaded controller and optionally starts it.
        /// </summary>
        /// <param name="controller">The loaded controller.</param>
        /// <param name="repeatBehavior">The repeat behavior text; blank is ignored.</param>
        /// <param name="filter">The scaling filter.</param>
        /// <param name="autoStart">Whether to start playback.</param>
        public static void ApplyLoaded(
            GifAnimationControllerBase controller,
            string? repeatBehavior,
            ScalingFilter filter,
            bool autoStart)
        {
            controller.SetScalingFilter(filter);
            if (repeatBehavior != null && !string.IsNullOrWhiteSpace(repeatBehavior))
            {
                controller.SetRepeatBehavior(repeatBehavior);
            }

            if (!autoStart)
            {
                return;
            }

            try
            {
                controller.Play();
            }
            catch
            {
                // Autostart errors must not break loading.
            }
        }
    }
}
