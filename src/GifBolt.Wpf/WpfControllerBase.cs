// <copyright file="WpfControllerBase.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using XamlAnimatedGif;

namespace GifBolt.Wpf
{
    /// <summary>
    /// Everything the WPF controllers share: asynchronous loading, the render timer, pausing while
    /// the image is hidden and disposal. Derived classes only create the player and draw frames.
    /// </summary>
    internal abstract class WpfControllerBase : GifAnimationControllerBase
    {
        private readonly string? _sourcePath;
        private readonly byte[]? _sourceBytes;
        private DispatcherTimer? _renderTimer;
        private TimeSpan? _repeatDuration;
        private System.Diagnostics.Stopwatch? _playClock;
        private DispatcherTimer? _visibilityTimer;

        // How often the on-screen check runs; scrolling out of view is noticed within this delay.
        private const int VisibilityCheckMs = 250;

        /// <summary>
        /// Initializes a new instance of the <see cref="WpfControllerBase"/> class and starts loading.
        /// </summary>
        /// <param name="image">The Image control to animate.</param>
        /// <param name="path">The GIF file path, or null when <paramref name="bytes"/> is used.</param>
        /// <param name="bytes">The GIF data, or null when <paramref name="path"/> is used.</param>
        /// <param name="onLoaded">Called on the UI thread when loading succeeds.</param>
        /// <param name="onError">Called on the UI thread when loading fails.</param>
        protected WpfControllerBase(Image image, string? path, byte[]? bytes, Action? onLoaded, Action<Exception>? onError)
        {
            this.Image = image;
            this._sourcePath = path;
            this._sourceBytes = bytes;
            image.IsVisibleChanged += this.OnImageVisibilityChanged;
            image.Loaded += this.OnImageLoaded;
            image.Unloaded += this.OnImageUnloaded;
            this.CaptureDisplay();
            this.BeginLoad(path, bytes, onLoaded, onError);
        }

        /// <summary>Raised after a frame was drawn, with its index.</summary>
        internal event Action<int>? FrameChanged;

        /// <summary>Raised when playback starts from the beginning.</summary>
        internal event Action? Started;

        /// <summary>Raised when the animation completed.</summary>
        internal event Action? Completed;

        /// <summary>Raised when drawing a frame failed.</summary>
        internal event Action<Exception>? RenderFailed;

        /// <summary>
        /// Limits playback to a time span (WPF <c>RepeatBehavior</c> with a duration); null removes the limit.
        /// </summary>
        /// <param name="duration">How long to keep looping.</param>
        internal void SetRepeatDuration(TimeSpan? duration) => this._repeatDuration = duration;

        /// <summary>Reads how the image is laid out, for the worker thread that decodes the first frame. UI thread only.</summary>
        protected virtual void CaptureDisplay()
        {
        }

        /// <summary>Turns decoding at the displayed size on or off; only the bitmap controller has anything to shrink.</summary>
        /// <param name="enabled">Whether frames shrink to the displayed size.</param>
        internal virtual void SetDownscaleToDisplay(bool enabled)
        {
        }

        /// <summary>Gets the Image control being animated.</summary>
        protected Image Image { get; }

        /// <inheritdoc/>
        protected sealed override void PostToUi(Action action) => this.Image.Dispatcher.BeginInvoke(action);

        // Created on first play, which only happens after loading.
        private DispatcherTimer RenderTimer => this._renderTimer ??= this.CreateRenderTimer();

        private DispatcherTimer CreateRenderTimer()
        {
            var timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs),
            };
            timer.Tick += this.OnTimerTick;
            return timer;
        }

        /// <summary>Draws a frame. Runs on the UI thread.</summary>
        /// <param name="frameIndex">The frame to draw.</param>
        protected abstract void RenderFrame(int frameIndex);

        /// <summary>Releases the derived class's visuals on dispose.</summary>
        protected virtual void ReleaseVisuals()
        {
        }

        /// <inheritdoc/>
        public override void Play()
        {
            if (this.IsDisposed || this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            base.Play();
            this.RenderFrame(this.Player.CurrentFrame);
            this.FrameChanged?.Invoke(this.Player.CurrentFrame);
            this.RenderTimer.Start();
            this.StartVisibilityTimer();
        }

        /// <inheritdoc/>
        protected override void OnAnimationStarted()
        {
            this._playClock = System.Diagnostics.Stopwatch.StartNew();
            this.Started?.Invoke();
        }

        /// <inheritdoc/>
        public override void Pause()
        {
            if (this.IsDisposed)
            {
                return;
            }

            base.Pause();
            this._renderTimer?.Stop();
        }

        /// <inheritdoc/>
        public override void Stop()
        {
            base.Stop();
            this._renderTimer?.Stop();
        }

        /// <inheritdoc/>
        public override void Rewind()
        {
            base.Rewind();
            if (!this.IsPlaying && this.Player != null)
            {
                this.RenderFrame(0);
                this.FrameChanged?.Invoke(0);
            }
        }

        /// <inheritdoc/>
        public override void GoToFrame(int frameIndex)
        {
            base.GoToFrame(frameIndex);
            if (this.Player != null && !this.IsDisposed)
            {
                this.RenderFrame(this.Player.CurrentFrame);
                this.FrameChanged?.Invoke(this.Player.CurrentFrame);
            }
        }

        /// <inheritdoc/>
        protected override void OnAnimationCompleted() => this.Completed?.Invoke();

        /// <inheritdoc/>
        protected override void OnRenderError(Exception exception) => this.RenderFailed?.Invoke(exception);

        /// <inheritdoc/>
        public override void Dispose()
        {
            // State first so queued callbacks and ticks do nothing.
            this.MarkDisposed();
            this.Image.IsVisibleChanged -= this.OnImageVisibilityChanged;
            this.Image.Loaded -= this.OnImageLoaded;
            this.Image.Unloaded -= this.OnImageUnloaded;
            this._visibilityTimer?.Stop();
            this._visibilityTimer = null;
            this._renderTimer?.Stop();
            this._renderTimer = null;
            this.Player?.Stop();
            base.Dispose();
            this.ReleaseVisuals();

            if (this.Image.Dispatcher.CheckAccess())
            {
                this.ClearSource();
            }
            else
            {
                this.Image.Dispatcher.BeginInvoke(new Action(this.ClearSource));
            }

            GC.SuppressFinalize(this);
        }

        private void ClearSource()
        {
            try
            {
                this.Image.Source = null;
            }
            catch
            {
                // The image may already be torn down.
            }
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            if (this.IsDisposed)
            {
                return;
            }

            if (this._repeatDuration.HasValue && this._playClock != null
                && this._playClock.Elapsed >= this._repeatDuration.Value)
            {
                this.Stop();
                this.MarkComplete();
                return;
            }

            this.RunTick(
                frame =>
                {
                    this.RenderFrame(frame);
                    this.FrameChanged?.Invoke(frame);
                },
                fps => AnimationBehavior.SetFpsText(this.Image, fps));
            if (this._renderTimer != null)
            {
                this._renderTimer.Interval = TimeSpan.FromMilliseconds(this.NextTickDelayMs());
            }
        }

        private void StartVisibilityTimer()
        {
            if (this._visibilityTimer == null)
            {
                this._visibilityTimer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(VisibilityCheckMs),
                };
                this._visibilityTimer.Tick += this.OnVisibilityTick;
            }

            this._visibilityTimer.Start();
        }

        // Runs only while playing or suspended; a user pause or stop ends it, Play restarts it.
        private void OnVisibilityTick(object? sender, EventArgs e)
        {
            if (this.IsDisposed || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            if (this.State != ControllerState.Playing && this.State != ControllerState.Suspended)
            {
                this._visibilityTimer?.Stop();
                return;
            }

            this.SetVisible(this.IsOnScreen());
        }

        private void OnImageLoaded(object sender, RoutedEventArgs e)
        {
            if (!this.IsDisposed && this.AnimationContext != System.IntPtr.Zero)
            {
                this.SetVisible(this.IsOnScreen());
            }
        }

        private void OnImageUnloaded(object sender, RoutedEventArgs e)
        {
            if (!this.IsDisposed && this.AnimationContext != System.IntPtr.Zero)
            {
                this.SetVisible(false);
            }
        }

        /// <summary>
        /// Whether the image can be seen: loaded, visible, its window not minimized and its bounds
        /// overlapping every scroll viewer above it. Costs one transform per scroll viewer.
        /// </summary>
        private bool IsOnScreen()
        {
            var image = this.Image;
            // The root visual of a VisualBrush has no parent and IsVisible stays false: WPF cannot say whether the brush is seen, so keep playing.
            bool brushRoot = VisualTreeHelper.GetParent(image) == null;
            if (!image.IsLoaded || (!image.IsVisible && !brushRoot))
            {
                return false;
            }

            if (Window.GetWindow(image)?.WindowState == WindowState.Minimized)
            {
                return false;
            }

            var size = image.RenderSize;
            if (size.Width <= 0 || size.Height <= 0)
            {
                return true;
            }

            for (var parent = VisualTreeHelper.GetParent(image); parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is ScrollViewer viewer)
                {
                    try
                    {
                        var bounds = image.TransformToAncestor(viewer).TransformBounds(new Rect(size));
                        if (!bounds.IntersectsWith(new Rect(viewer.RenderSize)))
                        {
                            return false;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // Not connected right now; the Loaded and Unloaded events cover that.
                        return true;
                    }
                }
            }

            return true;
        }

        private void OnImageVisibilityChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
        {
            if (this.IsDisposed || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            this.SetVisible(this.IsOnScreen());
        }
    }
}
