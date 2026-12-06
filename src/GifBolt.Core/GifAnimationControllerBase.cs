// <copyright file="GifAnimationControllerBase.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Diagnostics;

namespace GifBolt
{
    /// <summary>
    /// Base class for platform-specific GIF animation controllers.
    /// Provides minimal UI-framework-independent animation logic.
    /// Frame advancement and repeat count management has been moved to C++ for better performance.
    /// </summary>
    public abstract class GifAnimationControllerBase : IDisposable
    {
        /// <summary>
        /// Gets the GIF player instance.
        /// </summary>
        protected GifPlayer? Player
        {
            get; set;
        }

        /// <summary>
        /// Gets or sets the native animation context handle.
        /// Encapsulates frame advancement, repeat count, and playback state management.
        /// </summary>
        protected System.IntPtr AnimationContext { get; set; } = System.IntPtr.Zero;

        /// <summary>
        /// Gets or sets the scaling filter used when frames are resized.
        /// </summary>
        protected ScalingFilter CurrentScalingFilter { get; set; } = ScalingFilter.None;

        /// <summary>
        /// The one place a controller's playback lifecycle is recorded. Every change goes through
        /// <see cref="Transition"/>.
        /// </summary>
        protected enum ControllerState
        {
            /// <summary>Created; the GIF is still loading, there is no animation context yet.</summary>
            Loading,

            /// <summary>Loaded and at the first frame, not playing (also after a stop).</summary>
            Ready,

            /// <summary>Playing.</summary>
            Playing,

            /// <summary>Paused by the caller.</summary>
            Paused,

            /// <summary>Was playing and got paused because the image is hidden; showing it resumes playback.</summary>
            Suspended,

            /// <summary>Ran through all its repetitions.</summary>
            Completed,

            /// <summary>Released; nothing leaves this state.</summary>
            Disposed,
        }

        /// <summary>
        /// Gets the current playback state.
        /// </summary>
        protected ControllerState State { get; private set; } = ControllerState.Loading;

        /// <summary>
        /// Gets a value indicating whether the animation ran through all its repetitions.
        /// </summary>
        public bool IsComplete => this.State == ControllerState.Completed;

        /// <summary>
        /// Gets a value indicating whether the animation is playing.
        /// </summary>
        public bool IsPlaying => this.State == ControllerState.Playing;

        /// <summary>
        /// Gets a value indicating whether the controller was disposed. Loads that finish after this
        /// are stale and must be dropped.
        /// </summary>
        protected bool IsDisposed => this.State == ControllerState.Disposed;

        /// <summary>
        /// Called once when the animation finishes all its repetitions.
        /// </summary>
        protected virtual void OnAnimationCompleted()
        {
        }

        /// <summary>
        /// Called when drawing a frame failed; the animation keeps running.
        /// </summary>
        /// <param name="exception">The render error.</param>
        protected virtual void OnRenderError(Exception exception)
        {
        }

        /// <summary>
        /// Marks the animation complete and raises <see cref="OnAnimationCompleted"/>.
        /// </summary>
        protected void MarkComplete()
        {
            if (this.Transition(ControllerState.Completed))
            {
                this.OnAnimationCompleted();
            }
        }

        /// <summary>
        /// Moves to <paramref name="next"/>. A disposed controller stays disposed and a loading one can
        /// only become ready or disposed.
        /// </summary>
        /// <param name="next">The state to enter.</param>
        /// <returns>false when the move was refused.</returns>
        private bool Transition(ControllerState next)
        {
            if (this.State == ControllerState.Disposed
                || (this.State == ControllerState.Loading && next != ControllerState.Ready && next != ControllerState.Disposed))
            {
                return false;
            }

            this.State = next;
            return true;
        }

        /// <summary>
        /// Marks the controller disposed before anything is torn down, so queued callbacks and ticks do nothing.
        /// </summary>
        protected void MarkDisposed() => this.Transition(ControllerState.Disposed);

        /// <summary>
        /// Called when playback starts from the beginning: the first play, and the first one after a
        /// stop or after the animation completed. Not called when resuming from a pause.
        /// </summary>
        protected virtual void OnAnimationStarted()
        {
        }

        /// <summary>Creates the (unloaded) player. Runs on a worker thread.</summary>
        /// <returns>A new player.</returns>
        protected abstract GifPlayer CreatePlayer();

        /// <summary>Optional work after the GIF is loaded, still on the worker thread. May throw to fail the load.</summary>
        protected virtual void PrepareInBackground()
        {
        }

        /// <summary>Creates the visuals and the render timer. Runs on the UI thread.</summary>
        protected abstract void AttachOnUi();

        /// <summary>Runs an action on the UI thread.</summary>
        /// <param name="action">The action.</param>
        protected abstract void PostToUi(Action action);

        /// <summary>
        /// Loads the GIF on a worker thread and finishes on the UI thread. A controller disposed in the
        /// meantime drops the result, so a stale load never touches the UI or leaks its player.
        /// </summary>
        /// <param name="path">The file path, used when <paramref name="bytes"/> is null.</param>
        /// <param name="bytes">The GIF data.</param>
        /// <param name="onLoaded">Called on the UI thread when loading succeeded, after the context exists.</param>
        /// <param name="onError">Called on the UI thread when loading failed.</param>
        protected void BeginLoad(string? path, byte[]? bytes, Action? onLoaded, Action<Exception>? onError)
        {
            void Fail(Exception ex)
            {
                if (!this.IsDisposed)
                {
                    this.PostToUi(() => onError?.Invoke(ex));
                }
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (this.IsDisposed)
                    {
                        return;
                    }

                    GifPlayer player = this.CreatePlayer();
                    if (!TryLoadSource(player, path, bytes, out Exception? error))
                    {
                        Fail(error!);
                        return;
                    }

                    if (this.IsDisposed)
                    {
                        player.Dispose();
                        return;
                    }

                    this.Player = player;
                    this.PrepareInBackground();

                    this.PostToUi(() =>
                    {
                        if (this.IsDisposed)
                        {
                            return;
                        }

                        try
                        {
                            this.AttachOnUi();

                            // The context must exist, with the pending repeat behavior applied, before onLoaded plays.
                            this.CreateContext();
                            onLoaded?.Invoke();
                        }
                        catch (Exception ex)
                        {
                            if (!this.IsDisposed)
                            {
                                onError?.Invoke(ex);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    Fail(ex);
                }
            });
        }

        /// <summary>
        /// Decodes the next frame on a background thread while the current one is shown. Call once the
        /// player is loaded; <see cref="TryGetFrameBuffer"/> then takes frames from it and refills it
        /// while playing, and pausing, seeking, looping and disposing discard what was decoded ahead.
        /// </summary>
        protected void EnableDecodeAhead()
        {
            if (this.Player != null && this._decodeAhead == null)
            {
                this._decodeAhead = new FrameDecodeAhead(this.Player);
            }
        }

        /// <summary>
        /// Keeps every decoded frame in memory instead of the adaptive cache size.
        /// </summary>
        public void CacheAllFrames()
        {
            if (this.Player != null && this.Player.FrameCount > 0)
            {
                this.Player.MaxCachedFramesCount = (uint)this.Player.FrameCount;
            }
        }

        /// <summary>
        /// Pauses a playing animation while its image is hidden and resumes it when the image is shown again.
        /// </summary>
        /// <param name="visible">Whether the image is visible now.</param>
        protected void SetVisible(bool visible)
        {
            if (!visible && this.State == ControllerState.Playing)
            {
                this.Pause();
                this.Transition(ControllerState.Suspended);
            }
            else if (visible && this.State == ControllerState.Suspended)
            {
                this.Play();
            }
        }

        private FrameDecodeAhead? _decodeAhead;
        private readonly Stopwatch _frameClock = new Stopwatch();
        private readonly Stopwatch _fpsClock = new Stopwatch();
        private int _fpsFrames;
        private string? _pendingRepeatBehavior = "Forever";

        /// <summary>
        /// Result of <see cref="AdvanceTick"/>.
        /// </summary>
        protected enum TickResult
        {
            /// <summary>The current frame is still on screen; nothing to render.</summary>
            Wait,

            /// <summary>A new frame is due; render it, then call <see cref="FrameShown"/>.</summary>
            Frame,

            /// <summary>The animation ended or failed and playback has been stopped.</summary>
            Finished,
        }

        /// <summary>
        /// Creates the native animation context for the loaded <see cref="Player"/> and applies the
        /// pending repeat behavior (default "Forever").
        /// </summary>
        /// <returns>true when a context exists.</returns>
        protected bool CreateContext()
        {
            if (this.AnimationContext != System.IntPtr.Zero)
            {
                GifPlayer.DestroyAnimationContext(this.AnimationContext);
                this.AnimationContext = System.IntPtr.Zero;
            }

            this.AnimationContext = GifPlayer.CreateAnimationContext(this.Player, null);
            if (this.AnimationContext == System.IntPtr.Zero)
            {
                return false;
            }

            if (this.State == ControllerState.Loading)
            {
                this.Transition(ControllerState.Ready);
            }

            string? pending = this._pendingRepeatBehavior;
            this._pendingRepeatBehavior = null;
            if (!string.IsNullOrWhiteSpace(pending))
            {
                this.SetRepeatBehavior(pending!);
            }

            return true;
        }

        /// <summary>
        /// Loads a GIF from a file or from memory into <paramref name="player"/>.
        /// On failure the player is disposed.
        /// </summary>
        /// <param name="player">A new, unloaded player.</param>
        /// <param name="path">The file path, used when <paramref name="bytes"/> is null.</param>
        /// <param name="bytes">The GIF data.</param>
        /// <param name="error">The failure description when this returns false.</param>
        /// <returns>true when the GIF loaded.</returns>
        protected static bool TryLoadSource(GifPlayer player, string? path, byte[]? bytes, out Exception? error)
        {
            bool loaded = bytes != null ? player.Load(bytes) : path != null && player.Load(path);
            if (loaded)
            {
                error = null;
                return true;
            }

            player.Dispose();
            error = new InvalidOperationException(bytes != null
                ? "Failed to load GIF from in-memory bytes."
                : $"Failed to load GIF from path: {path}. File may not exist or be corrupt.");
            return false;
        }

        /// <summary>
        /// Decodes a frame as premultiplied BGRA32: at native size when no scaling filter is set,
        /// otherwise scaled to the display size with the current filter.
        /// </summary>
        /// <param name="frameIndex">The frame to decode.</param>
        /// <param name="displayWidth">The target width; below 10 the native size is used.</param>
        /// <param name="displayHeight">The target height; below 10 the native size is used.</param>
        /// <param name="width">The width of the returned pixels.</param>
        /// <param name="height">The height of the returned pixels.</param>
        /// <param name="buffer">The native pixel buffer; the caller disposes it.</param>
        /// <returns>True when a non-empty buffer was produced.</returns>
        protected bool TryGetFrameBuffer(int frameIndex, int displayWidth, int displayHeight, out int width, out int height, out PixelBuffer buffer)
        {
            bool ok = this.TryGetFrameRegion(frameIndex, displayWidth, displayHeight, -1, false, out FrameRegion region, out buffer);
            width = region.Width;
            height = region.Height;
            return ok;
        }

        /// <summary>
        /// Like <see cref="TryGetFrameBuffer"/>; with <paramref name="useRegions"/> and no scaling filter, a frame that
        /// follows <paramref name="basis"/> comes back as only the part that changed, to be written at its position.
        /// </summary>
        /// <param name="frameIndex">The frame to decode.</param>
        /// <param name="displayWidth">The target width; below 10 the native size is used.</param>
        /// <param name="displayHeight">The target height; below 10 the native size is used.</param>
        /// <param name="basis">The frame the caller's bitmap shows now, -1 when unknown.</param>
        /// <param name="useRegions">Whether the caller writes partial frames; false always gives a whole frame.</param>
        /// <param name="region">The part of the frame the pixels cover (rows are tightly packed).</param>
        /// <param name="buffer">The native pixel buffer; the caller disposes it.</param>
        /// <returns>True when a non-empty buffer was produced.</returns>
        protected bool TryGetFrameRegion(int frameIndex, int displayWidth, int displayHeight, int basis, bool useRegions, out FrameRegion region, out PixelBuffer buffer)
        {
            region = default;
            buffer = default;
            GifPlayer? player = this.Player;
            if (player == null)
            {
                return false;
            }

            ScalingFilter filter = this.ResolveFilter(player, displayWidth, displayHeight);
            int wantedBasis = useRegions ? basis : -1;
            FrameDecodeAhead? ahead = this._decodeAhead;
            if ((ahead == null || !ahead.TryTake(frameIndex, displayWidth, displayHeight, filter, wantedBasis, out region, out buffer))
                && !player.TryGetFrameRegion(frameIndex, displayWidth, displayHeight, filter, wantedBasis, out region, out buffer))
            {
                return false;
            }

            // While playing, the frame after this one is decoded in the background.
            if (ahead != null && this.State == ControllerState.Playing && frameIndex + 1 < player.FrameCount)
            {
                ahead.Request(frameIndex + 1, displayWidth, displayHeight, filter, useRegions ? frameIndex : -1);
            }

            return true;
        }

        /// <summary>
        /// The filter a decode at the given size uses: the explicit one, or, without one, the exact area
        /// average when the size is smaller than the GIF (and native otherwise).
        /// </summary>
        private ScalingFilter ResolveFilter(GifPlayer player, int displayWidth, int displayHeight)
        {
            ScalingFilter filter = this.CurrentScalingFilter;
            if (filter != ScalingFilter.None)
            {
                return filter;
            }

            bool smaller = displayWidth >= 1 && displayHeight >= 1 && (displayWidth < player.Width || displayHeight < player.Height);
            return smaller ? ScalingFilter.Area : ScalingFilter.None;
        }

        /// <summary>
        /// Throws away the frame decoded ahead, for a change of the decode size. A frame decoded for the
        /// old size is never shown: it is dropped here, or discarded when its decode finishes.
        /// </summary>
        protected void InvalidateDecodeAhead() => this._decodeAhead?.Invalidate();

        /// <summary>Like <see cref="TryGetFrameBuffer"/> but copies the pixels to a managed array.</summary>
        /// <param name="frameIndex">The frame to decode.</param>
        /// <param name="displayWidth">The target width.</param>
        /// <param name="displayHeight">The target height.</param>
        /// <param name="width">The width of the returned pixels.</param>
        /// <param name="height">The height of the returned pixels.</param>
        /// <returns>The pixels, or null when decoding failed.</returns>
        protected byte[]? GetFramePixels(int frameIndex, int displayWidth, int displayHeight, out int width, out int height)
        {
            if (!this.TryGetFrameBuffer(frameIndex, displayWidth, displayHeight, out width, out height, out PixelBuffer buffer))
            {
                buffer.Dispose();
                return null;
            }

            try
            {
                return buffer.ToArray();
            }
            finally
            {
                buffer.Dispose();
            }
        }

        /// <summary>
        /// Sets the minimum frame delay in milliseconds.
        /// </summary>
        /// <param name="minDelayMs">The minimum frame delay; ignored when not positive.</param>
        public void SetMinFrameDelayMs(int minDelayMs)
        {
            if (this.Player != null && minDelayMs > 0)
            {
                this.Player.MinFrameDelayMs = minDelayMs;
            }
        }

        /// <summary>
        /// Decides whether a new frame is due and, if so, advances the native animation context.
        /// Handles frame delay, repeat count, completion and canvas reset on loop.
        /// </summary>
        /// <param name="frame">The frame to render when <see cref="TickResult.Frame"/> is returned.</param>
        /// <param name="effectiveDelayMs">The delay applied to that frame.</param>
        /// <returns>What the caller must do next.</returns>
        protected TickResult AdvanceTick(out int frame, out int effectiveDelayMs)
        {
            frame = 0;
            effectiveDelayMs = 0;
            GifPlayer? player = this.Player;
            if (player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return TickResult.Wait;
            }

            int rawDelayMs = player.GetFrameDelayMs(player.CurrentFrame);
            if (rawDelayMs <= 0)
            {
                rawDelayMs = GifPlayer.DefaultMinFrameDelayMs;
            }

            if (this._frameClock.ElapsedMilliseconds < rawDelayMs)
            {
                return TickResult.Wait;
            }

            if (!GifPlayer.AdvanceAnimation(this.AnimationContext, rawDelayMs, player.MinFrameDelayMs, out var result)
                || (result.IsComplete != 0 && result.UpdatedRepeatCount <= 0))
            {
                this.Stop();
                this.MarkComplete();
                return TickResult.Finished;
            }

            if (result.NextFrame == 0 && player.CurrentFrame > 0)
            {
                this._decodeAhead?.Invalidate();
            }

            player.CurrentFrame = result.NextFrame;
            frame = result.NextFrame;
            effectiveDelayMs = result.EffectiveDelayMs;
            return TickResult.Frame;
        }

        /// <summary>
        /// One timer tick: advances when a frame is due, renders it and reports FPS about once per second.
        /// Render errors are swallowed so the animation loop keeps running.
        /// </summary>
        /// <param name="renderFrame">Draws the given frame.</param>
        /// <param name="reportFps">Receives the FPS diagnostics line.</param>
        protected void RunTick(Action<int> renderFrame, Action<string> reportFps)
        {
            try
            {
                if (this.AdvanceTick(out int frame, out int delayMs) != TickResult.Frame)
                {
                    return;
                }

                renderFrame(frame);
                string? fps = this.FrameShown(frame, delayMs);
                if (fps != null)
                {
                    reportFps(fps);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GifBolt] render error {ex.GetType().Name}: {ex.Message}");
                this.OnRenderError(ex);
            }
        }

        /// <summary>
        /// Gets how long the render timer can sleep: the time left until the current frame is due, never
        /// below <see cref="GifPlayer.MinRenderIntervalMs"/>. Slow GIFs then wake the UI far less often than at 60 Hz.
        /// </summary>
        /// <returns>The timer interval in milliseconds.</returns>
        protected int NextTickDelayMs()
        {
            int delay = this.Player?.GetFrameDelayMs(this.Player.CurrentFrame) ?? 0;
            if (delay <= 0)
            {
                delay = GifPlayer.DefaultMinFrameDelayMs;
            }

            return Math.Max(GifPlayer.MinRenderIntervalMs, delay - (int)this._frameClock.ElapsedMilliseconds);
        }

        /// <summary>
        /// Restarts the frame clock after a frame was shown and counts it for FPS reporting.
        /// </summary>
        /// <param name="frame">The frame that was shown.</param>
        /// <param name="delayMs">The delay applied to it.</param>
        /// <returns>A diagnostics line about once per second, otherwise null.</returns>
        protected string? FrameShown(int frame, int delayMs)
        {
            this._frameClock.Restart();
            this._fpsFrames++;
            long elapsed = this._fpsClock.ElapsedMilliseconds;
            if (elapsed <= 1000)
            {
                return null;
            }

            double fps = this._fpsFrames * 1000.0 / elapsed;
            this._fpsClock.Restart();
            this._fpsFrames = 0;
            return $"FPS: {fps:F1} | Frame: {frame} | Delay: {delayMs}ms";
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationControllerBase"/> class.
        /// </summary>
        /// <remarks>
        /// Derived classes are responsible for initializing the Player property
        /// and creating the animation context after loading the GIF.
        /// </remarks>
        protected GifAnimationControllerBase()
        {
        }

        /// <summary>
        /// Starts playback of the animation.
        /// </summary>
        public virtual void Play()
        {
            if (this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            // Started is raised once per fresh play: not when resuming from a pause or from hiding.
            bool fresh = this.State == ControllerState.Ready || this.State == ControllerState.Completed;
            if (!this.Transition(ControllerState.Playing))
            {
                return;
            }

            this.Player.Play();
            GifPlayer.SetAnimationPlaying(this.AnimationContext, true, false);
            this._frameClock.Restart();
            this._fpsClock.Restart();
            this._fpsFrames = 0;
            if (fresh)
            {
                this.OnAnimationStarted();
            }
        }

        /// <summary>
        /// Pauses playback of the animation.
        /// </summary>
        public virtual void Pause()
        {
            if (this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            if (this.State == ControllerState.Playing || this.State == ControllerState.Suspended)
            {
                this.Transition(ControllerState.Paused);
            }

            this._decodeAhead?.Invalidate();
            this.Player.Pause();
            GifPlayer.SetAnimationPlaying(this.AnimationContext, false, false);
        }

        /// <summary>
        /// Stops playback and resets to the first frame.
        /// </summary>
        public virtual void Stop()
        {
            if (this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            // A completed animation stays completed until it is played or rewound.
            if (this.State != ControllerState.Completed)
            {
                this.Transition(ControllerState.Ready);
            }

            this._decodeAhead?.Invalidate();
            this.Player.Stop();
            GifPlayer.SetAnimationPlaying(this.AnimationContext, false, true);
        }

        /// <summary>
        /// Jumps back to the first frame; keeps playing when it was playing.
        /// </summary>
        public virtual void Rewind()
        {
            if (this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                return;
            }

            bool wasPlaying = this.IsPlaying;
            this.Stop();
            this.Transition(ControllerState.Ready);
            if (wasPlaying)
            {
                this.Play();
            }
        }

        /// <summary>
        /// Gets the index of the frame being shown.
        /// </summary>
        public int CurrentFrameIndex => this.Player?.CurrentFrame ?? 0;

        /// <summary>
        /// Gets the number of frames in the loaded GIF.
        /// </summary>
        public int TotalFrames => this.Player?.FrameCount ?? 0;

        /// <summary>
        /// Shows a specific frame without changing the playing state.
        /// </summary>
        /// <param name="frameIndex">The frame to show; out-of-range values are ignored.</param>
        public virtual void GoToFrame(int frameIndex)
        {
            if (this.Player == null || this.AnimationContext == System.IntPtr.Zero
                || frameIndex < 0 || frameIndex >= this.Player.FrameCount)
            {
                return;
            }

            this._decodeAhead?.Invalidate();
            this.Player.CurrentFrame = frameIndex;
            GifPlayer.SetAnimationCurrentFrame(this.AnimationContext, frameIndex);
        }

        /// <summary>
        /// Sets the repeat behavior for the animation.
        /// </summary>
        /// <param name="repeatBehavior">The repeat behavior string ("Forever", "3x", "0x", etc.).</param>
        public virtual void SetRepeatBehavior(string repeatBehavior)
        {
            if (string.IsNullOrWhiteSpace(repeatBehavior))
            {
                return;
            }

            // Not loaded yet: remember it, CreateContext applies it.
            if (this.Player == null || this.AnimationContext == System.IntPtr.Zero)
            {
                this._pendingRepeatBehavior = repeatBehavior;
                return;
            }

            GifPlayer.SetAnimationRepeatCount(this.AnimationContext, this.Player.ComputeRepeatCount(repeatBehavior));
        }

        /// <summary>
        /// Sets the scaling filter for image resizing operations.
        /// </summary>
        /// <param name="filter">The scaling filter to apply.</param>
        /// <remarks>
        /// This method should be overridden by derived classes that support scaling operations.
        /// The base implementation only records the filter.
        /// </remarks>
        public virtual void SetScalingFilter(ScalingFilter filter)
        {
            this.CurrentScalingFilter = filter;
        }

        /// <summary>
        /// Gets the current repeat count from the animation context.
        /// </summary>
        /// <returns>The current repeat count (-1=infinite, 0=complete, >0=remaining).</returns>
        protected int GetRepeatCount()
        {
            if (this.AnimationContext == System.IntPtr.Zero)
            {
                return 1;
            }

            var state = GifPlayer.GetAnimationState(this.AnimationContext);
            return state.RepeatCount;
        }

        /// <summary>
        /// Releases all resources held by the animation controller.
        /// </summary>
        public virtual void Dispose()
        {
            this.MarkDisposed();

            // Waits for the worker to leave the player before the player is freed.
            this._decodeAhead?.Dispose();
            if (this.AnimationContext != System.IntPtr.Zero)
            {
                GifPlayer.DestroyAnimationContext(this.AnimationContext);
                this.AnimationContext = System.IntPtr.Zero;
            }

            this.Player?.Dispose();
        }
    }
}
