// <copyright file="GifAnimationController.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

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
        private WriteableBitmap? _pendingBitmap;
        private Window? _window;
        private bool _attached = true; // an image that was never attached plays, as before
        private bool _inViewport = true;
        private bool _downscale = true;
        private int _resizePending;
        private volatile DisplayBox _display = DisplayBox.Unknown;

        // A resize settles for this long before the bitmap is rebuilt for it.
        private const int ResizeDebounceMs = 150;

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

            // Pause while hidden, detached, scrolled out of view or in a minimized window; resume when seen again.
            // All event driven: EffectiveViewportChanged fires after layout when a scroll viewer moves the image.
            this._image.AttachedToVisualTree += this.OnImageAttachedToVisualTree;
            this._image.DetachedFromVisualTree += this.OnImageDetachedFromVisualTree;
            this._image.PropertyChanged += this.OnImagePropertyChanged;
            this._image.EffectiveViewportChanged += this.OnEffectiveViewportChanged;
            this.TrackWindow();

            this.CaptureDisplay();
            this.BeginLoad(path, bytes, onLoaded, onError);
        }

        /// <inheritdoc/>
        protected override GifPlayer CreatePlayer() => new GifPlayer();

        /// <inheritdoc/>
        protected override void PrepareInBackground()
        {
            // Decode frame 0 off the UI thread.
            var (displayWidth, displayHeight) = this.DesiredBitmapSize();
            byte[]? pixels = this.GetFramePixels(0, displayWidth, displayHeight, out int width, out int height);
            if (pixels == null)
            {
                throw new InvalidOperationException("Failed to decode initial frame.");
            }

            this._pendingBitmap = this.NewBitmap(width, height);
            Blit(this._pendingBitmap, pixels);
        }

        /// <inheritdoc/>
        protected override void AttachOnUi()
        {
            this._writeableBitmap = this._pendingBitmap;
            this._pendingBitmap = null;
            this._image.Source = this._writeableBitmap;
            this._image.InvalidateVisual();
            this._animationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs),
            };
            this._animationTimer.Tick += this.OnRenderTick;

            // The layout may have changed while loading.
            this.ApplyBitmapSize(false);
        }

        /// <inheritdoc/>
        protected override void PostToUi(Action action) => Dispatcher.UIThread.Post(action);

        // The bitmap keeps the layout size of the full GIF (its dpi shrinks with it), so shrinking never
        // changes how big an image without a fixed size is laid out.
        private WriteableBitmap NewBitmap(int width, int height)
        {
            int nativeWidth = this.Player?.Width ?? width;
            int nativeHeight = this.Player?.Height ?? height;
            return new WriteableBitmap(
                new PixelSize(width, height), new Vector(96.0 * width / nativeWidth, 96.0 * height / nativeHeight), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }

        /// <summary>Reads the image's layout. UI thread only; the worker decodes with the last reading.</summary>
        private void CaptureDisplay()
        {
            var image = this._image;
            double scale = TopLevel.GetTopLevel(image)?.RenderScaling ?? 1.0;
            DisplayStretch stretch = image.Stretch switch
            {
                Stretch.Fill => DisplayStretch.Fill,
                Stretch.Uniform => DisplayStretch.Uniform,
                Stretch.UniformToFill => DisplayStretch.UniformToFill,
                _ => DisplayStretch.None,
            };
            if (image.StretchDirection == StretchDirection.UpOnly)
            {
                stretch = DisplayStretch.None;
            }

            double width = image.Bounds.Width;
            double height = image.Bounds.Height;
            this._display = new DisplayBox(stretch, width, height, width * scale, height * scale);
        }

        private (int Width, int Height) DesiredBitmapSize()
            => this._display.DecodeSize(this.Player?.Width ?? 0, this.Player?.Height ?? 0, this.CurrentScalingFilter, this._downscale);

        /// <summary>
        /// Turns shrinking to the displayed size on or off (on by default). Off keeps the bitmap at the GIF's size
        /// unless a scaling filter is set.
        /// </summary>
        /// <param name="enabled">Whether frames are decoded at the displayed size when that is smaller than the GIF.</param>
        public void SetDownscaleToDisplay(bool enabled)
        {
            if (this._downscale != enabled)
            {
                this._downscale = enabled;
                this.ApplyBitmapSize(true);
            }
        }

        /// <summary>
        /// Rebuilds the bitmap when the size it should have differs from the current one: always when
        /// <paramref name="force"/>, otherwise only for a change of more than a quarter.
        /// </summary>
        /// <param name="force">Whether any difference counts.</param>
        internal void ApplyBitmapSize(bool force)
        {
            if (this.IsDisposed || this.Player == null || this._writeableBitmap == null)
            {
                return;
            }

            this.CaptureDisplay();
            var (width, height) = this.DesiredBitmapSize();
            PixelSize current = this._writeableBitmap.PixelSize;
            if (width < 1 || height < 1 || (width == current.Width && height == current.Height)
                || (!force && !DisplayFit.IsMeaningfulChange(current.Width, current.Height, width, height)))
            {
                return;
            }

            // Frames decoded for the old size are never shown.
            this.InvalidateDecodeAhead();
            this._writeableBitmap = this.NewBitmap(width, height);
            this._image.Source = this._writeableBitmap;
            this.RenderFrame(this.Player.CurrentFrame);
        }

        /// <summary>Gets the pixel size of the bitmap being shown (for specs).</summary>
        internal PixelSize BitmapPixelSize => this._writeableBitmap?.PixelSize ?? default;

        // Many size events during a resize start one wait; the bitmap is then fitted to the size reached.
        private void OnImageBoundsChanged()
        {
            if (this.IsDisposed || Interlocked.Exchange(ref this._resizePending, 1) == 1)
            {
                return;
            }

            Task.Delay(ResizeDebounceMs).ContinueWith(
                _ => this.PostToUi(() =>
                {
                    this._resizePending = 0;
                    this.ApplyBitmapSize(false);
                }),
                TaskScheduler.Default);
        }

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
                    this.CaptureDisplay();
                    var (targetWidth, targetHeight) = this.DesiredBitmapSize();

                    if (this._writeableBitmap.PixelSize.Width != targetWidth || this._writeableBitmap.PixelSize.Height != targetHeight)
                    {
                        this.InvalidateDecodeAhead();
                        this._writeableBitmap = this.NewBitmap(targetWidth, targetHeight);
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
            if (!this.IsOnScreen())
            {
                // Played by the user (or AutoStart) while out of view: wait for the image to come into view.
                this.SetVisible(false);
                return;
            }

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

        private bool IsOnScreen()
            => this._attached && this._image.IsVisible && this._inViewport && this._window?.WindowState != WindowState.Minimized;

        private void UpdateVisibility() => this.SetVisible(this.IsOnScreen());

        private void OnImageAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            this._attached = true;
            this.TrackWindow();
            this.UpdateVisibility();
        }

        private void OnImageDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            this._attached = false;
            this.TrackWindow();
            this.UpdateVisibility();
        }

        private void OnImagePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Visual.IsVisibleProperty)
            {
                this.UpdateVisibility();
            }
            else if (e.Property == Visual.BoundsProperty)
            {
                this.OnImageBoundsChanged();
            }
        }

        // The viewport is the visible part of the screen in the image's own coordinates, clipped by every
        // scroll viewer above it. Fully clipped means it does not touch the image's rectangle.
        private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
        {
            var size = this._image.Bounds.Size;
            var viewport = e.EffectiveViewport;
            this._inViewport = size.Width <= 0 || size.Height <= 0
                || (viewport.Right > 0 && viewport.Bottom > 0 && viewport.X < size.Width && viewport.Y < size.Height);
            this.UpdateVisibility();
        }

        // A minimized window raises no viewport event, so follow its WindowState.
        private void TrackWindow()
        {
            var window = this._attached ? TopLevel.GetTopLevel(this._image) as Window : null;
            if (ReferenceEquals(window, this._window))
            {
                return;
            }

            if (this._window != null)
            {
                this._window.PropertyChanged -= this.OnWindowPropertyChanged;
            }

            this._window = window;
            if (window != null)
            {
                window.PropertyChanged += this.OnWindowPropertyChanged;
            }
        }

        private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Window.WindowStateProperty)
            {
                this.UpdateVisibility();
            }
        }

        /// <summary>
        /// Releases all resources held by the animation controller.
        /// </summary>
        public override void Dispose()
        {
            this.MarkDisposed();
            this._image.AttachedToVisualTree -= this.OnImageAttachedToVisualTree;
            this._image.DetachedFromVisualTree -= this.OnImageDetachedFromVisualTree;
            this._image.PropertyChanged -= this.OnImagePropertyChanged;
            this._image.EffectiveViewportChanged -= this.OnEffectiveViewportChanged;
            if (this._window != null)
            {
                this._window.PropertyChanged -= this.OnWindowPropertyChanged;
                this._window = null;
            }

            this._animationTimer?.Stop();
            this._animationTimer = null;

            base.Dispose();
        }
    }
}
