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
using System.Windows.Threading;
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
        private bool _downscale = true;
        private double _dpiScaleX = 1;
        private double _dpiScaleY = 1;
        private DispatcherTimer? _resizeTimer;
        private volatile DisplayBox _display = DisplayBox.Unknown;

        // A resize settles for this long before the bitmap is rebuilt for it.
        private const int ResizeDebounceMs = 150;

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
            // Decode frame 0 off the UI thread, at the size the image shows it (the layout is read as it is now).
            var (width, height) = this.DesiredBitmapSize();
            this._initialPixels = this.GetFramePixels(0, width, height, out this._initialWidth, out this._initialHeight);

            // The native prefetcher raced with disposal when GIFs were switched quickly; the decode-ahead
            // of the base class (enabled in AttachOnUi) replaces it and is stopped before the player is freed.
            this.Player!.EnablePrefetching = false;
        }

        /// <inheritdoc/>
        protected override void AttachOnUi()
        {
            var wb = this.NewBitmap(this._initialWidth, this._initialHeight);
            if (this._initialPixels != null && this._initialPixels.Length > 0)
            {
                wb.WritePixels(new Int32Rect(0, 0, this._initialWidth, this._initialHeight), this._initialPixels, this._initialWidth * 4, 0);
            }

            this._initialPixels = null;
            this._writeableBitmap = wb;
            this.Image.Source = wb;
            this.EnableDecodeAhead();
            this.Image.SizeChanged += this.OnImageSizeChanged;

            // The layout may have changed while loading.
            this.ApplyBitmapSize(false);
        }

        /// <summary>
        /// Turns shrinking to the displayed size on or off (on by default). Off keeps the bitmap at the GIF's size
        /// unless a scaling filter is set.
        /// </summary>
        /// <param name="enabled">Whether frames are decoded at the displayed size when that is smaller than the GIF.</param>
        internal override void SetDownscaleToDisplay(bool enabled)
        {
            if (this._downscale != enabled)
            {
                this._downscale = enabled;
                this.ApplyBitmapSize(true);
            }
        }

        // The bitmap keeps the layout size of the full GIF (its dpi shrinks with it), so shrinking never
        // changes how big an image without a fixed size is laid out.
        private WriteableBitmap NewBitmap(int width, int height)
        {
            int nativeWidth = this.Player?.Width ?? width;
            int nativeHeight = this.Player?.Height ?? height;
            return new WriteableBitmap(width, height, 96.0 * width / nativeWidth, 96.0 * height / nativeHeight, PixelFormats.Bgra32, null);
        }

        private void UpdateDpiScale()
        {
            try
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(this.Image);
                this._dpiScaleX = dpi.DpiScaleX;
                this._dpiScaleY = dpi.DpiScaleY;
            }
            catch (InvalidOperationException)
            {
                // Not on the UI thread or no dpi yet: the last known scale stays.
            }
        }

        /// <summary>Reads the image's layout. UI thread only; the worker decodes with the last reading.</summary>
        protected override void CaptureDisplay()
        {
            var image = this.Image;
            this.UpdateDpiScale();
            DisplayStretch stretch;
            switch (image.Stretch)
            {
                case Stretch.Fill:
                    stretch = DisplayStretch.Fill;
                    break;
                case Stretch.Uniform:
                    stretch = DisplayStretch.Uniform;
                    break;
                case Stretch.UniformToFill:
                    stretch = DisplayStretch.UniformToFill;
                    break;
                default:
                    stretch = DisplayStretch.None;
                    break;
            }

            if (image.StretchDirection == StretchDirection.UpOnly)
            {
                stretch = DisplayStretch.None;
            }

            double width = image.ActualWidth;
            double height = image.ActualHeight;
            this._display = new DisplayBox(stretch, width, height, width * this._dpiScaleX, height * this._dpiScaleY);
        }

        private (int Width, int Height) DesiredBitmapSize()
            => this._display.DecodeSize(this.Player?.Width ?? 0, this.Player?.Height ?? 0, this.CurrentScalingFilter, this._downscale);

        /// <summary>
        /// Rebuilds the bitmap when the size it should have differs from the current one: always when
        /// <paramref name="force"/>, otherwise only for a change of more than a quarter.
        /// </summary>
        private void ApplyBitmapSize(bool force)
        {
            if (this.IsDisposed || this.Player == null || this._writeableBitmap == null)
            {
                return;
            }

            this.CaptureDisplay();
            var (width, height) = this.DesiredBitmapSize();
            int current = this._writeableBitmap.PixelWidth;
            int currentHeight = this._writeableBitmap.PixelHeight;
            if (width < 1 || height < 1 || (width == current && height == currentHeight)
                || (!force && !DisplayFit.IsMeaningfulChange(current, currentHeight, width, height)))
            {
                return;
            }

            // Frames decoded for the old size are never shown.
            this.InvalidateDecodeAhead();
            this._writeableBitmap = this.NewBitmap(width, height);
            this._bitmapFrame = -1;
            this.Image.Source = this._writeableBitmap;
            this.RenderFrame(this.Player.CurrentFrame);
        }

        private void OnImageSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (this.IsDisposed)
            {
                return;
            }

            if (this._resizeTimer == null)
            {
                this._resizeTimer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(ResizeDebounceMs),
                };
                this._resizeTimer.Tick += this.OnResizeSettled;
            }

            this._resizeTimer.Stop();
            this._resizeTimer.Start();
        }

        private void OnResizeSettled(object? sender, EventArgs e)
        {
            this._resizeTimer?.Stop();
            this.ApplyBitmapSize(false);
        }

        /// <inheritdoc/>
        protected override void ReleaseVisuals()
        {
            this.Image.SizeChanged -= this.OnImageSizeChanged;
            this._resizeTimer?.Stop();
            this._resizeTimer = null;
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
                    this.CaptureDisplay();
                    var (targetWidth, targetHeight) = this.DesiredBitmapSize();

                    // Recreate bitmap if dimensions changed
                    if (this._writeableBitmap.PixelWidth != targetWidth ||
                        this._writeableBitmap.PixelHeight != targetHeight)
                    {
                        this.InvalidateDecodeAhead();
                        this._writeableBitmap = this.NewBitmap(targetWidth, targetHeight);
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

            // WritePixels blocks the UI thread until the render thread releases the bitmap (~1 ms a frame in a
            // busy app, profiled): skip instead, and draw this frame once the bitmap is free unless a newer one came.
            WriteableBitmap wb = this._writeableBitmap;
            if (!wb.TryLock(new Duration(TimeSpan.Zero)))
            {
                this.Image.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (!this.IsDisposed && this.Player?.CurrentFrame == frameIndex)
                    {
                        this.RenderFrame(frameIndex);
                    }
                }));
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
                    if (whole && this.CurrentScalingFilter == ScalingFilter.None)  // also at the shrunk size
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
            finally
            {
                wb.Unlock();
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
