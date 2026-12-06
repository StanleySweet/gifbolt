// <copyright file="WpfControllerBase.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Windows.Controls;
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
        private bool _wasPlayingBeforeHidden;
        private int _loadId;
        private bool _startedRaised;
        private TimeSpan? _repeatDuration;
        private System.Diagnostics.Stopwatch? _playClock;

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
            this.BeginLoad(onLoaded, onError);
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

        /// <summary>Gets the Image control being animated.</summary>
        protected Image Image { get; }

        /// <summary>Gets a value indicating whether the controller was disposed.</summary>
        protected bool IsDisposed { get; private set; }

        /// <summary>Creates the (unloaded) player for this rendering mode. Runs on a worker thread.</summary>
        /// <returns>A new player.</returns>
        protected abstract GifPlayer CreatePlayer();

        /// <summary>Optional work after the GIF is loaded, still on the worker thread.</summary>
        protected virtual void PrepareInBackground()
        {
        }

        /// <summary>Creates the visuals and assigns <see cref="Image"/>.Source. Runs on the UI thread.</summary>
        protected abstract void AttachOnUi();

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

            bool fresh = !this._startedRaised;
            base.Play();
            if (fresh)
            {
                this._startedRaised = true;
                this._playClock = System.Diagnostics.Stopwatch.StartNew();
                this.Started?.Invoke();
            }

            this.RenderFrame(this.Player.CurrentFrame);
            this.FrameChanged?.Invoke(this.Player.CurrentFrame);
            this._renderTimer?.Start();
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
            this._startedRaised = false;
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
            // Flag first so queued callbacks and ticks do nothing.
            this.IsDisposed = true;
            this._loadId = int.MinValue;
            this.Image.IsVisibleChanged -= this.OnImageVisibilityChanged;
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

        private void BeginLoad(Action? onLoaded, Action<Exception>? onError)
        {
            int id = unchecked(++this._loadId);

            bool Stale() => this.IsDisposed || this._loadId != id;
            void Post(Action action) => this.Image.Dispatcher.BeginInvoke(action);

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (Stale())
                    {
                        return;
                    }

                    GifPlayer player = this.CreatePlayer();
                    if (!TryLoadSource(player, this._sourcePath, this._sourceBytes, out Exception? error))
                    {
                        if (!Stale())
                        {
                            Post(() => onError?.Invoke(error!));
                        }

                        return;
                    }

                    if (Stale())
                    {
                        player.Dispose();
                        return;
                    }

                    this.Player = player;
                    this.PrepareInBackground();

                    Post(() =>
                    {
                        if (Stale())
                        {
                            return;
                        }

                        try
                        {
                            this.AttachOnUi();
                            this._renderTimer = new DispatcherTimer(DispatcherPriority.Render)
                            {
                                Interval = TimeSpan.FromMilliseconds(GifPlayer.MinRenderIntervalMs),
                            };
                            this._renderTimer.Tick += this.OnTimerTick;

                            // The context must exist, with the pending repeat behavior applied, before onLoaded plays.
                            this.CreateContext();
                            onLoaded?.Invoke();
                        }
                        catch (Exception ex)
                        {
                            if (!Stale())
                            {
                                onError?.Invoke(ex);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    if (!Stale())
                    {
                        Post(() => onError?.Invoke(ex));
                    }
                }
            });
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

        private void OnImageVisibilityChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
        {
            if (this.IsDisposed || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            if (!this.Image.IsVisible && this.IsPlaying)
            {
                this._wasPlayingBeforeHidden = true;
                this.Pause();
            }
            else if (this.Image.IsVisible && this._wasPlayingBeforeHidden)
            {
                this._wasPlayingBeforeHidden = false;
                this.Play();
            }
        }
    }
}
