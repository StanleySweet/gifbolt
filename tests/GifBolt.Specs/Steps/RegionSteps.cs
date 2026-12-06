// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class RegionSteps : IDisposable
    {
        private readonly GifPlayer _player = new GifPlayer();
        private FrameDecodeAhead? _ahead;
        private byte[][] _full = Array.Empty<byte[]>();
        private byte[] _bitmap = Array.Empty<byte>();
        private int _steps;
        private int _width;
        private int _height;

        public void Dispose()
        {
            this._ahead?.Dispose();
            this._player.Dispose();
        }

        [Given("the (\\w+) GIF and its full frames")]
        public void Given(string gif)
        {
            string path = gif == "sample" ? Sample.Path : System.IO.Path.Combine(AppContext.BaseDirectory, "assets", gif == "large" ? "large.gif" : gif + ".gif");
            this._full = DecodeAheadSteps.Reference(path);
            Assert.True(this._player.Load(path));
            this._width = this._player.Width;
            this._height = this._player.Height;
            this._bitmap = new byte[this._width * this._height * 4];
            this._ahead = new FrameDecodeAhead(this._player);
        }

        private void Blit(FrameRegion region, PixelBuffer buffer)
        {
            byte[] pixels = buffer.ToArray();
            Assert.Equal(region.Width * region.Height * 4, pixels.Length);
            for (int y = 0; y < region.Height; y++)
            {
                Buffer.BlockCopy(pixels, y * region.Width * 4, this._bitmap, ((region.Y + y) * this._width + region.X) * 4, region.Width * 4);
            }
        }

        private void Check(int frame)
        {
            Assert.True(this._bitmap.AsSpan().SequenceEqual(this._full[frame]), $"step {this._steps}: bitmap differs from frame {frame}");
            this._steps++;
        }

        [When("a bitmap is patched with the changed part of every frame, three loops")]
        public void Patch()
        {
            int n = this._full.Length;
            int shown = -1;
            bool smaller = false;
            for (int i = 0; i < 3 * n; i++)
            {
                int frame = i % n;
                Assert.True(this._player.TryGetFrameRegion(frame, 0, 0, ScalingFilter.None, shown, out FrameRegion region, out PixelBuffer buffer));
                smaller |= region.Width * region.Height < this._width * this._height;
                Assert.True(region.Basis < 0 || region.Basis == shown);
                this.Blit(region, buffer);
                buffer.Dispose();
                shown = frame;
                this.Check(frame);
            }

            Assert.Equal(3 * n, this._steps);
            this._smaller = smaller;
        }

        private bool _smaller;

        [When("a bitmap is patched with frames decoded ahead, two loops")]
        public void PatchAhead()
        {
            int n = this._full.Length;
            int shown = -1;
            for (int i = 0; i < 2 * n; i++)
            {
                int frame = i % n;
                var clock = Stopwatch.StartNew();
                FrameRegion region;
                PixelBuffer buffer;
                while (!this._ahead!.TryTake(frame, 0, 0, ScalingFilter.None, shown, out region, out buffer))
                {
                    // The controller decodes synchronously when nothing is ready.
                    if (clock.Elapsed > TimeSpan.FromMilliseconds(20))
                    {
                        Assert.True(this._player.TryGetFrameRegion(frame, 0, 0, ScalingFilter.None, shown, out region, out buffer));
                        break;
                    }

                    Thread.Sleep(1);
                }

                this.Blit(region, buffer);
                buffer.Dispose();
                shown = frame;
                this.Check(frame);
                if (frame + 1 < n)
                {
                    this._ahead!.Request(frame + 1, 0, 0, ScalingFilter.None, frame);
                }
                else
                {
                    this._ahead!.Invalidate();
                    shown = frame;
                }
            }
        }

        [Then("the bitmap equals the full frame after every step")]
        public void Equal() => Assert.True(this._steps > 0);

        [When("frame 4 is requested ahead as a patch of frame 3")]
        public void RequestPatch()
        {
            this._ahead!.Request(4, 0, 0, ScalingFilter.None, 3);
            var clock = Stopwatch.StartNew();
            while (!this._ahead.HasReady && clock.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(1);
            }

            Assert.True(this._ahead.HasReady);
        }

        [Then("asking for frame 4 for a bitmap showing frame 1 gets nothing")]
        public void WrongBasis() => Assert.False(this._ahead!.TryTake(4, 0, 0, ScalingFilter.None, 1, out _, out _));

        [Then("asking for frame 4 for a bitmap showing frame 3 gets a smaller part of the canvas")]
        public void RightBasis()
        {
            Assert.True(this._ahead!.TryTake(4, 0, 0, ScalingFilter.None, 3, out FrameRegion region, out PixelBuffer buffer));
            buffer.Dispose();
            Assert.Equal(3, region.Basis);
            Assert.True(region.Width * region.Height < this._width * this._height);
        }
    }
}
