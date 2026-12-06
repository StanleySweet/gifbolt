// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class SharedSourceSteps
    {
        private string _path = string.Empty;
        private byte[] _bytes = Array.Empty<byte>();
        private GifPlayer? _a;
        private GifPlayer? _b;
        private byte[][] _before = Array.Empty<byte[]>();

        [AfterScenario]
        public void Cleanup()
        {
            this._a?.Dispose();
            this._b?.Dispose();
            if (File.Exists(this._path))
            {
                File.Delete(this._path);
            }
        }

        [Given("a private copy of the sample GIF")]
        public void PrivateCopy()
        {
            // A unique file name keeps the cache key apart from other features running in parallel.
            this._path = Path.Combine(Path.GetTempPath(), "gifbolt-shared-" + Guid.NewGuid().ToString("N") + ".gif");
            File.Copy(Sample.Path, this._path);
            this._bytes = File.ReadAllBytes(this._path).Concat(new byte[] { 0 }).ToArray();
        }

        [Given("player A and player B load it from the path")]
        [When("player A and player B load it from the path")]
        public void LoadPaths()
        {
            this._a = new GifPlayer();
            this._b = new GifPlayer();
            Assert.True(this._a.Load(this._path));
            Assert.True(this._b.Load(this._path));
            this._before = Frames(this._b);
        }

        [When("player A and player B load its bytes")]
        public void LoadBytes()
        {
            // Trailing byte after the GIF trailer makes the key unique to this scenario.
            this._a = new GifPlayer();
            this._b = new GifPlayer();
            Assert.True(this._a.Load(this._bytes));
            Assert.True(this._b.Load(this._bytes));
        }

        [When("player A is disposed")]
        public void DisposeA() => this._a!.Dispose();

        [When("player B is disposed")]
        public void DisposeB() => this._b!.Dispose();

        [When("player A loads the missing file path")]
        public void ReloadMissing() => Assert.False(this._a!.Load("/definitely/not/here.gif"));

        [Then("the source is used by (\\d+) players?")]
        public void UsedBy(int count)
        {
            string key = SharedGifSources.KeyOf(this._path) ?? SharedGifSources.KeyOf(this._bytes);
            if (!this.TryRefCount(key, out int refs))
            {
                key = SharedGifSources.KeyOf(this._bytes);
                Assert.True(this.TryRefCount(key, out refs), "no shared source registered");
            }

            Assert.Equal(count, refs);
        }

        [Then("the source is no longer registered")]
        public void Unregistered() => Assert.False(this.TryRefCount(SharedGifSources.KeyOf(this._path)!, out _));

        [Then("both players show identical frames")]
        public void Identical()
        {
            byte[][] a = Frames(this._a!);
            Assert.Equal(a.Length, this._before.Length);
            for (int i = 0; i < a.Length; i++)
            {
                Assert.Equal(a[i], this._before[i]);
            }
        }

        [Then("player B still decodes every frame like before")]
        public void StillDecodes()
        {
            byte[][] now = Frames(this._b!);
            Assert.Equal(this._before.Length, now.Length);
            for (int i = 0; i < now.Length; i++)
            {
                Assert.Equal(this._before[i], now[i]);
            }
        }

        private static byte[][] Frames(GifPlayer player)
        {
            // Frames compose onto a running canvas: start every pass from a clean one, as looping playback does.
            player.ResetCanvas();
            var frames = new byte[player.FrameCount][];
            for (int i = 0; i < frames.Length; i++)
            {
                Assert.True(player.TryGetFramePixelsBgra32PremultipliedBuffer(i, out PixelBuffer buffer));
                frames[i] = buffer.ToArray();
                buffer.Dispose();
            }

            return frames;
        }

        // Takes a temporary reference and reports the count the players alone hold.
        private bool TryRefCount(string key, out int refs)
        {
            SharedGifSource? source = SharedGifSources.Acquire(key);
            refs = 0;
            if (source == null)
            {
                return false;
            }

            refs = source.RefCount - 1;
            SharedGifSources.Release(source);
            return true;
        }
    }
}
