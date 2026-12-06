// <copyright file="GifAnimationControllerD3D.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Runtime.InteropServices;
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
    internal sealed class GifAnimationControllerD3D : GifAnimationControllerBase
    {
        private readonly Image _image;
        private readonly string? _sourcePath;
        private readonly byte[]? _sourceBytes;
        private D3DImage? _d3dImage;
        private System.Threading.Timer? _threadingTimer;
        private bool _isDisposed;
        private int _generationId;

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationControllerD3D"/> class.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="path">The file path to the GIF image.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        public GifAnimationControllerD3D(Image image, string path, Action? onLoaded = null, Action<Exception>? onError = null)
        {
            this._image = image;
            this._sourcePath = path;
            this._sourceBytes = null;
            this._generationId = System.Environment.TickCount;

            this.BeginLoad(onLoaded, onError);
        }

        /// <summary>
        /// Initializes a new instance using in-memory GIF bytes.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="sourceBytes">The GIF data buffer.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        public GifAnimationControllerD3D(Image image, byte[] sourceBytes, Action? onLoaded = null, Action<Exception>? onError = null)
        {
            this._image = image;
            this._sourceBytes = sourceBytes;
            this._sourcePath = null;
            this._generationId = System.Environment.TickCount;

            this.BeginLoad(onLoaded, onError);
        }

        private void BeginLoad(Action? onLoaded, Action<Exception>? onError)
        {
            int capturedGenerationId = this._generationId;

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (this._isDisposed || this._generationId != capturedGenerationId)
                    {
                        return;
                    }

                    // Create player with D3D9Ex backend for WPF D3DImage optimization
                    this.Player = GifBolt.GifPlayer.CreateWithBackend(GifBolt.GifPlayer.Backend.D3D9Ex);

                    // Fall back to D3D11 if D3D9Ex is not available
                    if (this.Player == null)
                    {
                        this.Player = GifBolt.GifPlayer.CreateWithBackend(GifBolt.GifPlayer.Backend.D3D11);
                    }

                    // Fall back to Dummy if D3D11 is not available
                    if (this.Player == null)
                    {
                        this.Player = new GifBolt.GifPlayer();
                    }

                    bool loaded = this._sourceBytes != null
                        ? this.Player.Load(this._sourceBytes)
                        : this._sourcePath != null && this.Player.Load(this._sourcePath);

                    if (!loaded || this.Player == null)
                    {
                        var error = this._sourceBytes != null
                            ? new InvalidOperationException("Failed to load GIF from in-memory bytes.")
                            : new InvalidOperationException($"Failed to load GIF from path: {this._sourcePath}. File may not exist or be corrupt.");

                        this.Player?.Dispose();
                        this.Player = null;

                        if (!this._isDisposed && this._generationId == capturedGenerationId)
                        {
                            this._image.Dispatcher.BeginInvoke(() => onError?.Invoke(error));
                        }

                        return;
                    }

                    this._image.Dispatcher.BeginInvoke(() =>
                    {
                        if (this._isDisposed || this._generationId != capturedGenerationId)
                        {
                            return;
                        }
                        try
                        {
                            this._d3dImage = new D3DImage();
                            this._d3dImage.IsFrontBufferAvailableChanged += this.OnIsFrontBufferAvailableChanged;

                            this._image.Source = this._d3dImage;
                            this._image.Stretch = Stretch.Fill;

                            // Create the animation context and apply the pending repeat behavior BEFORE onLoaded starts playback
                            this.CreateContext();

                            onLoaded?.Invoke();
                        }
                        catch (Exception ex)
                        {
                            if (!this._isDisposed && this._generationId == capturedGenerationId)
                            {
                                onError?.Invoke(ex);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    if (!this._isDisposed && this._generationId == capturedGenerationId)
                    {
                        this._image.Dispatcher.BeginInvoke(() => onError?.Invoke(ex));
                    }
                }
            });
        }

        /// <summary>
        /// Starts playback of the animation.
        /// </summary>
        public override void Play()
        {
            if (this._isDisposed || this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            base.Play();

            if (this._d3dImage != null)
            {
                this.RenderFrame();
            }

            this._threadingTimer?.Dispose();
            this._threadingTimer = new System.Threading.Timer(
                this.OnTimerTick,
                null,
                GifPlayer.MinRenderIntervalMs,
                GifPlayer.MinRenderIntervalMs);
        }

        private void OnTimerTick(object? state)
        {
            if (this._isDisposed || this._d3dImage == null)
            {
                return;
            }

            // Marshal back to the UI thread
            this._image.Dispatcher.BeginInvoke(new Action(this.OnTimerTickUI));
        }

        private void OnTimerTickUI()
        {
            if (this._isDisposed || this._d3dImage == null || this._threadingTimer == null)
            {
                return;
            }

            try
            {
                // The native context decides when the next frame is due; RenderFrame advances it.
                if (this.AdvanceTick(out int frame, out int delayMs) != TickResult.Frame)
                {
                    return;
                }

                this.RenderFrame();
                string? fps = this.FrameShown(frame, delayMs);
                if (fps != null)
                {
                    AnimationBehavior.SetFpsText(this._image, fps);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[GifBolt] render error {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Pauses playback of the animation.
        /// </summary>
        public override void Pause()
        {
            if (this._isDisposed)
            {
                return;
            }

            base.Pause();
            this.StopTimer();
        }

        /// <summary>
        /// Stops playback and resets to the first frame.
        /// </summary>
        public override void Stop()
        {
            base.Stop();
            this.StopTimer();
        }

        private void StopTimer()
        {
            this._threadingTimer?.Dispose();
            this._threadingTimer = null;
        }

        private void RenderFrame()
        {
            if (this._isDisposed || this.Player == null || this._d3dImage == null)
            {
                return;
            }

            if (!this._d3dImage.IsFrontBufferAvailable)
            {
                return;
            }

            try
            {
                // Advance to next frame and update GPU texture (C++ handles looping and frame indices)
                if (!this.Player.AdvanceAndRenderFrame())
                {
                    return;
                }

                // Get the updated native D3D surface pointer for the current frame
                IntPtr texturePtr = this.Player.GetCurrentGpuTexturePtr();

                if (texturePtr != IntPtr.Zero)
                {
                    // GPU-accelerated path: Use native D3D surface directly
                    // Native surfaces are already BGRA32 with alpha channel preserved
                    this._d3dImage.Lock();
                    try
                    {
                        // Set the native D3D surface as back buffer
                        // Alpha transparency is preserved in the surface format
                        this._d3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, texturePtr);

                        // Mark the entire image as dirty for repaint
                        if (this.Player != null)
                        {
                            this._d3dImage.AddDirtyRect(new Int32Rect(0, 0, this.Player.Width, this.Player.Height));
                        }
                    }
                    finally
                    {
                        this._d3dImage.Unlock();
                    }
                }
            }
            catch (Exception ex)
            {
                // Swallow render errors
            }
        }

        private void OnIsFrontBufferAvailableChanged(object? sender, DependencyPropertyChangedEventArgs e)
        {
            if (this._d3dImage != null && this._d3dImage.IsFrontBufferAvailable && this.AnimationContext != System.IntPtr.Zero)
            {
                this.RenderFrame();
            }
        }

        /// <summary>
        /// Releases all resources held by the animation controller.
        /// </summary>
        public override void Dispose()
        {
            this._isDisposed = true;
            this._generationId = int.MinValue;

            this.StopTimer();

            if (this._d3dImage != null)
            {
                this._d3dImage.IsFrontBufferAvailableChanged -= this.OnIsFrontBufferAvailableChanged;
                this._d3dImage = null;
            }

            if (this.Player != null)
            {
                try
                {
                    this.Player.Stop();
                }
                catch
                {
                    // Swallow disposal errors
                }
            }

            base.Dispose();

            if (!this._image.Dispatcher.CheckAccess())
            {
                this._image.Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        this._image.Source = null;
                    }
                    catch
                    {
                        // Swallow errors if image is already disposed
                    }
                });
            }
            else
            {
                try
                {
                    this._image.Source = null;
                }
                catch
                {
                    // Swallow errors if image is already disposed
                }
            }

            GC.SuppressFinalize(this);
        }
    }
}
