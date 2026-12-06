// <copyright file="FrameDecodeAhead.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Threading;

namespace GifBolt
{
    /// <summary>
    /// Decodes the next frame of a player on a thread-pool thread while the current one is shown, so the
    /// UI thread only has to copy a finished buffer. At most one frame is kept ready. The player
    /// serializes every native decoder call, so the UI thread can decode synchronously whenever the
    /// ready frame is missing or stale; nothing is ever dropped or shown out of order.
    /// </summary>
    internal sealed class FrameDecodeAhead : IDisposable
    {
        private readonly GifPlayer _player;
        private readonly object _gate = new object();

        // Bumped by Invalidate: a frame decoded under an older generation is discarded, never published.
        private int _generation;
        private bool _disposed;
        private bool _running;

        private bool _hasWanted;
        private Key _wanted;
        private int _wantedBasis = -1;
        private bool _hasInFlight;
        private Key _inFlight;

        private bool _hasReady;
        private Key _readyKey;
        private PixelBuffer _readyBuffer;
        private FrameRegion _readyRegion;

        /// <summary>Initializes a new instance of the <see cref="FrameDecodeAhead"/> class.</summary>
        /// <param name="player">The player to decode from; it must outlive this object.</param>
        public FrameDecodeAhead(GifPlayer player) => this._player = player;

        /// <summary>Gets a value indicating whether a decoded frame is waiting (for specs).</summary>
        public bool HasReady
        {
            get
            {
                lock (this._gate)
                {
                    return this._hasReady;
                }
            }
        }

        /// <summary>
        /// Takes the frame when it is ready, waiting for it when the worker is decoding it right now.
        /// </summary>
        /// <param name="frame">The frame index.</param>
        /// <param name="displayWidth">The display width the frame was requested for.</param>
        /// <param name="displayHeight">The display height the frame was requested for.</param>
        /// <param name="filter">The scaling filter the frame was requested for.</param>
        /// <param name="width">The width of the pixels.</param>
        /// <param name="height">The height of the pixels.</param>
        /// <param name="buffer">The pixels; the caller disposes them.</param>
        /// <returns>false when the frame is not available; decode it synchronously then.</returns>
        public bool TryTake(int frame, int displayWidth, int displayHeight, ScalingFilter filter, out int width, out int height, out PixelBuffer buffer)
        {
            // Without a basis only a whole frame qualifies.
            bool ok = this.TryTake(frame, displayWidth, displayHeight, filter, -1, out FrameRegion region, out buffer);
            width = region.Width;
            height = region.Height;
            return ok;
        }

        /// <summary>
        /// Takes the frame when it is ready, waiting for it when the worker is decoding it right now.
        /// </summary>
        /// <param name="frame">The frame index.</param>
        /// <param name="displayWidth">The display width the frame was requested for.</param>
        /// <param name="displayHeight">The display height the frame was requested for.</param>
        /// <param name="filter">The scaling filter the frame was requested for.</param>
        /// <param name="basis">The frame the caller's bitmap shows now; a frame holding only what changed since another frame is not taken.</param>
        /// <param name="region">The part of the frame the pixels cover.</param>
        /// <param name="buffer">The pixels; the caller disposes them.</param>
        /// <returns>false when the frame is not available; decode it synchronously then.</returns>
        public bool TryTake(int frame, int displayWidth, int displayHeight, ScalingFilter filter, int basis, out FrameRegion region, out PixelBuffer buffer)
        {
            var key = new Key(frame, displayWidth, displayHeight, filter);
            lock (this._gate)
            {
                while (!this._disposed && this._hasInFlight && this._inFlight.Equals(key))
                {
                    Monitor.Wait(this._gate);
                }

                if (this._hasReady && this._readyKey.Equals(key)
                    && (this._readyRegion.Basis < 0 || this._readyRegion.Basis == basis))
                {
                    this._hasReady = false;
                    region = this._readyRegion;
                    buffer = this._readyBuffer;
                    this._readyBuffer = default;
                    return true;
                }
            }

            region = default;
            buffer = default;
            return false;
        }

        /// <summary>Asks the worker to decode a frame, unless that frame is already ready or being decoded.</summary>
        /// <param name="frame">The frame index.</param>
        /// <param name="displayWidth">The display width.</param>
        /// <param name="displayHeight">The display height.</param>
        /// <param name="filter">The scaling filter.</param>
        public void Request(int frame, int displayWidth, int displayHeight, ScalingFilter filter) => this.Request(frame, displayWidth, displayHeight, filter, -1);

        /// <summary>Asks the worker to decode a frame, unless that frame is already ready or being decoded.</summary>
        /// <param name="frame">The frame index.</param>
        /// <param name="displayWidth">The display width.</param>
        /// <param name="displayHeight">The display height.</param>
        /// <param name="filter">The scaling filter.</param>
        /// <param name="basis">The frame the caller's bitmap will show when this one is taken (normally frame - 1), or -1 for a whole frame.</param>
        public void Request(int frame, int displayWidth, int displayHeight, ScalingFilter filter, int basis)
        {
            var key = new Key(frame, displayWidth, displayHeight, filter);
            lock (this._gate)
            {
                if (this._disposed
                    || (this._hasReady && this._readyKey.Equals(key))
                    || (this._hasInFlight && this._inFlight.Equals(key)))
                {
                    return;
                }

                this._wanted = key;
                this._wantedBasis = basis;
                this._hasWanted = true;
                if (!this._running)
                {
                    this._running = true;
                    ThreadPool.QueueUserWorkItem(this.Work);
                }
            }
        }

        /// <summary>Drops the ready frame and the pending request; a frame being decoded is discarded when it finishes.</summary>
        public void Invalidate()
        {
            lock (this._gate)
            {
                this.DiscardLocked();
            }
        }

        /// <summary>Discards everything and waits for the worker to leave the player, so the player can be freed.</summary>
        public void Dispose()
        {
            lock (this._gate)
            {
                this._disposed = true;
                this.DiscardLocked();
                while (this._running)
                {
                    Monitor.Wait(this._gate);
                }
            }
        }

        private void DiscardLocked()
        {
            this._generation++;
            this._hasWanted = false;
            this._hasInFlight = false;
            if (this._hasReady)
            {
                this._hasReady = false;
                this._readyBuffer.Dispose();
                this._readyBuffer = default;
            }

            Monitor.PulseAll(this._gate);
        }

        private void Work(object? state)
        {
            while (true)
            {
                Key key;
                int basis;
                int generation;
                lock (this._gate)
                {
                    if (this._disposed || !this._hasWanted)
                    {
                        this._running = false;
                        Monitor.PulseAll(this._gate);
                        return;
                    }

                    key = this._wanted;
                    basis = this._wantedBasis;
                    this._hasWanted = false;
                    this._inFlight = key;
                    this._hasInFlight = true;
                    generation = this._generation;
                }

                PixelBuffer buffer = default;
                FrameRegion region = default;
                bool ok;
                try
                {
                    ok = this._player.TryGetFrameRegion(key.Frame, key.Width, key.Height, key.Filter, basis, out region, out buffer);
                }
                catch (Exception)
                {
                    ok = false;
                }

                lock (this._gate)
                {
                    this._hasInFlight = false;
                    if (ok && !this._disposed && generation == this._generation)
                    {
                        if (this._hasReady)
                        {
                            this._readyBuffer.Dispose();
                        }

                        this._hasReady = true;
                        this._readyKey = key;
                        this._readyBuffer = buffer;
                        this._readyRegion = region;
                    }
                    else
                    {
                        buffer.Dispose();
                    }

                    Monitor.PulseAll(this._gate);
                }
            }
        }

        private readonly struct Key : IEquatable<Key>
        {
            public Key(int frame, int width, int height, ScalingFilter filter)
            {
                this.Frame = frame;

                // The native size ignores the display size, so every display size is the same request.
                this.Width = filter == ScalingFilter.None ? 0 : width;
                this.Height = filter == ScalingFilter.None ? 0 : height;
                this.Filter = filter;
            }

            public int Frame { get; }

            public int Width { get; }

            public int Height { get; }

            public ScalingFilter Filter { get; }

            public bool Equals(Key other) =>
                this.Frame == other.Frame && this.Width == other.Width && this.Height == other.Height && this.Filter == other.Filter;
        }
    }
}
