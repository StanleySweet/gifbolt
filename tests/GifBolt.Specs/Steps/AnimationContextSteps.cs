// SPDX-License-Identifier: MIT
using System;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class AnimationContextSteps
    {
        private GifPlayer? _player;
        private IntPtr _context;
        private AnimationAdvanceResult _result;
        private bool _advanced;

        [AfterScenario]
        public void Cleanup()
        {
            GifPlayer.DestroyAnimationContext(this._context);
            this._player?.Dispose();
        }

        [Given("an animation context for the sample GIF with repeat \"(.*)\"")]
        public void Create(string repeat)
        {
            this._player = new GifPlayer();
            Assert.True(this._player.Load(Sample.Path));
            this._context = GifPlayer.CreateAnimationContext(this._player, repeat);
            Assert.NotEqual(IntPtr.Zero, this._context);
        }

        [Then("an animation context cannot be created without a player")]
        public void NoPlayer() => Assert.Equal(IntPtr.Zero, GifPlayer.CreateAnimationContext(null));

        [Then("an animation context cannot be created for an unloaded player")]
        public void Unloaded()
        {
            using var player = new GifPlayer();
            Assert.Equal(IntPtr.Zero, GifPlayer.CreateAnimationContext(player));
        }

        [Then("the animation starts on frame 0 and is not playing")]
        public void Initial()
        {
            var state = GifPlayer.GetAnimationState(this._context);
            Assert.Equal(0, state.CurrentFrame);
            Assert.Equal(0, state.IsPlaying);
        }

        [When("I start the animation")]
        public void Start() => GifPlayer.SetAnimationPlaying(this._context, true);

        [When("I stop the animation with a reset")]
        public void StopReset() => GifPlayer.SetAnimationPlaying(this._context, false, true);

        [When("I advance the animation with a delay of (\\d+) ms")]
        public void Advance(int ms) => this._advanced = GifPlayer.AdvanceAnimation(this._context, ms, 10, out this._result);

        [When("I set the animation repeat count to (-?\\d+)")]
        public void SetCount(int n) => GifPlayer.SetAnimationRepeatCount(this._context, n);

        [When("I jump the animation to frame (\\d+)")]
        public void Jump(int n) => GifPlayer.SetAnimationCurrentFrame(this._context, n);

        [When("I jump the animation to its last frame")]
        public void JumpLast() => GifPlayer.SetAnimationCurrentFrame(this._context, this._player!.FrameCount - 1);

        [When("I destroy the animation context")]
        public void Destroy()
        {
            GifPlayer.DestroyAnimationContext(this._context);
            this._context = IntPtr.Zero;
        }

        [Then("the animation is playing")]
        public void IsPlaying() => Assert.Equal(1, GifPlayer.GetAnimationState(this._context).IsPlaying);

        [Then("the animation is not playing")]
        public void IsNotPlaying() => Assert.Equal(0, GifPlayer.GetAnimationState(this._context).IsPlaying);

        [Then("the animation is on frame (\\d+)")]
        public void OnFrame(int n) => Assert.Equal(n, GifPlayer.GetAnimationCurrentFrame(this._context));

        [Then("the animation repeat count is (-?\\d+)")]
        public void Count(int n) => Assert.Equal(n, GifPlayer.GetAnimationState(this._context).RepeatCount);

        [Then("the advance reports frame (\\d+) and complete is (True|False)")]
        public void Reported(int frame, bool complete)
        {
            Assert.True(this._advanced);
            Assert.Equal(frame, this._result.NextFrame);
            Assert.Equal(complete, this._result.IsComplete != 0);
        }

        [Then("the advance stays on the last frame and is complete")]
        public void StaysLast()
        {
            Assert.True(this._advanced);
            Assert.Equal(this._player!.FrameCount - 1, this._result.NextFrame);
            Assert.NotEqual(0, this._result.IsComplete);
        }

        [Then("setting a repeat count on a destroyed context does nothing")]
        public void SafeAfterDestroy()
        {
            GifPlayer.SetAnimationRepeatCount(IntPtr.Zero, 3);
            GifPlayer.SetAnimationPlaying(IntPtr.Zero, true);
            GifPlayer.SetAnimationCurrentFrame(IntPtr.Zero, 1);
            GifPlayer.DestroyAnimationContext(IntPtr.Zero);
            Assert.Equal(0, GifPlayer.GetAnimationCurrentFrame(IntPtr.Zero));
        }
    }
}
