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
        /// Initializes a new instance of the <see cref="GifAnimationController"/> class from a file.
        /// </summary>
        /// <remarks>
        /// Loads the GIF asynchronously; all UI updates are marshaled to the dispatcher thread.
        /// </remarks>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="path">The file path to the GIF image.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        /// <param name="cacheFrames">Unused; kept for source compatibility.</param>
        /// <exception cref="ArgumentNullException">When image or path is null.</exception>
        public GifAnimationController(Image image, string path, Action? onLoaded = null, Action<Exception>? onError = null, bool cacheFrames = false)
            : this(image, path, null, onLoaded, onError)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationController"/> class from in-memory GIF data.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="sourceBytes">The GIF data.</param>
        /// <param name="onLoaded">Callback invoked when loading completes successfully.</param>
        /// <param name="onError">Callback invoked when loading fails.</param>
        /// <exception cref="ArgumentNullException">When image or sourceBytes is null.</exception>
        public GifAnimationController(Image image, byte[] sourceBytes, Action? onLoaded = null, Action<Exception>? onError = null)
            : this(image, null, sourceBytes ?? throw new ArgumentNullException(nameof(sourceBytes)), onLoaded, onError)
        {
        }

        private GifAnimationController(Image image, string? path, byte[]? bytes, Action? onLoaded, Action<Exception>? onError)
        {
            this._image = image ?? throw new ArgumentNullException(nameof(image));
            if (bytes == null && string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentNullException(nameof(path));
            }

            // Pause while hidden or detached, resume when shown again
            this._image.AttachedToVisualTree += this.OnImageAttachedToVisualTree;
            this._image.DetachedFromVisualTree += this.OnImageDetachedFromVisualTree;
            this._image.PropertyChanged += this.OnImagePropertyChanged;

            System.Threading.Tasks.Task.Run(() => this.Load(path, bytes, onLoaded, onError));
        }

        private void Load(string? path, byte[]? bytes, Action? onLoaded, Action<Exception>? onError)
        {
            try
            {
                var player = new GifPlayer { MinFrameDelayMs = GifPlayer.DefaultMinFrameDelayMs };
                if (!TryLoadSource(player, path, bytes, out Exception? error))
                {
                    Dispatcher.UIThread.Post(() => onError?.Invoke(error!));
                    return;
                }

                this.Player = player;

                // Decode frame 0 off the UI thread
                byte[]? pixels = this.GetFramePixels(
                    0, (int)this._image.Bounds.Width, (int)this._image.Bounds.Height, out int width, out int height);
                if (pixels == null)
                {
                    Dispatcher.UIThread.Post(() => onError?.Invoke(new InvalidOperationException("Failed to decode initial frame.")));
                    return;
                }

                WriteableBitmap bitmap = NewBitmap(width, height);
                Blit(bitmap, pixels);

                Dispatcher.UIThread.Post(() =>
                {
                    this._writeableBitmap = bitmap;
                    this._image.Source = bitmap;
                    this._image.InvalidateVisual();
                    this._animationTimer = new DispatcherTimer
                    {
                        Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs),
                    };
                    this._animationTimer.Tick += this.OnRenderTick;

                    // The context must exist, with the pending repeat behavior applied, before onLoaded plays
                    this.CreateContext();
                    onLoaded?.Invoke();
                });
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() => onError?.Invoke(ex));
            }
        }

        private static WriteableBitmap NewBitmap(int width, int height)
            => new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

        private static void Blit(WriteableBitmap bitmap, byte[] pixels)
        {
            using var buffer = bitmap.Lock();
            Marshal.Copy(pixels, 0, buffer.Address, pixels.Length);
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
                return;
            }

            // Pause during filter change to avoid racing the animation timer
            bool wasPlaying = this.IsPlaying;
            if (wasPlaying)
            {
                this.Pause();
            }

            this.CurrentScalingFilter = filter;

            if (this.Player != null && this._writeableBitmap != null)
            {
                try
                {
                    int displayWidth = (int)this._image.Bounds.Width;
                    int displayHeight = (int)this._image.Bounds.Height;
                    bool native = filter == ScalingFilter.None || displayWidth < 10 || displayHeight < 10;
                    int targetWidth = native ? this.Player.Width : displayWidth;
                    int targetHeight = native ? this.Player.Height : displayHeight;

                    if (this._writeableBitmap.PixelSize.Width != targetWidth || this._writeableBitmap.PixelSize.Height != targetHeight)
                    {
                        this._writeableBitmap = NewBitmap(targetWidth, targetHeight);
                        this._image.Source = this._writeableBitmap;
                    }

                    this.RenderFrame(this.Player.CurrentFrame);
                }
                catch
                {
                    // Suppress errors during filter change
                }
            }

            if (wasPlaying)
            {
                this.Play();
            }
        }

        /// <summary>
        /// Starts playback of the animation.
        /// </summary>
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

            this._animationTimer?.Start();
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

        private void RenderFrame(int frameIndex)
        {
            if (this._writeableBitmap == null)
            {
                return;
            }

            try
            {
                byte[]? pixels = this.GetFramePixels(
                    frameIndex, this._writeableBitmap.PixelSize.Width, this._writeableBitmap.PixelSize.Height, out _, out _);
                if (pixels != null)
                {
                    Blit(this._writeableBitmap, pixels);
                    this._image.InvalidateVisual();
                }
            }
            catch
            {
                // Suppress render errors to avoid interrupting the animation loop
            }
        }

        private void OnRenderTick(object? sender, EventArgs e)
        {
            if (this._writeableBitmap == null)
            {
                return;
            }

            this.RunTick(this.RenderFrame, fps => AnimationBehavior.SetFpsText(this._image, fps));
            if (this._animationTimer != null)
            {
                this._animationTimer.Interval = TimeSpan.FromMilliseconds(this.NextTickDelayMs());
            }
        }

        private void OnImageAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e) => this.ResumeIfHidden();

        private void OnImageDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e) => this.PauseIfPlaying();

        private void OnImagePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property.Name != nameof(this._image.IsVisible))
            {
                return;
            }

            if (this._image.IsVisible)
            {
                this.ResumeIfHidden();
            }
            else
            {
                this.PauseIfPlaying();
            }
        }

        private void PauseIfPlaying()
        {
            if (this.IsPlaying)
            {
                this._wasPlayingBeforeHidden = true;
                this.Pause();
            }
        }

        private void ResumeIfHidden()
        {
            if (this._wasPlayingBeforeHidden && !this.IsPlaying)
            {
                this._wasPlayingBeforeHidden = false;
                this.Play();
            }
        }

        /// <summary>
        /// Releases all resources held by the animation controller.
        /// </summary>
        public override void Dispose()
        {
            this._image.AttachedToVisualTree -= this.OnImageAttachedToVisualTree;
            this._image.DetachedFromVisualTree -= this.OnImageDetachedFromVisualTree;
            this._image.PropertyChanged -= this.OnImagePropertyChanged;

            this._animationTimer?.Stop();
            this._animationTimer = null;

            base.Dispose();
        }
    }
}
