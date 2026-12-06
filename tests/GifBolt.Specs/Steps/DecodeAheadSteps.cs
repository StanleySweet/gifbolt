// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class DecodeAheadSteps
    {
        internal static readonly string LargePath = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "large.gif");

        private GifPlayer _player = new GifPlayer();
        private FrameDecodeAhead _ahead = null!;
        private byte[][] _reference = Array.Empty<byte[]>();

        /// <summary>Every frame of a GIF decoded the plain way, in order, on a fresh player.</summary>
        internal static byte[][] Reference(string path)
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(path));
            return Enumerable.Range(0, player.FrameCount).Select(i =>
            {
                Assert.True(player.TryGetFramePixelsBgra32PremultipliedBuffer(i, out var b));
                using (b)
                {
                    return b.ToArray();
                }
            }).ToArray();
        }

        [AfterScenario]
        public void Cleanup()
        {
            this._ahead?.Dispose();
            this._player.Dispose();
        }

        [Given("the large GIF and its synchronously decoded frames")]
        public void Large()
        {
            Assert.True(this._player.Load(LargePath));
            this._ahead = new FrameDecodeAhead(this._player);
            this._reference = Reference(LargePath);
        }

        private bool Take(int frame, int displayWidth, out byte[]? pixels)
        {
            bool ok = this._ahead.TryTake(frame, displayWidth, 0, ScalingFilter.None, out _, out _, out PixelBuffer buffer);
            pixels = ok ? buffer.ToArray() : null;
            buffer.Dispose();
            return ok;
        }

        private void RequestAndWait(int frame)
        {
            this._ahead.Request(frame, 0, 0, ScalingFilter.None);

            // Taking waits for a frame that is being decoded; one still queued needs a moment.
            var clock = Stopwatch.StartNew();
            while (!this.Take(frame, 0, out this._taken0) && clock.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(1);
            }
        }

        private byte[]? _taken0;
        private int _createdAfterFirstLoop;

        [Then("the pixel buffers made stay at (\\d+) or fewer and did not grow after the first loop")]
        public void BuffersReused(int max)
        {
            Assert.InRange(this._player.PooledBuffersCreated, 1, max);
            Assert.Equal(this._createdAfterFirstLoop, this._player.PooledBuffersCreated);
        }

        [When("every frame is requested ahead and taken, twice around the loop")]
        public void Loops() => this.LoopsTimes(2);

        [When("every frame is requested ahead and taken, (\\d+) times around the loop")]
        public void LoopsTimes(int loops)
        {
            int n = this._reference.Length;
            var taken = new System.Collections.Generic.List<(int, byte[]?)>();
            for (int i = 0; i < loops * n; i++)
            {
                if (i == n)
                {
                    this._createdAfterFirstLoop = this._player.PooledBuffersCreated;
                }

                int frame = i % n;
                if (frame == 0 && i > 0)
                {
                    // What the controller does when the animation wraps.
                    this._ahead.Invalidate();
                }

                this.RequestAndWait(frame);
                taken.Add((frame, this._taken0));
                if (frame + 1 < n)
                {
                    this._ahead.Request(frame + 1, 0, 0, ScalingFilter.None);
                }
            }

            this._allTaken = taken;
        }

        private System.Collections.Generic.List<(int, byte[]?)> _allTaken = new System.Collections.Generic.List<(int, byte[]?)>();

        [Then("every taken frame equals its synchronous decode")]
        public void AllEqual()
        {
            Assert.True(this._allTaken.Count >= 2 * this._reference.Length && this._allTaken.Count % this._reference.Length == 0);
            foreach (var (frame, pixels) in this._allTaken)
            {
                Assert.NotNull(pixels);
                Assert.True(pixels!.AsSpan().SequenceEqual(this._reference[frame]), $"frame {frame} differs");
            }
        }

        [When("frame (\\d+) is requested ahead and becomes ready")]
        public void Ready(int frame)
        {
            this._ahead.Request(frame, 0, 0, ScalingFilter.None);
            var clock = Stopwatch.StartNew();
            while (!this._ahead.HasReady && clock.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(1);
            }

            Assert.True(this._ahead.HasReady);
        }

        [When("the decoded-ahead frame is invalidated")]
        public void Invalidate() => this._ahead.Invalidate();

        [Then("asking for frame (\\d+) gets nothing")]
        public void Nothing(int frame) => Assert.False(this.Take(frame, 0, out _));

        [Then("asking for frame (\\d+) at another display size gets nothing")]
        public void OtherSize(int frame) => Assert.False(this._ahead.TryTake(frame, 64, 64, ScalingFilter.Bilinear, out _, out _, out _));

        [Then("asking for frame (\\d+) gets the synchronous pixels")]
        public void SamePixels(int frame)
        {
            Assert.True(this.Take(frame, 0, out var pixels));
            Assert.True(pixels!.AsSpan().SequenceEqual(this._reference[frame]));
        }

        [Then("disposing right after a request never fails, (\\d+) times")]
        public void DisposeRace(int times)
        {
            for (int i = 0; i < times; i++)
            {
                using var player = new GifPlayer();
                Assert.True(player.Load(LargePath));
                var ahead = new FrameDecodeAhead(player);
                ahead.Request(1 + (i % 5), 0, 0, ScalingFilter.None);
                ahead.Dispose();
                ahead.Request(1, 0, 0, ScalingFilter.None);
                Assert.False(ahead.TryTake(1, 0, 0, ScalingFilter.None, out _, out _, out _));
            }
        }
    }
}
