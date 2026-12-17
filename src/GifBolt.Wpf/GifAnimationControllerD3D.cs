// <copyright file="GifAnimationControllerD3D.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace GifBolt.Wpf
{
    /// <summary>
    /// GPU-accelerated GIF animation controller using D3DImage for direct DirectX interop.
    /// </summary>
    /// <remarks>
    /// This controller provides maximum performance by eliminating CPU-to-GPU memory copies.
    /// DirectX texture is rendered directly into WPF's composition pipeline via D3DImage.
    /// Requires Windows Vista or later with DirectX 9Ex or DirectX 11 compatible hardware.
    /// </remarks>
    internal sealed class GifAnimationControllerD3D : WpfControllerBase
    {
        private D3DImage? _d3dImage;
        private IntPtr _backBuffer;
        private int _skippedFrame = -1;

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationControllerD3D"/> class from a file.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="path">The file path to the GIF image.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        public GifAnimationControllerD3D(Image image, string path, Action? onLoaded = null, Action<Exception>? onError = null)
            : base(image, path, null, onLoaded, onError)
        {
        }

        /// <summary>
        /// Initializes a new instance using in-memory GIF bytes.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="sourceBytes">The GIF data buffer.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        public GifAnimationControllerD3D(Image image, byte[] sourceBytes, Action? onLoaded = null, Action<Exception>? onError = null)
            : base(image, null, sourceBytes, onLoaded, onError)
        {
        }

        /// <inheritdoc/>
        protected override GifPlayer CreatePlayer()
        {
            // D3D9Ex for D3DImage, then D3D11, then the software dummy backend.
            return GifPlayer.CreateWithBackend(GifPlayer.Backend.D3D9Ex)
                ?? GifPlayer.CreateWithBackend(GifPlayer.Backend.D3D11)
                ?? new GifPlayer();
        }

        /// <inheritdoc/>
        protected override void PrepareInBackground()
        {
            // The decode-ahead of the base class replaces the native prefetcher (see GifAnimationController).
            this.Player!.EnablePrefetching = false;
        }

        /// <inheritdoc/>
        protected override void AttachOnUi()
        {
            this._d3dImage = new D3DImage();
            this._d3dImage.IsFrontBufferAvailableChanged += this.OnIsFrontBufferAvailableChanged;
            this.Image.Source = this._d3dImage;
            this.Image.Stretch = Stretch.Fill;
            this.EnableDecodeAhead();
        }

        /// <inheritdoc/>
        protected override void ReleaseVisuals()
        {
            CompositionTarget.Rendering -= this.OnRetryRendering;
            this._skippedFrame = -1;
            if (this._d3dImage != null)
            {
                this._d3dImage.IsFrontBufferAvailableChanged -= this.OnIsFrontBufferAvailableChanged;
                this._d3dImage = null;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The frame is decoded and converted to BGRA on a thread-pool thread (decode-ahead, like the bitmap
        /// mode); only the upload to the texture and the D3DImage calls run here. The upload cannot leave the
        /// UI thread: the texture belongs to the D3D9Ex device and D3DImage.Lock / SetBackBuffer are UI-thread
        /// only.
        /// </remarks>
        protected override void RenderFrame(int frameIndex)
        {
            GifPlayer? player = this.Player;
            D3DImage? d3dImage = this._d3dImage;
            if (this.IsDisposed || player == null || d3dImage == null || !d3dImage.IsFrontBufferAvailable)
            {
                return;
            }

            // WPF is still copying the last frame: retry at the next render pass, before decoding anything,
            // rather than block the UI thread or decode the same frame again. A failed TryLock still counts
            // as a lock (unlike WriteableBitmap's), so it is released here or the image stays locked for good.
            if (!d3dImage.TryLock(new Duration(TimeSpan.Zero)))
            {
                d3dImage.Unlock();
                this.RetryOnNextRender(frameIndex);
                return;
            }

            try
            {
                if (!this.TryGetFrameRegion(frameIndex, player.Width, player.Height, -1, false, out FrameRegion region, out PixelBuffer buffer))
                {
                    buffer.Dispose();
                    return;
                }

                try
                {
                    if (!this.IsDisposed && region.Width == player.Width && region.Height == player.Height)
                    {
                        this.ShowFrame(player, d3dImage, buffer);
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
                d3dImage.Unlock();
            }
        }

        /// <summary>
        /// One back buffer for the whole life of the image, rewritten under D3DImage.Lock: WPF does not read it
        /// meanwhile, and SetBackBuffer is only called again when the surface or the front buffer changed.
        /// </summary>
        private void ShowFrame(GifPlayer player, D3DImage d3dImage, PixelBuffer buffer)
        {
            // The native surface is BGRA32 with alpha, so it goes straight into the D3DImage.
            IntPtr surface = player.UploadGpuPixels(buffer.DataPointer, buffer.SizeInBytes);
            if (surface == IntPtr.Zero)
            {
                // The GPU did not finish in time (or no GPU backend): nothing to show for this frame.
                return;
            }

            if (surface != this._backBuffer)
            {
                // D3DImage takes its own reference; the native pointer is borrowed.
                d3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surface);
                this._backBuffer = surface;
            }

            d3dImage.AddDirtyRect(new Int32Rect(0, 0, player.Width, player.Height));
        }

        private void RetryOnNextRender(int frameIndex)
        {
            // Only the newest skipped frame is retried, so the last frame of a non-looping GIF is not lost.
            if (this._skippedFrame < 0)
            {
                CompositionTarget.Rendering += this.OnRetryRendering;
            }

            this._skippedFrame = frameIndex;
        }

        private void OnRetryRendering(object? sender, EventArgs e)
        {
            CompositionTarget.Rendering -= this.OnRetryRendering;
            int frame = this._skippedFrame;
            this._skippedFrame = -1;
            if (!this.IsDisposed && this.Player?.CurrentFrame == frame)
            {
                this.RenderFrame(frame);
            }
        }

        private void OnIsFrontBufferAvailableChanged(object? sender, DependencyPropertyChangedEventArgs e)
        {
            if (this._d3dImage != null && this._d3dImage.IsFrontBufferAvailable && this.AnimationContext != IntPtr.Zero)
            {
                // The front buffer is new: the back buffer must be set again.
                this._backBuffer = IntPtr.Zero;
                this.RenderFrame(0);
            }
        }
    }
}
