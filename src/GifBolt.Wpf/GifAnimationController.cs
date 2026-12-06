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
    internal sealed class GifAnimationController : GifAnimationControllerBase
    {
        private readonly Image _image;
        private readonly string? _sourcePath;
        private readonly byte[]? _sourceBytes;
        private WriteableBitmap? _writeableBitmap;
        private DispatcherTimer? _renderTimer;
        private bool _isDisposed;
        private int _generationId;
        private int _contextGenerationId;  // Track which generation created the current animation context
        private volatile bool _shouldSkipRender;  // Volatile flag to immediately block render operations during GIF switching
        private bool _wasPlayingBeforeHidden;
        private int _lastRenderedFrame = -1;  // Track last rendered frame to prevent duplicate renders
        private byte[]? _cachedTransparentFill;
        private int _cachedFillWidth;
        private int _cachedFillHeight;

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationController"/> class.
        /// Performs asynchronous loading to avoid blocking the UI thread.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="path">The file path to the GIF image.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        public GifAnimationController(Image image, string path, Action? onLoaded = null, Action<Exception>? onError = null)
        {
            this._image = image;
            this._sourcePath = path;
            this._sourceBytes = null;
            this._generationId = System.Environment.TickCount; // Unique ID for this instance

            // Subscribe to visibility changes for automatic pause/resume
            this._image.IsVisibleChanged += this.OnImageVisibilityChanged;

            this.BeginLoad(onLoaded, onError);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationController"/> class using in-memory GIF bytes.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="sourceBytes">The image data.</param>
        /// <param name="onLoaded">The loaded callback.</param>
        /// <param name="onError">The error callback.</param>
        public GifAnimationController(Image image, byte[] sourceBytes, Action? onLoaded = null, Action<Exception>? onError = null)
        {
            this._image = image;
            this._sourceBytes = sourceBytes;
            this._sourcePath = null;
            this._generationId = System.Environment.TickCount;

            // Subscribe to visibility changes for automatic pause/resume
            this._image.IsVisibleChanged += this.OnImageVisibilityChanged;

            this.BeginLoad(onLoaded, onError);
        }

        private void BeginLoad(Action? onLoaded, Action<Exception>? onError)
        {
            // CRITICAL: Set flag FIRST to immediately block any render operations
            this._shouldSkipRender = true;

            // CRITICAL: Increment generation ID to invalidate ALL pending operations
            this._generationId = unchecked(this._generationId + 1);
            int capturedGenerationId = this._generationId;

            // CRITICAL: Stop old timer BEFORE loading new GIF to prevent race conditions
            if (this._renderTimer != null)
            {
                this._renderTimer.Stop();
                this._renderTimer.Tick -= this.OnRenderTick;
                this._renderTimer = null;  // Clear reference to ensure no stale callbacks
            }

            // Clear image source IMMEDIATELY on UI thread to prevent old image flashing
            try
            {
                this._image.Source = null;
            }
            catch { }

            // Schedule cleanup for after UI is updated
            this._image.Dispatcher.BeginInvoke(() =>
            {
                // Destroy old animation context - CRITICAL for cleaning up native resources
                if (this.AnimationContext != System.IntPtr.Zero)
                {
                    try
                    {
                        GifPlayer.DestroyAnimationContext(this.AnimationContext);
                    }
                    catch { }
                    this.AnimationContext = System.IntPtr.Zero;
                }

                // CRITICAL: Fully dispose old player
                // This ensures prefetch thread is completely shut down
                if (this.Player != null)
                {
                    try
                    {
                        this.Player.Stop();
                        this.Player.Dispose();  // Full disposal to stop prefetch thread
                    }
                    catch { }
                    this.Player = null;  // Clear reference
                }

                // Reset render state
                this._lastRenderedFrame = -1;
            });  // Use normal priority

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // CRITICAL: Wait for old player to be fully disposed before creating new one
                    // This ensures the prefetch thread from the old GIF has completely shut down
                    System.Threading.Thread.Sleep(50);

                    if (this._isDisposed || this._generationId != capturedGenerationId)
                    {
                        return;
                    }

                    this.Player = new GifBolt.GifPlayer();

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

                    // Get initial frame pixels (consolidates scaling logic)
                    byte[]? initialPixels = this.GetFramePixels(0, out int scaledWidth, out int scaledHeight);

                    // DISABLED: Prefetching causes crashes when switching GIFs frequently
                    // The race condition between prefetch thread and context destruction is too risky
                    // Re-enable only after implementing proper thread-safe synchronization
                    if (this.Player != null)
                    {
                        this.Player.EnablePrefetching = false;  // Safer: decode on-demand with fallback
                    }

                    this._image.Dispatcher.BeginInvoke(() =>
                    {
                        if (this._isDisposed || this._generationId != capturedGenerationId)
                        {
                            return;
                        }

                        try
                        {
                            var wb = new WriteableBitmap(
                                scaledWidth,
                                scaledHeight,
                                96,
                                96,
                                PixelFormats.Bgra32,
                                null);

                            if (initialPixels != null && initialPixels.Length > 0)
                            {
                                wb.WritePixels(
                                    new Int32Rect(0, 0, scaledWidth, scaledHeight),
                                    initialPixels,
                                    scaledWidth * 4,
                                    0);
                            }

                            this._writeableBitmap = wb;
                            this._image.Source = this._writeableBitmap;

                            this._renderTimer = new DispatcherTimer(DispatcherPriority.Render);
                            this._renderTimer.Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs);
                            this._renderTimer.Tick += this.OnRenderTick;

                            // Create the animation context and apply the pending repeat behavior BEFORE onLoaded starts playback
                            this.CreateContext();
                            this._contextGenerationId = capturedGenerationId;

                            // CRITICAL: Re-enable rendering now that everything is properly initialized
                            this._shouldSkipRender = false;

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

            if (this._writeableBitmap != null)
            {
                this.RenderFrame(this.Player.CurrentFrame);
            }

            if (this._renderTimer != null)
            {
                this._renderTimer.Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs);
                this._renderTimer.Start();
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
            this._renderTimer?.Stop();
        }

        /// <summary>
        /// Stops playback and resets to the first frame.
        /// </summary>
        public override void Stop()
        {
            base.Stop();
            this._renderTimer?.Stop();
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
            bool wasPlaying = this.AnimationContext != System.IntPtr.Zero &&
                              GifPlayer.GetAnimationState(this.AnimationContext).IsPlaying != 0;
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
                    int displayWidth = Math.Max(1, (int)this._image.ActualWidth);
                    int displayHeight = Math.Max(1, (int)this._image.ActualHeight);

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
        /// Renders a specific frame to the WriteableBitmap atomically.
        /// Consolidates pixel buffer fetching and bitmap updates in a single call.
        /// </summary>
        /// <param name="frameIndex">The index of the frame to render.</param>
        private void RenderFrame(int frameIndex)
        {
            if (this._isDisposed || this.Player == null || this._writeableBitmap == null)
            {
                return;
            }

            try
            {
                // Always clear bitmap first to prevent background flicker between frames
                this.FillTransparent(this._writeableBitmap.PixelWidth, this._writeableBitmap.PixelHeight);

                // Single consolidate call to get frame pixels (avoids duplicate scaling logic)
                byte[]? bgraPixels = this.GetFramePixels(frameIndex, out int outWidth, out int outHeight);

                // Only render frame data if we have valid pixels
                if (bgraPixels != null && bgraPixels.Length > 0 && !this._isDisposed)
                {
                    // Write frame pixels to bitmap
                    this._writeableBitmap.WritePixels(
                        new Int32Rect(0, 0, outWidth, outHeight),
                        bgraPixels,
                        outWidth * 4,
                        0);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[GifBolt] render error {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Gets frame pixels, handling both scaled and unscaled rendering in a single method.
        /// Dynamically determines dimensions during initial load vs rendering phases.
        /// </summary>
        private byte[]? GetFramePixels(int frameIndex, out int outWidth, out int outHeight)
        {
            outWidth = 0;
            outHeight = 0;

            if (this.Player == null)
            {
                return null;
            }

            // Unscaled rendering - use native GIF resolution
            if (this.CurrentScalingFilter == ScalingFilter.None)
            {
                if (this.Player.TryGetFramePixelsBgra32PremultipliedBuffer(frameIndex, out var pixelBuffer) &&
                    pixelBuffer.IsValid && pixelBuffer.SizeInBytes > 0)
                {
                    byte[] pixels = pixelBuffer.ToArray();
                    pixelBuffer.Dispose();
                    outWidth = this.Player.Width;
                    outHeight = this.Player.Height;
                    return pixels;
                }
            }
            else
            {
                // Scaled rendering - determine target size dynamically
                int displayWidth = this.Player.Width;
                int displayHeight = this.Player.Height;

                // During rendering, use bitmap size if available
                if (this._writeableBitmap != null)
                {
                    displayWidth = this._writeableBitmap.PixelWidth;
                    displayHeight = this._writeableBitmap.PixelHeight;
                }
                // During initial load, try to use image actual size
                else if (this._image?.ActualWidth > 0 && this._image?.ActualHeight > 0)
                {
                    displayWidth = Math.Max(1, (int)this._image.ActualWidth);
                    displayHeight = Math.Max(1, (int)this._image.ActualHeight);
                    if (displayWidth < 10 || displayHeight < 10)
                    {
                        displayWidth = this.Player.Width;
                        displayHeight = this.Player.Height;
                    }
                }

                if (this.Player.TryGetFramePixelsBgra32PremultipliedScaledBuffer(
                    frameIndex,
                    displayWidth,
                    displayHeight,
                    out var scaledPixelBuffer,
                    out outWidth,
                    out outHeight,
                    filter: this.CurrentScalingFilter) &&
                    scaledPixelBuffer.IsValid && scaledPixelBuffer.SizeInBytes > 0)
                {
                    byte[] pixels = scaledPixelBuffer.ToArray();
                    scaledPixelBuffer.Dispose();
                    return pixels;
                }
            }

            return null;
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

        private void OnRenderTick(object? sender, EventArgs e)
        {
            // Skip flag and generation check block stale ticks while a GIF is being switched.
            if (this._shouldSkipRender || this._isDisposed || this._contextGenerationId != this._generationId
                || this._writeableBitmap == null)
            {
                return;
            }

            try
            {
                if (this.AdvanceTick(out int frame, out int delayMs) != TickResult.Frame)
                {
                    return;
                }

                this._lastRenderedFrame = frame;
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
        /// Handles visibility changes of the Image control.
        /// Pauses animation when hidden and resumes when visible to save resources.
        /// </summary>
        /// <param name="sender">The Image control.</param>
        /// <param name="e">Event arguments.</param>
        private void OnImageVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (this._isDisposed || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            bool isVisible = this._image.IsVisible;
            var state = GifPlayer.GetAnimationState(this.AnimationContext);
            bool isPlaying = state.IsPlaying != 0;

            if (!isVisible && isPlaying)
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
        public override void Dispose()
        {
            // Set disposed flag FIRST to block any pending operations
            this._isDisposed = true;
            this._generationId = int.MinValue; // Invalidate generation ID to block pending operations

            // Unsubscribe from visibility changes
            this._image.IsVisibleChanged -= this.OnImageVisibilityChanged;

            // Stop render timer FIRST - critical for preventing race conditions during cleanup
            if (this._renderTimer != null)
            {
                this._renderTimer.Stop();
                this._renderTimer = null;
            }

            // Dispose player and stop prefetching thread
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

            // Call base Dispose to clean up player
            base.Dispose();

            // Release bitmap data
            this._writeableBitmap = null;

            // Clear the image source on the UI thread to break references
            if (!this._image.Dispatcher.CheckAccess())
            {
                // If not on UI thread, use BeginInvoke to clear async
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
                // Already on UI thread, clear synchronously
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
