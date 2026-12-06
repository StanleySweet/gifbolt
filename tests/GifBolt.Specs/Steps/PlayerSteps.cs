// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class PlayerSteps
    {
        private GifPlayer _player = new GifPlayer();
        private bool _result;
        private byte[] _pixels = Array.Empty<byte>();
        private int _outW;
        private int _outH;
        private Exception? _error;

        [AfterScenario]
        public void Cleanup() => this._player.Dispose();

        [Given("a new player")]
        public void GivenNewPlayer() => this._player = new GifPlayer();

        [Given("a player with the sample GIF loaded")]
        public void GivenLoaded()
        {
            this._player = new GifPlayer();
            Assert.True(this._player.Load(Sample.Path));
        }

        [Given("a new player with prefetching enabled")]
        public void Prefetch() => this._player = new GifPlayer { EnablePrefetching = true };

        [Then("the player reports a native handle")]
        public void Handle() => Assert.NotEqual(IntPtr.Zero, this._player.NativeDecoderHandle);

        [Given("a player with the fixture GIF \"([a-z_]+)\" loaded")]
        public void GivenFixtureLoaded(string name)
        {
            this._player = new GifPlayer();
            Assert.True(this._player.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "assets", name + ".gif")));
        }

        [Then("the player reports transparency")]
        public void ReportsTransparency() => Assert.True(this._player.HasTransparency);

        [Then("the player reports no transparency")]
        public void ReportsNoTransparency() => Assert.False(this._player.HasTransparency);

        [Then("the transparency flag can be read")]
        public void Transparency() => _ = this._player.HasTransparency;

        [When("I update the native texture for frame (-?\\d+)")]
        public void UpdateTexture(int i) => this._error = Record.Exception(() => this._player.UpdateNativeTexture(i));

        [When("I advance and render a frame")]
        public void AdvanceRender() => this._error ??= Record.Exception(() => this._player.AdvanceAndRenderFrame());

        [When("I read the current GPU texture pointer")]
        public void GpuPtr() => this._error ??= Record.Exception(() => this._player.GetCurrentGpuTexturePtr());

        [Then("updating the native texture for frame (\\d+) returns false")]
        public void UpdateFalse(int i) => Assert.False(this._player.UpdateNativeTexture(i));

        [Then("advancing and rendering a frame returns false")]
        public void AdvanceFalse() => Assert.False(this._player.AdvanceAndRenderFrame());

        [Then("the current GPU texture pointer is null")]
        public void GpuNull() => Assert.Equal(IntPtr.Zero, this._player.GetCurrentGpuTexturePtr());

        [Then("the player has no native handle and no transparency")]
        public void NoHandle()
        {
            Assert.Equal(IntPtr.Zero, this._player.NativeDecoderHandle);
            Assert.False(this._player.HasTransparency);
        }

        [Then("creating a player with the dummy backend succeeds or reports an error")]
        public void Dummy()
        {
            using var p = GifPlayer.CreateWithBackend(GifPlayer.Backend.Dummy);
            Assert.True(p == null || p.FrameCount == 0);
        }

        [Given("a new player with cache bounds (\\d+) and (\\d+)")]
        public void Bounds(uint min, uint max) => this._player = new GifPlayer { MinCachedFrames = min, MaxCachedFrames = max };

        [Given("a new player with cache percentage ([0-9.]+) and bounds (\\d+) and (\\d+)")]
        public void Percentage(string p, uint min, uint max)
            => this._player = new GifPlayer { CachePercentage = float.Parse(p, System.Globalization.CultureInfo.InvariantCulture), MinCachedFrames = min, MaxCachedFrames = max };

        [Then("the maximum cached frames is between (\\d+) and (\\d+)")]
        public void MaxBetween(uint lo, uint hi) => Assert.InRange(this._player.MaxCachedFramesCount, lo, hi);

        [Then("the maximum cached frames is half the frame count rounded")]
        public void MaxHalf() => Assert.Equal((uint)Math.Floor((this._player.FrameCount * 0.5) + 0.5), this._player.MaxCachedFramesCount);

        [When("I set the current frame to (\\d+)")]
        public void SetFrame(int i) => this._player.CurrentFrame = i;

        [Then("the frame delay of frame (\\d+) is (\\d+)")]
        public void FrameDelayEquals(int i, int ms) => Assert.Equal(ms, this._player.GetFrameDelayMs(i));

        [Then("the backend id is (-?\\d+)")]
        public void BackendIs(int id) => Assert.Equal(id, this._player.GetBackend());

        [Then("the native texture pointer for frame (\\d+) is null")]
        public void TextureNull(int i) => Assert.Equal(IntPtr.Zero, this._player.GetNativeTexturePtr(i));

        [When("I query the native texture pointer for frame (\\d+)")]
        public void TextureQuery(int i) => this._error = Record.Exception(() => this._player.GetNativeTexturePtr(i));

        [When("I load the sample GIF from its path")]
        public void LoadPath() => this._result = this._player.Load(Sample.Path);

        [When("I load the sample GIF from bytes")]
        public void LoadBytes() => this._result = this._player.Load(File.ReadAllBytes(Sample.Path));

        [When("I load the sample GIF from a stream")]
        public void LoadStream()
        {
            using var s = File.OpenRead(Sample.Path);
            this._result = this._player.Load(s);
        }

        [When("I try to load (.+)")]
        public void LoadBad(string what)
        {
            this._result = what switch
            {
                "a missing file path" => this._player.Load("/definitely/not/here.gif"),
                "an empty path" => this._player.Load(" "),
                "empty bytes" => this._player.Load(Array.Empty<byte>()),
                "null bytes" => this._player.Load((byte[])null!),
                "random bytes" => this._player.Load(Enumerable.Range(0, 64).Select(i => (byte)(i * 7)).ToArray()),
                "a null stream" => this._player.Load((Stream)null!),
                _ => throw new ArgumentException(what),
            };
        }

        [When("I read a stream that throws into the player")]
        public void LoadThrowingStream() => this._result = this._player.Load(new ThrowingStream());

        private sealed class ThrowingStream : MemoryStream
        {
            public override int Read(byte[] buffer, int offset, int count) => throw new IOException("boom");

            public override int Read(Span<byte> buffer) => throw new IOException("boom");
        }

        [Then("the load succeeds")]
        public void LoadOk() => Assert.True(this._result);

        [Then("the load fails")]
        public void LoadFail() => Assert.False(this._result);

        [Then("the player has at least (\\d+) frame")]
        public void HasFrames(int n) => Assert.True(this._player.FrameCount >= n);

        [Then("the player has a positive width and height")]
        public void HasSize()
        {
            Assert.True(this._player.Width > 0);
            Assert.True(this._player.Height > 0);
        }

        [When("I read frame (-?\\d+) as RGBA")]
        public void ReadRgba(int i) => this._result = this.Keep(this._player.TryGetFramePixelsRgba32Buffer(i, out var b), b);

        [When("I read frame (-?\\d+) as premultiplied BGRA")]
        public void ReadBgra(int i) => this._result = this.Keep(this._player.TryGetFramePixelsBgra32PremultipliedBuffer(i, out var b), b);

        [When("I read frame (\\d+) scaled to (\\d+) by (\\d+) with filter (\\w+)")]
        public void ReadScaled(int i, int w, int h, string filter)
        {
            this._result = this.Keep(
                this._player.TryGetFramePixelsBgra32PremultipliedScaledBuffer(
                    i, w, h, out var b, out this._outW, out this._outH, Enum.Parse<ScalingFilter>(filter)),
                b);
        }

        private bool Keep(bool ok, PixelBuffer buffer)
        {
            this._pixels = Array.Empty<byte>();
            if (ok)
            {
                Assert.True(buffer.IsValid);
                this._pixels = buffer.ToArray();
                buffer.Dispose();
            }

            return ok;
        }

        [Then("the read succeeds")]
        public void ReadOk() => Assert.True(this._result);

        [Then("the read fails")]
        public void ReadFail() => Assert.False(this._result);

        [Then("the buffer holds width x height x 4 bytes")]
        public void BufferSize() => Assert.Equal(this._player.Width * this._player.Height * 4, this._pixels.Length);

        [Then("the scaled buffer matches its reported size")]
        public void ScaledSize()
        {
            Assert.True(this._outW > 0 && this._outH > 0);
            Assert.Equal(this._outW * this._outH * 4, this._pixels.Length);
        }

        [Then("every frame delay is at least (\\d+) ms")]
        public void Delays(int min)
        {
            for (int i = 0; i < this._player.FrameCount; i++)
            {
                Assert.True(this._player.GetFrameDelayMs(i) >= min, $"frame {i}");
            }
        }

        [When("I set the minimum frame delay to (\\d+) ms")]
        public void SetMin(int ms) => this._player.MinFrameDelayMs = ms;

        [Then("the minimum frame delay is (\\d+) ms")]
        public void MinIs(int ms) => Assert.Equal(ms, this._player.MinFrameDelayMs);

        [When("I set the maximum cached frames to (\\d+)")]
        public void SetMax(uint n) => this._player.MaxCachedFramesCount = n;

        [Then("the maximum cached frames is (\\d+)")]
        public void MaxIs(uint n) => Assert.Equal(n, this._player.MaxCachedFramesCount);

        [Given("the player is on frame (\\d+)")]
        public void OnFrame(int i) => this._player.CurrentFrame = i;

        [When("I play the player")]
        public void Play() => this._player.Play();

        [When("I pause the player")]
        public void Pause() => this._player.Pause();

        [When("I stop the player")]
        public void Stop() => this._player.Stop();

        [Then("the player is playing")]
        public void IsPlaying() => Assert.True(this._player.IsPlaying);

        [Then("the player is not playing")]
        public void NotPlaying() => Assert.False(this._player.IsPlaying);

        [Then("the current frame is (\\d+)")]
        public void FrameIs(int i) => Assert.Equal(i, this._player.CurrentFrame);

        [When("I reset the canvas")]
        public void Reset() => this._player.ResetCanvas();

        [Then("the backend id can be read")]
        public void Backend() => Assert.True(this._player.GetBackend() >= 0);

        [When("I dispose the player twice")]
        public void DisposeTwice()
        {
            this._error = Record.Exception(() =>
            {
                this._player.Dispose();
                this._player.Dispose();
            });
        }

        [Then("no error is raised")]
        public void NoError() => Assert.Null(this._error);
    }
}
