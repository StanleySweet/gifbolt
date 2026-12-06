// SPDX-License-Identifier: MIT
using System;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class GpuStreamSteps
    {
        private readonly GifPlayer _player = new GifPlayer();
        private PixelBuffer _buffer;

        [AfterScenario]
        public void Cleanup()
        {
            this._buffer.Dispose();
            this._player.Dispose();
        }

        [Given("the large GIF decoded for a software player")]
        public void Decoded()
        {
            Assert.True(this._player.Load(DecodeAheadSteps.LargePath));
            Assert.True(this._player.TryGetFramePixelsBgra32PremultipliedBuffer(0, out this._buffer));
        }

        [Then("uploading its pixels returns no texture")]
        public void Refused() =>
            Assert.Equal(IntPtr.Zero, this._player.UploadGpuPixels(this._buffer.DataPointer, this._buffer.SizeInBytes));

        [Then("uploading nothing returns no texture")]
        public void Nothing() => Assert.Equal(IntPtr.Zero, this._player.UploadGpuPixels(IntPtr.Zero, 0));
    }
}
