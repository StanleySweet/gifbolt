// <copyright file="FrameRegion.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

namespace GifBolt
{
    /// <summary>
    /// The part of a frame a pixel buffer holds: the whole frame, or only what changed since the previous
    /// frame (the caller's bitmap already shows the rest).
    /// </summary>
    public readonly struct FrameRegion
    {
        /// <summary>Initializes a new instance of the <see cref="FrameRegion"/> struct.</summary>
        /// <param name="x">The left edge.</param>
        /// <param name="y">The top edge.</param>
        /// <param name="width">The width in pixels.</param>
        /// <param name="height">The height in pixels.</param>
        /// <param name="basis">The frame the region is relative to, -1 for a whole frame.</param>
        public FrameRegion(int x, int y, int width, int height, int basis)
        {
            this.X = x;
            this.Y = y;
            this.Width = width;
            this.Height = height;
            this.Basis = basis;
        }

        /// <summary>Gets the left edge in pixels.</summary>
        public int X { get; }

        /// <summary>Gets the top edge in pixels.</summary>
        public int Y { get; }

        /// <summary>Gets the width in pixels.</summary>
        public int Width { get; }

        /// <summary>Gets the height in pixels.</summary>
        public int Height { get; }

        /// <summary>Gets the frame the region is relative to, or -1 when it is a whole frame.</summary>
        public int Basis { get; }
    }
}
