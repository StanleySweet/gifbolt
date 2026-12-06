// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class OutOfOrderSteps : IDisposable
    {
        private readonly GifPlayer _player = new GifPlayer();
        private byte[][] _fresh = Array.Empty<byte[]>();
        private readonly List<(int Frame, byte[] Pixels)> _read = new List<(int, byte[])>();

        public void Dispose() => this._player.Dispose();

        [Given(@"^the (sample|large) GIF and its freshly decoded frames$")]
        public void Given(string gif)
        {
            string path = gif == "large" ? DecodeAheadSteps.LargePath : Sample.Path;
            this._fresh = DecodeAheadSteps.Reference(path);
            Assert.True(this._player.Load(path));
        }

        private void Read(int frame)
        {
            Assert.True(this._player.TryGetFramePixelsBgra32PremultipliedBuffer(frame, out PixelBuffer buffer));
            this._read.Add((frame, buffer.ToArray()));
            buffer.Dispose();
        }

        [When("every frame is decoded in order on one player")]
        public void InOrder()
        {
            for (int i = 0; i < this._fresh.Length; i++)
            {
                this.Read(i);
            }

            this._read.Clear();
        }

        [When("frame (\\d+) is read again")]
        public void Again(int frame) => this.Read(frame);

        [When("frames ([\\d, ]+) are read in this order on one player")]
        public void Order(string list)
        {
            foreach (int frame in list.Split(',').Select(s => int.Parse(s.Trim())))
            {
                this.Read(frame);
            }
        }

        [When("the frame cache holds (\\d+) frames and every frame is read in order, then in reverse")]
        public void Evicting(int cache)
        {
            this._player.MaxCachedFramesCount = (uint)cache;
            for (int i = 0; i < this._fresh.Length; i++)
            {
                this.Read(i);
            }

            for (int i = this._fresh.Length - 1; i >= 0; i--)
            {
                this.Read(i);
            }
        }

        [When("the default frame cache is used and every frame is read in order three times")]
        public void DefaultCache()
        {
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < this._fresh.Length; i++)
                {
                    this.Read(i);
                }
            }
        }

        [Then("the default frame cache holds (\\d+) frames")]
        public void DefaultHolds(int n) => Assert.Equal((uint)n, this._player.MaxCachedFramesCount);

        [Then("the frame read equals the fresh decode of frame (\\d+)")]
        public void Single(int frame)
        {
            Assert.Single(this._read);
            Assert.True(this._read[0].Pixels.AsSpan().SequenceEqual(this._fresh[frame]), $"frame {frame} differs from a fresh decode");
        }

        [Then("each frame read equals the fresh decode of that frame")]
        public void Each()
        {
            Assert.NotEmpty(this._read);
            foreach (var (frame, pixels) in this._read)
            {
                Assert.True(pixels.AsSpan().SequenceEqual(this._fresh[frame]), $"frame {frame} differs from a fresh decode");
            }
        }
    }
}
