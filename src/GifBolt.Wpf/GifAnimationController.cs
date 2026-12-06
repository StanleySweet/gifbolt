// <copyright file="GifAnimationController.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GifBolt;

namespace GifBolt.Wpf
{
    /// <summary>
    /// WPF-specific GIF animation controller using CompositionTarget.Rendering for frame timing.
    /// </summary>
    internal sealed class GifAnimationController : WpfControllerBase
    {
        private WriteableBitmap? _writeableBitmap;
        private int _bitmapFrame = -1;  // frame the bitmap shows in full, -1 when unknown
        private byte[]? _initialPixels;
        private int _initialWidth;
        private int _initialHeight;
        private byte[]? _cachedTransparentFill;
        private int _cachedFillWidth;
        private int _cachedFillHeight;

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationController"/> class from a file.
        /// Loading is asynchronous so the UI thread is never blocked.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="path">The file path to the GIF image.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        public GifAnimationController(Image image, string path, Action? onLoaded = null, Action<Exception>? onError = null)
            : base(image, path, null, onLoaded, onError)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationController"/> class using in-memory GIF bytes.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="sourceBytes">The image data.</param>
        /// <param name="onLoaded">The loaded callback.</param>
        /// <param name="onError">The error callback.</param>
        public GifAnimationController(Image image, byte[] sourceBytes, Action? onLoaded = null, Action<Exception>? onError = null)
            : base(image, null, sourceBytes, onLoaded, onError)
        {
        }

        /// <inheritdoc/>
        protected override GifPlayer CreatePlayer() => new GifPlayer();

        /// <inheritdoc/>
        protected override void PrepareInBackground()
        {
            // Decode frame 0 off the UI thread.
            this._initialPixels = this.GetFramePixels(0, (int)this.Image.ActualWidth, (int)this.Image.ActualHeight, out this._initialWidth, out this._initialHeight);

            // The native prefetcher raced with disposal when GIFs were switched quickly; the decode-ahead
            // of the base class (enabled in AttachOnUi) replaces it and is stopped before the player is freed.
            this.Player!.EnablePrefetching = false;
        }

        /// <inheritdoc/>
        protected override void AttachOnUi()
        {
            var wb = new WriteableBitmap(this._initialWidth, this._initialHeight, 96, 96, PixelFormats.Bgra32, null);
            if (this._initialPixels != null && this._initialPixels.Length > 0)
            {
                wb.WritePixels(new Int32Rect(0, 0, this._initialWidth, this._initialHeight), this._initialPixels, this._initialWidth * 4, 0);
            }

            this._initialPixels = null;
            this._writeableBitmap = wb;
            this.Image.Source = wb;
            this.EnableDecodeAhead();
        }

        /// <inheritdoc/>
        protected override void ReleaseVisuals()
        {
            this._writeableBitmap = null;
            this._bitmapFrame = -1;
        }

        /// <summary>
        /// Sets the scaling filter used when resizing frames.
        /// </summary>
        /// <param name="filter">The scaling filter (Nearest, Bilinear, Bicubic, Lanczos).</param>
        /// <remarks>
        /// When the filter changes, reinitializes the rendering pipeline and re-renders the current frame.
        /// </remarks>
        public override void SetScalingFilter(ScalingFilter filter)
        {
            if (this.CurrentScalingFilter == filter)
            {
                return; // No change
            }

            // Pause during filter change to avoid race conditions with the animation timer
            bool wasPlaying = this.IsPlaying;
            if (wasPlaying)
            {
                this.Pause();
            }

            this.CurrentScalingFilter = filter;

            // If we have a valid player and bitmap, reinitialize for the new filter
            if (this.Player != null && this._writeableBitmap != null && this.Image != null)
            {
                try
                {
                    int nativeWidth = this.Player.Width;
                    int nativeHeight = this.Player.Height;

                    // Get the current display size
                    int displayWidth = Math.Max(1, (int)this.Image.ActualWidth);
                    int displayHeight = Math.Max(1, (int)this.Image.ActualHeight);

                    if (displayWidth < 10 || displayHeight < 10)
                    {
                        displayWidth = nativeWidth;
                        displayHeight = nativeHeight;
                    }

                    // Determine target bitmap dimensions based on filter
                    int targetWidth = filter == ScalingFilter.None ? nativeWidth : displayWidth;
                    int targetHeight = filter == ScalingFilter.None ? nativeHeight : displayHeight;

                    // Recreate bitmap if dimensions changed
                    if (this._writeableBitmap.PixelWidth != targetWidth ||
                        this._writeableBitmap.PixelHeight != targetHeight)
                    {
                        this._writeableBitmap = new WriteableBitmap(
                            targetWidth,
                            targetHeight,
                            96,
                            96,
                            PixelFormats.Bgra32,
                            null);

                        this.Image.Source = this._writeableBitmap;
                    }

                    this._bitmapFrame = -1;

                    // Re-render the current frame with the new filter
                    this.RenderFrame(this.Player.CurrentFrame);
                }
                catch
                {
                    // Suppress errors during filter change
                }
            }

            // Resume playback if it was playing
            if (wasPlaying)
            {
                this.Play();
            }
        }

        /// <summary>
        /// Renders a specific frame to the WriteableBitmap atomically.
        /// Consolidates pixel buffer fetching and bitmap updates in a single call.
        /// </summary>
        /// <param name="frameIndex">The index of the frame to render.</param>
        protected override void RenderFrame(int frameIndex)
        {
            if (this.IsDisposed || this.Player == null || this._writeableBitmap == null)
            {
                return;
            }

            // The frame the bitmap shows in full, so the next frame can be written as only what changed.
            int shown = this._bitmapFrame;
            this._bitmapFrame = -1;
            try
            {
                int bw = this._writeableBitmap.PixelWidth;
                int bh = this._writeableBitmap.PixelHeight;
                if (!this.TryGetFrameRegion(frameIndex, bw, bh, shown, true, out FrameRegion region, out PixelBuffer buffer))
                {
                    buffer.Dispose();
                    return;
                }

                try
                {
                    if (this.IsDisposed || region.X + region.Width > bw || region.Y + region.Height > bh)
                    {
                        return;
                    }

                    if (region.Basis >= 0)
                    {
                        // Only the part that changed since the frame the bitmap shows (marks just that part dirty).
                        this._writeableBitmap.WritePixels(
                            new Int32Rect(0, 0, region.Width, region.Height), buffer.DataPointer, buffer.SizeInBytes, region.Width * 4, region.X, region.Y);
                        this._bitmapFrame = frameIndex;
                        return;
                    }

                    // A frame that covers the whole bitmap overwrites it; only a smaller one needs the clear.
                    bool whole = region.Width == bw && region.Height == bh;
                    if (!whole)
                    {
                        this.FillTransparent(bw, bh);
                    }

                    this._writeableBitmap.WritePixels(
                        new Int32Rect(0, 0, region.Width, region.Height), buffer.DataPointer, buffer.SizeInBytes, region.Width * 4);
                    if (whole && this.CurrentScalingFilter == ScalingFilter.None)
                    {
                        this._bitmapFrame = frameIndex;
                    }
                }
                finally
                {
                    buffer.Dispose();
                }
            }
            catch (Exception ex)
            {
                this.OnRenderError(ex);
            }
        }

        /// <summary>
        /// Fills the bitmap with transparent pixels (reuses cached buffer).
        /// </summary>
        private void FillTransparent(int width, int height)
        {
            int requiredSize = width * height * 4;

            // Reuse cached transparent buffer if dimensions match
            if (this._cachedTransparentFill == null ||
                this._cachedFillWidth != width ||
                this._cachedFillHeight != height)
            {
                this._cachedTransparentFill = new byte[requiredSize];
                this._cachedFillWidth = width;
                this._cachedFillHeight = height;
            }

            // Write the zeroed (transparent) buffer to bitmap
            if (this._writeableBitmap != null)
            {
                this._writeableBitmap.WritePixels(
                    new Int32Rect(0, 0, width, height),
                    this._cachedTransparentFill,
                    width * 4,
                    0);
            }
        }

    }
}
