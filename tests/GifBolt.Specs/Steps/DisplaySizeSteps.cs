// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class DisplaySizeSteps
    {
        private readonly ControllerSteps _controller;
        private int _width;
        private int _height;
        private (int Width, int Height) _fit;
        private readonly List<(int Frame, int Width, int Height, byte[] Pixels)> _played = new List<(int, int, int, byte[])>();

        public DisplaySizeSteps(ControllerSteps controller) => this._controller = controller;

        private TestController Controller => (TestController)this._controller.Controller;

        [When("I decode frame (\\d+) for a display of (\\d+) x (\\d+)")]
        public void Decode(int frame, int displayWidth, int displayHeight)
        {
            byte[]? pixels = this.Controller.PixelsAt(frame, displayWidth, displayHeight, out this._width, out this._height);
            Assert.NotNull(pixels);
            Assert.Equal(this._width * this._height * 4, pixels!.Length);
        }

        [Then("the decoded frame is (\\d+) x (\\d+)")]
        public void Decoded(int width, int height)
        {
            Assert.Equal(width, this._width);
            Assert.Equal(height, this._height);
        }

        [When("the controller plays three frames at a display of (\\d+) x (\\d+)")]
        public void PlaysAt(int width, int height) => this.Play(width, height);

        [When("the display changes to (\\d+) x (\\d+) and it plays three frames")]
        public void ChangesTo(int width, int height)
        {
            this.Controller.SizeChanged();
            this.Play(width, height);
        }

        private void Play(int width, int height)
        {
            var c = this.Controller;
            c.Play();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int start = this._played.Count;
            while (this._played.Count < start + 3 && clock.Elapsed < TimeSpan.FromSeconds(20))
            {
                var (result, frame) = c.Tick();
                if (result == "Frame")
                {
                    byte[]? pixels = c.PixelsAt(frame, width, height, out int w, out int h);
                    Assert.NotNull(pixels);
                    this._played.Add((frame, w, h, pixels!));
                }

                System.Threading.Thread.Sleep(2);
            }

            Assert.Equal(start + 3, this._played.Count);
        }

        [Then("every frame played is the area average of the full frame at the size it was played at")]
        public void PlayedEqualDirect()
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(DecodeAheadSteps.LargePath));
            foreach (var (frame, width, height, pixels) in this._played)
            {
                Assert.True(player.TryGetFrameRegion(frame, width, height, ScalingFilter.Area, -1, out FrameRegion region, out PixelBuffer expected));
                Assert.Equal((width, height), (region.Width, region.Height));
                Assert.True(pixels.AsSpan().SequenceEqual(expected.ToArray()), $"frame {frame} at {width}x{height} differs");
                expected.Dispose();
            }

            Assert.Contains(this._played, p => p.Width == 100);
            Assert.Contains(this._played, p => p.Width == 60);
        }

        [When("the (\\w+) image box is (\\d+) x (\\d+) for a 500 x 400 GIF")]
        public void Fit(string stretch, int boxWidth, int boxHeight)
            => this._fit = DisplayFit.Compute(500, 400, boxWidth, boxHeight, Enum.Parse<DisplayStretch>(stretch));

        [Then("the fitted size is (\\d+) x (\\d+)")]
        public void Fitted(int width, int height) => Assert.Equal((width, height), this._fit);

        [Then("going from (\\d+) x (\\d+) to (\\d+) x (\\d+) is a meaningful change: (true|false)")]
        public void Meaningful(int fw, int fh, int tw, int th, bool expected)
            => Assert.Equal(expected, DisplayFit.IsMeaningfulChange(fw, fh, tw, th));
    }
}
