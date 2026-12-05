// SPDX-License-Identifier: MIT
using System;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class LogicSteps
    {
        private int _repeatCount;
        private bool _gifLoops;
        private FrameAdvanceTimedResult _advance;

        [When("I compute the repeat count of \"(.*)\" for the sample GIF")]
        public void Compute(string text)
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            this._gifLoops = player.IsLooping;
            this._repeatCount = player.ComputeRepeatCount(text);
        }

        [When("I compute the repeat count of null for the sample GIF")]
        public void ComputeNull()
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            this._gifLoops = player.IsLooping;
            this._repeatCount = player.ComputeRepeatCount(null!);
        }

        [Then("the repeat count is (-?\\d+) when the GIF loops and (-?\\d+) when it does not")]
        public void CountIs(int looping, int notLooping) => Assert.Equal(this._gifLoops ? looping : notLooping, this._repeatCount);

        [When("I advance from frame (\\d+) of (\\d+) with (-?\\d+) repeats left")]
        public void Advance(int current, int count, int repeat) => this._advance = GifPlayer.AdvanceFrameTimed(current, count, repeat, 20);

        [When("I advance a frame with a raw delay of (\\d+) ms and a minimum of (\\d+) ms")]
        public void AdvanceDelay(int raw, int min) => this._advance = GifPlayer.AdvanceFrameTimed(0, 3, 1, raw, min);

        [Then("the next frame is (\\d+), complete is (True|False) and repeats left is (-?\\d+)")]
        public void AdvanceResult(int next, bool complete, int left)
        {
            Assert.Equal(next, this._advance.NextFrame);
            Assert.Equal(complete, this._advance.IsComplete != 0);
            Assert.Equal(left, this._advance.UpdatedRepeatCount);
        }

        [Then("the effective delay is (\\d+) ms")]
        public void Effective(int ms) => Assert.Equal(ms, this._advance.EffectiveDelayMs);

        [Then("advancing with a frame count of 0 fails")]
        public void AdvanceFails() => Assert.Throws<ArgumentException>(() => GifPlayer.AdvanceFrameTimed(0, 0, 0, 20));

        [Then("asking for a null required version fails")]
        public void NullVersion() => Assert.Throws<ArgumentNullException>(() => NativeVersion.IsAtLeast(null!));

        [Then("the native version string matches major.minor.patch")]
        public void VersionString()
        {
            Assert.Equal($"{NativeVersion.Major}.{NativeVersion.Minor}.{NativeVersion.Patch}", NativeVersion.VersionString);
            Assert.Equal(new Version(NativeVersion.Major, NativeVersion.Minor, NativeVersion.Patch), NativeVersion.Version);
        }

        [Then("the native version is at least 0.0.0")]
        public void AtLeast0()
        {
            Assert.True(NativeVersion.IsAtLeast(0, 0, 0));
            Assert.True(NativeVersion.IsAtLeast(new Version(0, 0, 0)));
        }

        [Then("the native version is not at least 999.0.0")]
        public void NotAtLeast999()
        {
            Assert.False(NativeVersion.IsAtLeast(999, 0, 0));
            Assert.False(NativeVersion.IsAtLeast(new Version(999, 0, 0)));
        }
    }
}
