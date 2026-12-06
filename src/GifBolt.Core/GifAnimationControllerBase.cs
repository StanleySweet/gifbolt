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
        /// Gets a value indicating whether the animation ran through all its repetitions.
        /// </summary>
        public bool IsComplete { get; private set; }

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
            this.IsComplete = true;
            this.OnAnimationCompleted();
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
            if (!visible && this.IsPlaying)
            {
                this._pausedByHiding = true;
                this.Pause();
            }
            else if (visible && this._pausedByHiding)
            {
                this._pausedByHiding = false;
                if (!this.IsPlaying)
                {
                    this.Play();
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether the native animation context is playing.
        /// </summary>
        public bool IsPlaying =>
            this.AnimationContext != System.IntPtr.Zero && GifPlayer.GetAnimationState(this.AnimationContext).IsPlaying != 0;

        private readonly Stopwatch _frameClock = new Stopwatch();
        private readonly Stopwatch _fpsClock = new Stopwatch();
        private int _fpsFrames;
        private bool _pausedByHiding;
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
        /// <returns>The pixels, or null when decoding failed.</returns>
        protected byte[]? GetFramePixels(int frameIndex, int displayWidth, int displayHeight, out int width, out int height)
        {
            width = 0;
            height = 0;
            GifPlayer? player = this.Player;
            if (player == null)
            {
                return null;
            }

            PixelBuffer buffer;
            if (this.CurrentScalingFilter == ScalingFilter.None)
            {
                if (!player.TryGetFramePixelsBgra32PremultipliedBuffer(frameIndex, out buffer))
                {
                    return null;
                }

                width = player.Width;
                height = player.Height;
            }
            else
            {
                if (displayWidth < 10 || displayHeight < 10)
                {
                    displayWidth = player.Width;
                    displayHeight = player.Height;
                }

                if (!player.TryGetFramePixelsBgra32PremultipliedScaledBuffer(
                    frameIndex, displayWidth, displayHeight, out buffer, out width, out height, filter: this.CurrentScalingFilter))
                {
                    return null;
                }
            }

            try
            {
                return buffer.IsValid && buffer.SizeInBytes > 0 ? buffer.ToArray() : null;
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
                player.ResetCanvas();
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

            this.IsComplete = false;
            this.Player.Play();
            GifPlayer.SetAnimationPlaying(this.AnimationContext, true, false);
            this._frameClock.Restart();
            this._fpsClock.Restart();
            this._fpsFrames = 0;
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
            this.IsComplete = false;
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

            this.Player.ResetCanvas();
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
            if (this.AnimationContext != System.IntPtr.Zero)
            {
                GifPlayer.DestroyAnimationContext(this.AnimationContext);
                this.AnimationContext = System.IntPtr.Zero;
            }

            this.Player?.Dispose();
        }
    }
}
