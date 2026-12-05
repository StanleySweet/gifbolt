// SPDX-License-Identifier: MIT
using System;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class BufferSteps
    {
        [Then("a buffer can be retained, copied and released twice")]
        public void RefCount()
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            Assert.True(player.TryGetFramePixelsBgra32PremultipliedBuffer(0, out var buffer));
            buffer.AddRef();
            Assert.Equal(player.Width * player.Height * 4, buffer.ToArray().Length);
            buffer.Dispose();
            Assert.False(buffer.IsValid);
            Assert.Empty(buffer.ToArray());
            buffer.AddRef();
            buffer.Dispose();
        }

        [Then("a default pixel buffer is invalid and empty")]
        public void Default()
        {
            var buffer = default(PixelBuffer);
            Assert.False(buffer.IsValid);
            Assert.Equal(0, buffer.SizeInBytes);
            Assert.Empty(buffer.ToArray());
            buffer.AddRef();
            buffer.Dispose();
        }

        [Then("the frame advance result structs default to zero")]
        public void Defaults()
        {
            var a = new FrameAdvanceResult();
            Assert.Equal(0, a.NextFrame);
            Assert.Equal(0, a.IsComplete);
            Assert.Equal(0, a.UpdatedRepeatCount);
            var b = new FrameAdvanceTimedResult();
            Assert.Equal(0, b.NextFrame);
            Assert.Equal(0, b.IsComplete);
        }

        [Then("the frame advance result structs keep their constructor values")]
        public void Values()
        {
            var a = new FrameAdvanceResult(4, true, 2);
            Assert.Equal(4, a.NextFrame);
            Assert.Equal(1, a.IsComplete);
            Assert.Equal(2, a.UpdatedRepeatCount);
        }

        [Then("creating a player with the D3D9Ex backend returns null")]
        public void Backend()
        {
            using var p = GifPlayer.CreateWithBackend(GifPlayer.Backend.D3D9Ex);
            if (OperatingSystem.IsWindows())
            {
                return; // may succeed on Windows with a GPU
            }

            Assert.Null(p);
        }
    }
}
