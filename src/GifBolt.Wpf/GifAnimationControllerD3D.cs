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
        protected override void AttachOnUi()
        {
            this._d3dImage = new D3DImage();
            this._d3dImage.IsFrontBufferAvailableChanged += this.OnIsFrontBufferAvailableChanged;
            this.Image.Source = this._d3dImage;
            this.Image.Stretch = Stretch.Fill;
        }

        /// <inheritdoc/>
        protected override void ReleaseVisuals()
        {
            if (this._d3dImage != null)
            {
                this._d3dImage.IsFrontBufferAvailableChanged -= this.OnIsFrontBufferAvailableChanged;
                this._d3dImage = null;
            }
        }

        /// <inheritdoc/>
        protected override void RenderFrame(int frameIndex)
        {
            if (this.IsDisposed || this.Player == null || this._d3dImage == null || !this._d3dImage.IsFrontBufferAvailable)
            {
                return;
            }

            // The native side advances, wraps and uploads the frame; frameIndex is not needed.
            if (!this.Player.AdvanceAndRenderFrame())
            {
                return;
            }

            IntPtr texturePtr = this.Player.GetCurrentGpuTexturePtr();
            if (texturePtr == IntPtr.Zero)
            {
                return;
            }

            // The native surface is BGRA32 with alpha, so it goes straight into the D3DImage.
            this._d3dImage.Lock();
            try
            {
                this._d3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, texturePtr);
                this._d3dImage.AddDirtyRect(new Int32Rect(0, 0, this.Player.Width, this.Player.Height));
            }
            finally
            {
                this._d3dImage.Unlock();
            }
        }

        private void OnIsFrontBufferAvailableChanged(object? sender, DependencyPropertyChangedEventArgs e)
        {
            if (this._d3dImage != null && this._d3dImage.IsFrontBufferAvailable && this.AnimationContext != IntPtr.Zero)
            {
                this.RenderFrame(0);
            }
        }
    }
}
