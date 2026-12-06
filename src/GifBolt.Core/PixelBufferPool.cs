// <copyright file="PixelBufferPool.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Collections.Generic;

namespace GifBolt
{
    /// <summary>
    /// A few native pixel buffers that are handed out and taken back, so decoding a frame does not allocate
    /// one every time. A buffer keeps its storage when it is refilled with a frame that is not larger, so
    /// after the first loop nothing is allocated. Thread-safe: any thread may rent and return.
    /// </summary>
    internal sealed class PixelBufferPool : IDisposable
    {
        // One frame is shown, one is ready and one is being decoded at most, so three cover the steady state.
        internal const int MaxIdle = 3;

        private readonly object _gate = new object();
        private readonly Stack<IntPtr> _idle = new Stack<IntPtr>();
        private bool _disposed;
        private int _created;

        /// <summary>Gets the number of native buffers this pool has ever made (for specs).</summary>
        public int Created
        {
            get
            {
                lock (this._gate)
                {
                    return this._created;
                }
            }
        }

        /// <summary>Takes an idle buffer for a decode, or zero when there is none (the decode then makes one).</summary>
        /// <returns>The native handle, or zero.</returns>
        public IntPtr Rent()
        {
            lock (this._gate)
            {
                return this._idle.Count > 0 ? this._idle.Pop() : IntPtr.Zero;
            }
        }

        /// <summary>Wraps a filled native buffer so that disposing it returns it here.</summary>
        /// <param name="handle">The native handle the decode filled (rented or new).</param>
        /// <param name="sizeInBytes">The size of the pixels.</param>
        /// <param name="wasRented">Whether the handle came from <see cref="Rent"/>.</param>
        /// <returns>The buffer.</returns>
        public PixelBuffer Wrap(IntPtr handle, int sizeInBytes, bool wasRented)
        {
            if (!wasRented)
            {
                lock (this._gate)
                {
                    this._created++;
                }
            }

            return new PixelBuffer(handle, sizeInBytes, this);
        }

        /// <summary>Takes a buffer back; it is released when the pool is full or disposed.</summary>
        /// <param name="handle">The native handle.</param>
        public void Return(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            lock (this._gate)
            {
                if (!this._disposed && this._idle.Count < MaxIdle)
                {
                    this._idle.Push(handle);
                    return;
                }
            }

            Internal.Native.gb_pixel_buffer_release(handle);
        }

        /// <summary>Releases the idle buffers; buffers still out are released when they come back.</summary>
        public void Dispose()
        {
            IntPtr[] idle;
            lock (this._gate)
            {
                this._disposed = true;
                idle = this._idle.ToArray();
                this._idle.Clear();
            }

            foreach (IntPtr handle in idle)
            {
                Internal.Native.gb_pixel_buffer_release(handle);
            }
        }
    }
}
