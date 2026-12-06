// <copyright file="DisplayFit.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;

namespace GifBolt
{
    /// <summary>How an image control fits its picture into its box (the common part of WPF and Avalonia <c>Stretch</c>).</summary>
    public enum DisplayStretch
    {
        /// <summary>The picture keeps its own size.</summary>
        None,

        /// <summary>The picture fills the box, ignoring its aspect ratio.</summary>
        Fill,

        /// <summary>The picture fits inside the box and keeps its aspect ratio.</summary>
        Uniform,

        /// <summary>The picture covers the box and keeps its aspect ratio; the excess is clipped.</summary>
        UniformToFill,
    }

    /// <summary>
    /// Decides the pixel size a GIF has to be decoded at to look right in the box it is shown in. Frames are
    /// never made larger than the GIF (the framework scales on draw), and a size close to native stays native.
    /// </summary>
    public static class DisplayFit
    {
        /// <summary>Above this share of the native size the GIF is not worth shrinking.</summary>
        private const double KeepNativeAbove = 0.9;

        /// <summary>A target changes the bitmap only when it differs from the current size by more than this share.</summary>
        private const double MeaningfulChange = 0.25;

        /// <summary>Computes the decode size.</summary>
        /// <param name="nativeWidth">The GIF width.</param>
        /// <param name="nativeHeight">The GIF height.</param>
        /// <param name="boxWidth">The width of the box in device pixels; not positive or not finite means unknown.</param>
        /// <param name="boxHeight">The height of the box in device pixels; not positive or not finite means unknown.</param>
        /// <param name="stretch">How the picture fits the box.</param>
        /// <returns>The size to decode at: at most the native size on both axes.</returns>
        public static (int Width, int Height) Compute(int nativeWidth, int nativeHeight, double boxWidth, double boxHeight, DisplayStretch stretch)
        {
            var native = (nativeWidth, nativeHeight);
            if (nativeWidth < 1 || nativeHeight < 1 || stretch == DisplayStretch.None || !Usable(boxWidth) || !Usable(boxHeight))
            {
                return native;
            }

            double sx = boxWidth / nativeWidth;
            double sy = boxHeight / nativeHeight;
            if (stretch == DisplayStretch.Uniform)
            {
                sx = sy = Math.Min(sx, sy);
            }
            else if (stretch == DisplayStretch.UniformToFill)
            {
                sx = sy = Math.Max(sx, sy);
            }

            if (sx > KeepNativeAbove && sy > KeepNativeAbove)
            {
                return native;
            }

            return (Axis(nativeWidth, sx), Axis(nativeHeight, sy));
        }

        /// <summary>Tells whether the bitmap has to be rebuilt for a new target size.</summary>
        /// <param name="currentWidth">The bitmap width.</param>
        /// <param name="currentHeight">The bitmap height.</param>
        /// <param name="targetWidth">The wanted width.</param>
        /// <param name="targetHeight">The wanted height.</param>
        /// <returns>true when either axis changed by more than a quarter.</returns>
        public static bool IsMeaningfulChange(int currentWidth, int currentHeight, int targetWidth, int targetHeight)
            => currentWidth < 1 || currentHeight < 1
               || Math.Abs(targetWidth - currentWidth) > MeaningfulChange * currentWidth
               || Math.Abs(targetHeight - currentHeight) > MeaningfulChange * currentHeight;

        private static bool Usable(double value) => value > 0 && !double.IsNaN(value) && !double.IsInfinity(value);

        private static int Axis(int native, double scale)
            => scale > KeepNativeAbove ? native : Math.Max(1, (int)Math.Round(native * scale));
    }
}

namespace GifBolt
{
    /// <summary>
    /// What a controller knows about the box its image is shown in, read on the UI thread so a worker thread can
    /// use it (UI objects must not be read from there).
    /// </summary>
    public sealed class DisplayBox
    {
        /// <summary>Initializes a new instance of the <see cref="DisplayBox"/> class.</summary>
        /// <param name="stretch">How the picture fits the box; <see cref="DisplayStretch.None"/> also stands for a direction that never shrinks.</param>
        /// <param name="dipWidth">The layout width in device independent units.</param>
        /// <param name="dipHeight">The layout height in device independent units.</param>
        /// <param name="pixelWidth">The width in device pixels.</param>
        /// <param name="pixelHeight">The height in device pixels.</param>
        public DisplayBox(DisplayStretch stretch, double dipWidth, double dipHeight, double pixelWidth, double pixelHeight)
        {
            this.Stretch = stretch;
            this.DipWidth = dipWidth;
            this.DipHeight = dipHeight;
            this.PixelWidth = pixelWidth;
            this.PixelHeight = pixelHeight;
        }

        /// <summary>Gets an unknown box: the native size is used.</summary>
        public static DisplayBox Unknown { get; } = new DisplayBox(DisplayStretch.None, 0, 0, 0, 0);

        /// <summary>Gets how the picture fits the box.</summary>
        public DisplayStretch Stretch { get; }

        /// <summary>Gets the layout width in device independent units.</summary>
        public double DipWidth { get; }

        /// <summary>Gets the layout height in device independent units.</summary>
        public double DipHeight { get; }

        /// <summary>Gets the width in device pixels.</summary>
        public double PixelWidth { get; }

        /// <summary>Gets the height in device pixels.</summary>
        public double PixelHeight { get; }

        /// <summary>Gets the size to decode at.</summary>
        /// <param name="nativeWidth">The GIF width.</param>
        /// <param name="nativeHeight">The GIF height.</param>
        /// <param name="filter">The scaling filter set by the user.</param>
        /// <param name="downscale">Whether shrinking to the displayed size is wanted while there is no filter.</param>
        /// <returns>The size: with a filter the layout size (native when it is below 10), otherwise the displayed size when smaller than the GIF.</returns>
        public (int Width, int Height) DecodeSize(int nativeWidth, int nativeHeight, ScalingFilter filter, bool downscale)
        {
            if (filter != ScalingFilter.None)
            {
                // An explicit filter fits the bitmap to the layout size, as it always did.
                int width = Math.Max(1, (int)this.DipWidth);
                int height = Math.Max(1, (int)this.DipHeight);
                return width < 10 || height < 10 ? (nativeWidth, nativeHeight) : (width, height);
            }

            return downscale
                ? DisplayFit.Compute(nativeWidth, nativeHeight, this.PixelWidth, this.PixelHeight, this.Stretch)
                : (nativeWidth, nativeHeight);
        }
    }
}
