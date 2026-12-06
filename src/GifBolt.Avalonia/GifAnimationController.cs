// <copyright file="GifAnimationController.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GifBolt.Avalonia
{
    /// <summary>
    /// Avalonia-specific GIF animation controller using DispatcherTimer for frame timing.
    /// </summary>
    /// <remarks>
    /// Manages GIF animation playback on Avalonia Image controls using a WriteableBitmap
    /// and DispatcherTimer for frame timing. Handles asynchronous loading and frame rendering.
    /// </remarks>
    public sealed class GifAnimationController : GifAnimationControllerBase
    {
        private readonly Image _image;
        private WriteableBitmap? _writeableBitmap;
        private DispatcherTimer? _animationTimer;
        private bool _wasPlayingBeforeHidden;
        private byte[]? _frameBuffer;

        /// <summary>
        /// Gets the width of the GIF in pixels.
        /// </summary>
        public int Width => this.Player?.Width ?? 0;

        /// <summary>
        /// Gets the height of the GIF in pixels.
        /// </summary>
        public int Height => this.Player?.Height ?? 0;

        /// <summary>
        /// Gets the total number of frames in the GIF.
        /// </summary>
        public int FrameCount => this.Player?.FrameCount ?? 0;

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationController"/> class.
        /// </summary>
        /// <remarks>
        /// Asynchronously loads the GIF file and initializes the animation timer.
        /// All UI updates are marshaled to the dispatcher thread.
        /// </remarks>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="path">The file path to the GIF image.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        /// <param name="cacheFrames">Whether to cache decoded frames in memory for repeated playback.</param>
        /// <exception cref="ArgumentNullException">When image or path is null.</exception>
        public GifAnimationController(Image image, string path, Action? onLoaded = null, Action<Exception>? onError = null, bool cacheFrames = false)
            : base()
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentNullException(nameof(path));
            }

            this._image = image;

            // Subscribe to visibility changes for automatic pause/resume
            this._image.AttachedToVisualTree += this.OnImageAttachedToVisualTree;
            this._image.DetachedFromVisualTree += this.OnImageDetachedFromVisualTree;
            this._image.PropertyChanged += this.OnImagePropertyChanged;

            // Load the GIF asynchronously to avoid blocking the UI thread
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // Initialize player and set min frame delay BEFORE loading
                    this.Player = new GifPlayer();
                    this.Player.MinFrameDelayMs = GifPlayer.DefaultMinFrameDelayMs;

                    if (!this.Player.Load(path))
                    {
                        var error = new InvalidOperationException($"Failed to load GIF from path: {path}. File may not exist or be corrupt.");
                        this.Player.Dispose();
                        this.Player = null;
                        Dispatcher.UIThread.Post(() => onError?.Invoke(error));
                        return;
                    }

                    WriteableBitmap wb;
                    byte[]? initialPixels = null;

                    // Check if scaling is disabled (None filter) or enabled
                    if (this.CurrentScalingFilter == ScalingFilter.None)
                    {
                        // Use native GIF resolution without scaling
                        wb = new WriteableBitmap(
                            new PixelSize(this.Player.Width, this.Player.Height),
                            new Vector(96, 96),
                            PixelFormat.Bgra8888,
                            AlphaFormat.Premul);

                        if (this.Player.TryGetFramePixelsBgra32PremultipliedBuffer(0, out var pixelBuffer) &&
                            pixelBuffer.IsValid && pixelBuffer.SizeInBytes > 0)
                        {
                            initialPixels = pixelBuffer.ToArray();
                            pixelBuffer.Dispose();
                        }
                    }
                    else
                    {
                        // Scale to display size with selected filter
                        int displayWidth = Math.Max(1, (int)this._image.Bounds.Width);
                        int displayHeight = Math.Max(1, (int)this._image.Bounds.Height);

                        if (displayWidth < 10 || displayHeight < 10)
                        {
                            displayWidth = this.Player.Width;
                            displayHeight = this.Player.Height;
                        }

                        // Get scaled frame 0 pixels on background thread
                        if (this.Player.TryGetFramePixelsBgra32PremultipliedScaledBuffer(
                            0,
                            displayWidth,
                            displayHeight,
                            out var scaledPixelBuffer,
                            out int outWidth,
                            out int outHeight,
                            filter: this.CurrentScalingFilter) &&
                            scaledPixelBuffer.IsValid && scaledPixelBuffer.SizeInBytes > 0)
                        {
                            wb = new WriteableBitmap(
                                new PixelSize(outWidth, outHeight),
                                new Vector(96, 96),
                                PixelFormat.Bgra8888,
                                AlphaFormat.Premul);

                            initialPixels = scaledPixelBuffer.ToArray();
                            scaledPixelBuffer.Dispose();
                        }
                        else
                        {
                            // Fallback: failed to get scaled pixels
                            var error = new InvalidOperationException("Failed to decode initial frame.");
                            Dispatcher.UIThread.Post(() => onError?.Invoke(error));
                            return;
                        }
                    }

                    // Copy pixels to bitmap on background thread
                    if (initialPixels != null)
                    {
                        using (var buffer = wb.Lock())
                        {
                            Marshal.Copy(initialPixels, 0, buffer.Address, initialPixels.Length);
                        }

                        Dispatcher.UIThread.Post(() =>
                        {
                            this._writeableBitmap = wb;
                            this._image.Source = this._writeableBitmap;
                            this._image.InvalidateVisual();

                            this._animationTimer = new DispatcherTimer
                            {
                                Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs),
                            };
                            this._animationTimer.Tick += this.OnRenderTick;

                            this.CreateContext();

                            onLoaded?.Invoke();
                        });
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.UIThread.Post(() => onError?.Invoke(ex));
                }
            });
        }

        /// <summary>
        /// Sets the scaling filter used when resizing frames.
        /// </summary>
        /// <remarks>
        /// When the filter changes, reinitializes the rendering pipeline and re-renders the current frame.
        /// </remarks>
        /// <param name="filter">The scaling filter (Nearest, Bilinear, Bicubic, Lanczos).</param>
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
            if (this.Player != null && this._writeableBitmap != null && this._image != null)
            {
                try
                {
                    int nativeWidth = this.Player.Width;
                    int nativeHeight = this.Player.Height;

                    // Get the current display size
                    int displayWidth = Math.Max(1, (int)this._image.Bounds.Width);
                    int displayHeight = Math.Max(1, (int)this._image.Bounds.Height);

                    if (displayWidth < 10 || displayHeight < 10)
                    {
                        displayWidth = nativeWidth;
                        displayHeight = nativeHeight;
                    }

                    // Determine target bitmap dimensions based on filter
                    int targetWidth = filter == ScalingFilter.None ? nativeWidth : displayWidth;
                    int targetHeight = filter == ScalingFilter.None ? nativeHeight : displayHeight;

                    // Recreate bitmap if dimensions changed
                    if (this._writeableBitmap.PixelSize.Width != targetWidth ||
                        this._writeableBitmap.PixelSize.Height != targetHeight)
                    {
                        this._writeableBitmap = new WriteableBitmap(
                            new PixelSize(targetWidth, targetHeight),
                            new Vector(96, 96),
                            PixelFormat.Bgra8888,
                            AlphaFormat.Premul);

                        this._image.Source = this._writeableBitmap;
                    }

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
        /// Starts playback of the animation.
        /// </summary>
        /// <remarks>
        /// Starts the animation timer and begins rendering frames based on the GIF metadata delays.
        /// </remarks>
        public override void Play()
        {
            if (this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            base.Play();

            if (this._writeableBitmap != null)
            {
                this.RenderFrame(this.Player.CurrentFrame);
            }

            if (this._animationTimer != null)
            {
                this._animationTimer.Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs);
                this._animationTimer.Start();
            }
        }

        /// <summary>
        /// Pauses playback of the animation, keeping the current frame.
        /// </summary>
        public override void Pause()
        {
            base.Pause();
            this._animationTimer?.Stop();
        }

        /// <summary>
        /// Stops playback and resets to the first frame.
        /// </summary>
        public override void Stop()
        {
            base.Stop();
            this._animationTimer?.Stop();
        }

        /// <summary>
        /// Renders a specific frame to the WriteableBitmap.
        /// </summary>
        /// <remarks>
        /// Thread-safe method that locks the bitmap, copies pixel data, and invalidates
        /// the visual to trigger a redraw.
        /// </remarks>
        /// <param name="frameIndex">The index of the frame to render.</param>
        private void RenderFrame(int frameIndex)
        {
            if (this.Player == null || this._writeableBitmap == null)
            {
                return;
            }

            try
            {
                byte[] bgraPixels;
                bool success;

                // Check if scaling is disabled or enabled
                if (this.CurrentScalingFilter == ScalingFilter.None)
                {
                    // Use native resolution without scaling
                    if (this.Player.TryGetFramePixelsBgra32PremultipliedBuffer(frameIndex, out var pixelBuffer) &&
                        pixelBuffer.IsValid && pixelBuffer.SizeInBytes > 0)
                    {
                        bgraPixels = pixelBuffer.ToArray();
                        pixelBuffer.Dispose();
                        success = true;
                    }
                    else
                    {
                        bgraPixels = Array.Empty<byte>();
                        success = false;
                    }
                }
                else
                {
                    // Scale to display size with selected filter
                    int displayWidth = this._writeableBitmap.PixelSize.Width;
                    int displayHeight = this._writeableBitmap.PixelSize.Height;

                    if (this.Player.TryGetFramePixelsBgra32PremultipliedScaledBuffer(
                        frameIndex,
                        displayWidth,
                        displayHeight,
                        out var scaledPixelBuffer,
                        out int outWidth,
                        out int outHeight,
                        filter: this.CurrentScalingFilter) &&
                        scaledPixelBuffer.IsValid && scaledPixelBuffer.SizeInBytes > 0)
                    {
                        bgraPixels = scaledPixelBuffer.ToArray();
                        scaledPixelBuffer.Dispose();
                        success = true;
                    }
                    else
                    {
                        bgraPixels = Array.Empty<byte>();
                        success = false;
                    }
                }

                if (success)
                {
                    if (bgraPixels.Length == 0)
                    {
                        return;
                    }

                    using (var buffer = this._writeableBitmap.Lock())
                    {
                        Marshal.Copy(bgraPixels, 0, buffer.Address, bgraPixels.Length);
                    }

                    this._image.InvalidateVisual();
                }
            }
            catch
            {
                // Suppress render errors to avoid interrupting animation loop
            }
        }

        /// <summary>
        /// Handles the animation timer tick event: advances the native context and renders a due frame.
        /// </summary>
        private void OnRenderTick(object? sender, EventArgs e)
        {
            if (this._writeableBitmap == null)
            {
                return;
            }

            try
            {
                if (this.AdvanceTick(out int frame, out int delayMs) != TickResult.Frame)
                {
                    return;
                }

                this.RenderFrame(frame);
                string? fps = this.FrameShown(frame, delayMs);
                if (fps != null)
                {
                    AnimationBehavior.SetFpsText(this._image, fps);
                }
            }
            catch
            {
                // Suppress render errors to avoid interrupting the animation loop
            }
        }

        /// <summary>
        /// Handles the Image control being attached to the visual tree.
        /// Resumes animation if it was playing before detachment.
        /// </summary>
        /// <param name="sender">The Image control.</param>
        /// <param name="e">Event arguments.</param>
        private void OnImageAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            // Check if we should resume playback
            if (this._wasPlayingBeforeHidden && !this.IsPlaying)
            {
                this._wasPlayingBeforeHidden = false;
                this.Play();
                return;
            }

            // Also check visibility in case it wasn't already triggered
            if (this._image.IsVisible && this._wasPlayingBeforeHidden && !this.IsPlaying)
            {
                this._wasPlayingBeforeHidden = false;
                this.Play();
            }
        }

        /// <summary>
        /// Handles the Image control being detached from the visual tree.
        /// Pauses animation to save resources when not visible.
        /// </summary>
        /// <param name="sender">The Image control.</param>
        /// <param name="e">Event arguments.</param>
        private void OnImageDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (this.IsPlaying)
            {
                this._wasPlayingBeforeHidden = true;
                this.Pause();
            }
        }

        /// <summary>
        /// Handles property changes on the Image control to monitor IsVisible.
        /// Pauses/resumes animation based on visibility to save resources.
        /// </summary>
        /// <param name="sender">The Image control.</param>
        /// <param name="e">Property changed event arguments.</param>
        private void OnImagePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property.Name != nameof(this._image.IsVisible))
            {
                return;
            }

            bool isVisible = this._image.IsVisible;

            if (!isVisible && this.IsPlaying)
            {
                // Image became hidden while playing - pause and remember state
                this._wasPlayingBeforeHidden = true;
                this.Pause();
            }
            else if (isVisible && this._wasPlayingBeforeHidden)
            {
                // Image became visible again and was playing before - resume
                this._wasPlayingBeforeHidden = false;
                this.Play();
            }
        }

        /// <summary>
        /// Releases all resources held by the animation controller.
        /// </summary>
        /// <remarks>
        /// Stops the animation timer and disposes the underlying player.
        /// </remarks>
        public override void Dispose()
        {
            // Unsubscribe from visibility events
            this._image.AttachedToVisualTree -= this.OnImageAttachedToVisualTree;
            this._image.DetachedFromVisualTree -= this.OnImageDetachedFromVisualTree;
            this._image.PropertyChanged -= this.OnImagePropertyChanged;

            this._animationTimer?.Stop();
            this._animationTimer = null;

            base.Dispose();
        }
    }
}
